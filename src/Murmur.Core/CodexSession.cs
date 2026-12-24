// Ported to C# from OsmoDive's CodexSession.swift (MIT, Copyright (c) 2026 Shrey Vaughn), with stricter tool checks. See NOTICES.md.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Murmur.Core;

/// <summary>
/// The owner's ChatGPT plan, through the Codex program they installed and signed in to. Codex runs with every optional feature off,
/// so it can only return text. The sign-in stays inside Codex: nothing here reads it.
/// </summary>
public sealed class CodexSession(string effort, string folder, IEnumerable<string>? apps = null, string? executable = null) : IBrain, IDisposable
{
    private sealed class Turn(string text)
    {
        public string Text { get; } = text;
        public readonly Channel<string> Out = Channel.CreateUnbounded<string>();
        public Reply Lines = new();
        public string? Id;
        public bool Said, Ended;
        public long Last = Environment.TickCount64;
        public void Finish(Exception? e = null) { Ended = true; Out.Writer.TryComplete(e); }
    }

    /// <summary>Anything else means Codex started a tool, and the request stops.</summary>
    private static readonly HashSet<string> TextOnly = ["userMessage", "agentMessage", "reasoning", "plan", "contextCompaction"];

    /// <summary>Tools that must be off, or Codex does not start. Everything else it lists is switched off too.</summary>
    private static readonly HashSet<string> Tools =
    [
        "shell_tool", "unified_exec", "code_mode_host", "code_mode", "js_repl", "apps", "plugins", "remote_plugin", "browser_use", "browser_use_external", "computer_use", "in_app_browser",
        "image_generation", "view_image", "multi_agent", "multi_agent_v2", "memories", "hooks", "goals", "tool_suggest", "web_search_request", "web_search_cached", "standalone_web_search",
    ];

    /// <summary>
    /// These versions list unified_exec as on even when it is switched off. Each was checked: with shell_tool and code_mode_host off, no command ran.
    /// 0.179 by OsmoDive. 0.180 on 2026-12-24 with a stand-in server that asked for one: Codex answered "code-mode host is disabled".
    /// Any other version must report every tool off.
    /// </summary>
    private static readonly string[] Checked = ["codex-cli 0.179.", "codex-cli 0.180."];

    /// <summary>GPT models read the rules more literally than Claude. These lines keep them on the same steps.</summary>
    private const string Note = "\n\nMore rules:\n- Write each step on its own line.\n- You always can act on the screen through these steps. Never say you cannot access an app or control: pick the step that finds it.\n- You have no tools to call. Answer only with step lines.";

    private readonly string system = Prompt.Instructions(apps ?? []) + Note;
    private readonly object gate = new();
    private readonly Dictionary<int, Action<JsonObject?, string?>> asked = [];
    private readonly Dictionary<string, Turn> turns = [];
    private readonly List<Turn> waiting = [];
    private Process? process;
    private Task? starting;
    private int number;
    private bool ready;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---- finding codex.exe -----------------------------------------------------------------------------------------

    public static string? Executable()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Locate(home, local, Environment.GetEnvironmentVariable("PATH"), Path.PathSeparator, Environment.GetEnvironmentVariable);
    }

    /// <summary>OpenAI's own installer first, then WinGet and PATH, then the real codex.exe inside an npm install. codex.cmd itself is never run.</summary>
    public static string? Locate(string home, string local, string? path, char separator, Func<string, string?> env)
    {
        var dirs = ClaudeSession.PathDirs(path, separator, env).ToList();
        var places = new[] { Path.Combine(local, "Programs", "OpenAI", "Codex", "bin"), Path.Combine(home, ".codex", "packages", "standalone", "current", "bin"), Path.Combine(local, "Microsoft", "WinGet", "Links") };
        foreach (var dir in places.Concat(dirs))
            if (Path.Combine(dir, "codex.exe") is var exe && File.Exists(exe)) return exe;
        foreach (var dir in dirs)
        {
            var package = Path.Combine(dir, "node_modules", "@openai");
            if (!File.Exists(Path.Combine(dir, "codex.cmd")) || !Directory.Exists(package)) continue;
            try { if (Directory.EnumerateFiles(package, "codex.exe", SearchOption.AllDirectories).FirstOrDefault() is { } native) return native; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    // ---- IBrain ----------------------------------------------------------------------------------------------------

    /// <summary>Starts Codex. Uses none of the plan.</summary>
    public void Warm() { lock (gate) _ = Started(); }
    public void Stop() { lock (gate) Teardown(new OperationCanceledException()); }
    public void Dispose() => Stop();

    public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken token = default)
    {
        var t = new Turn(turn);
        lock (gate)
        {
            if (ready) Begin(t); else waiting.Add(t);
            _ = Started();
        }
        _ = Watch(t);
        using var cancelled = token.Register(() => { lock (gate) Drop(t, new OperationCanceledException(token)); });
        try { await foreach (var line in t.Out.Reader.ReadAllAsync(CancellationToken.None)) yield return line; }
        finally { lock (gate) if (!t.Ended) Drop(t, new OperationCanceledException()); }
    }

    /// <summary>A stalled reply ends the request. Late steps must never run on a changed screen.</summary>
    private async Task Watch(Turn t)
    {
        while (true)
        {
            await Task.Delay(1000).ConfigureAwait(false);
            lock (gate)
            {
                if (t.Ended) return;
                // Starting Codex asks it a few questions first, which is slow the first time.
                if (Environment.TickCount64 - t.Last < (effort == "high" || !ready ? 60_000 : 25_000)) continue;
                Drop(t, new BrainError("ChatGPT took too long, so I stopped. Try again."));
                return;
            }
        }
    }

    // ---- one request (the gate is held) ----------------------------------------------------------------------------

    private void Begin(Turn t)
    {
        t.Last = Environment.TickCount64;
        var thread = new JsonObject
        {
            ["modelProvider"] = "openai", ["ephemeral"] = true, ["cwd"] = folder, ["sandbox"] = "read-only", ["approvalPolicy"] = "never",
            ["environments"] = new JsonArray(), ["baseInstructions"] = system, ["config"] = new JsonObject { ["web_search"] = "disabled" },
        };
        Request("thread/start", thread, (result, error) =>
        {
            if ((string?)(result?["thread"] as JsonObject)?["id"] is not { } id) { Drop(t, new BrainError(error ?? "ChatGPT did not start.")); return; }
            var policy = (string?)result!["approvalPolicy"] ?? "never"; var box = (string?)(result["sandbox"] as JsonObject)?["type"] ?? "readOnly";
            if (policy != "never" || box != "readOnly") { Drop(t, new BrainError("Codex did not accept the safe settings, so I stopped.")); return; }
            // Cancelled while the thread started: ask nothing, so none of the plan is used.
            if (t.Ended) return;
            turns[id] = t;
            var input = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = t.Text, ["text_elements"] = new JsonArray() });
            Request("turn/start", new JsonObject { ["threadId"] = id, ["input"] = input, ["effort"] = effort }, (started, wrong) =>
            {
                if ((string?)(started?["turn"] as JsonObject)?["id"] is not { } turn) { Drop(t, new BrainError(wrong ?? "ChatGPT did not start.")); return; }
                t.Id = turn;
                if (t.Ended) Interrupt(id, turn);
            });
        });
    }

    private void Drop(Turn t, Exception error)
    {
        waiting.Remove(t);
        foreach (var (thread, _) in turns.Where(p => p.Value == t).ToList())
        {
            turns.Remove(thread);
            if (t.Id is { } id) Interrupt(thread, id);
        }
        t.Finish(error);
    }

    private void Interrupt(string thread, string turn) => Request("turn/interrupt", new JsonObject { ["threadId"] = thread, ["turnId"] = turn }, (_, _) => { });

    // ---- the Codex program -----------------------------------------------------------------------------------------

    /// <summary>Starts Codex once. A failure ends every waiting request with its reason.</summary>
    private Task Started()
    {
        if (process is { HasExited: false } || starting is { IsCompleted: false }) return Task.CompletedTask;
        return starting = Task.Run(() =>
        {
            try { Start(); }
            catch (Exception e) { lock (gate) Teardown(e is BrainError ? e : new BrainError("Codex could not start: " + e.GetType().Name)); }
        });
    }

    private void Start()
    {
        var path = executable ?? Executable() ?? throw new BrainError("Codex is not installed. Install it and sign in with ChatGPT, or choose another AI in Settings.");
        Directory.CreateDirectory(folder);
        // Every feature Codex lists goes off, so a tool added in a later version is off as well.
        // Then Codex is asked again, and it only starts when the known tools really are off.
        var listed = Features(path, []);
        if (!listed.ContainsKey("shell_tool")) throw new BrainError("This version of Codex is not supported. Update Codex and try again.");
        var disable = listed.Keys.Order(StringComparer.Ordinal).SelectMany(f => new[] { "--disable", f }).ToArray();
        var after = Features(path, disable);
        var version = (Run(path, ["--version"]) ?? "this Codex").Trim();
        var known = Checked.Any(v => version.StartsWith(v, StringComparison.Ordinal));
        var on = after.Where(f => f.Value && Tools.Contains(f.Key) && !(known && f.Key == "unified_exec")).Select(f => f.Key).Order(StringComparer.Ordinal).ToList();
        if (!after.TryGetValue("shell_tool", out var shell) || shell || on.Count > 0)
            throw new BrainError($"I could not switch off the tools in {version} ({string.Join(", ", on)}), so I did not start it. Murmur is checked with Codex 0.179 and 0.180.");
        JsonArray? servers = null;
        try { servers = JsonNode.Parse(Run(path, [.. disable, "mcp", "list", "--json"]) ?? "") as JsonArray; } catch (JsonException) { }
        if (servers is null) throw new BrainError("I could not read the MCP servers in Codex, so I did not start it.");
        var names = servers.Select(s => (string?)(s as JsonObject)?["name"] ?? "").ToList();
        if (names.Any(n => n.Length == 0 || !n.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))) throw new BrainError("I could not switch off an MCP server in Codex, so I did not start it.");

        var info = Info(path, ["app-server", .. disable, "-c", "web_search=\"disabled\"", "-c", "model_provider=\"openai\"", .. names.SelectMany(n => new[] { "-c", $"mcp_servers.{n}.enabled=false" })]);
        info.WorkingDirectory = folder;
        info.RedirectStandardInput = true;
        info.StandardInputEncoding = new UTF8Encoding(false);
        var p = Process.Start(info) ?? throw new BrainError("Codex did not start.");
        p.ErrorDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        lock (gate)
        {
            process = p; ready = false;
            Request("initialize", new JsonObject { ["clientInfo"] = new JsonObject { ["name"] = "murmur", ["title"] = "Murmur", ["version"] = "0.1.0" }, ["capabilities"] = new JsonObject { ["experimentalApi"] = true } }, (result, error) =>
            {
                if (result is null) { Teardown(new BrainError(error ?? "Codex did not start.")); return; }
                Send(new JsonObject { ["method"] = "initialized", ["params"] = new JsonObject() });
                Request("account/read", new JsonObject { ["refreshToken"] = false }, (account, _) =>
                {
                    // An API key sign-in would cost money per request, which is not what was chosen.
                    if ((string?)(account?["account"] as JsonObject)?["type"] != "chatgpt") { Teardown(new BrainError("Codex is not signed in with ChatGPT. Open PowerShell and run: codex login")); return; }
                    ready = true;
                    var next = waiting.ToList(); waiting.Clear();
                    next.ForEach(Begin);
                });
            });
        }
        _ = Task.Run(() => ReadLoop(p));
    }

    private void Teardown(Exception error)
    {
        var old = process;
        process = null; ready = false; asked.Clear();
        var open = turns.Values.Concat(waiting).ToList();
        turns.Clear(); waiting.Clear();
        open.ForEach(t => t.Finish(error));
        try { if (old is { HasExited: false }) old.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private void Send(JsonObject message)
    {
        try { process?.StandardInput.Write(message.ToJsonString(Json) + "\n"); process?.StandardInput.Flush(); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
    }

    private void Request(string method, JsonObject parameters, Action<JsonObject?, string?> then)
    {
        asked[++number] = then;
        Send(new JsonObject { ["id"] = number, ["method"] = method, ["params"] = parameters });
    }

    private async Task ReadLoop(Process p)
    {
        try
        {
            while (await p.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
                lock (gate) { if (p != process) return; Read(line); }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        lock (gate) if (p == process) Teardown(new BrainError("Codex stopped. Update Codex and try again."));
    }

    private void Read(string line)
    {
        JsonObject? m;
        try { m = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { return; }
        if (m is null) return;
        if ((string?)m["method"] is not { } method)
        {
            if (m["id"] is not JsonValue v || !v.TryGetValue<int>(out var id) || !asked.Remove(id, out var then)) return;
            var error = m["error"] is JsonObject e ? "ChatGPT: " + Text.Prefix((string?)e["message"] ?? "request failed", 160) : null;
            then(error is null ? m["result"] as JsonObject ?? [] : null, error);
            return;
        }
        var p = m["params"] as JsonObject;
        var thread = p?["threadId"] is JsonValue tv && tv.TryGetValue<string>(out var s) ? s : "";
        turns.TryGetValue(thread, out var t);
        if (m["id"] is { } asks)
        {
            // Codex asks for permission to use something. The answer is always no.
            Send(new JsonObject { ["id"] = asks.DeepClone(), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Not supported" } });
            if (t is not null) Drop(t, new BrainError("ChatGPT tried to use a tool, so I stopped."));
            return;
        }
        if (t is null) return;
        t.Last = Environment.TickCount64;
        void Give(IEnumerable<string> lines) { foreach (var l in lines) { t.Said = true; t.Out.Writer.TryWrite(l); } }
        switch (method)
        {
            case "item/started":
                var kind = (string?)(p!["item"] as JsonObject)?["type"] ?? "";
                if (!TextOnly.Contains(kind)) Drop(t, new BrainError("ChatGPT tried to use a tool, so I stopped."));
                // A new message is a new line, so "look" and "look" never become "looklook".
                else if (kind == "agentMessage") Give(t.Lines.End());
                break;
            case "item/agentMessage/delta": Give(t.Lines.Add((string?)p!["delta"] ?? "")); break;
            case "error":
                // Codex may try again by itself. Once a step was given, a second try could repeat it.
                if (p!["willRetry"] is JsonValue w && w.TryGetValue<bool>(out var retry) && retry && !t.Said) { t.Lines = new(); break; }
                Drop(t, new BrainError(Why(p["error"] as JsonObject)));
                break;
            case "turn/completed":
                turns.Remove(thread);
                var turn = p!["turn"] as JsonObject;
                if ((string?)turn?["status"] == "completed") { Give(t.Lines.End()); t.Finish(); }
                else t.Finish(new BrainError(Why(turn?["error"] as JsonObject)));
                break;
        }
    }

    private static string Why(JsonObject? error) => "ChatGPT: " + Text.Prefix((string?)error?["message"] ?? "request stopped", 160);

    // ---- short Codex commands --------------------------------------------------------------------------------------

    /// <summary>What Codex needs from this PC. API keys and everything else stay out.</summary>
    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase)
    {
        "HOME", "USER", "LOGNAME", "LANG", "TMPDIR", "CODEX_HOME", "HTTPS_PROXY", "HTTP_PROXY", "NO_PROXY", "SSL_CERT_FILE", "SSL_CERT_DIR", "PATH", "PATHEXT",
        "USERPROFILE", "USERNAME", "USERDOMAIN", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA", "PROGRAMDATA", "PROGRAMFILES", "PROGRAMFILES(X86)", "SYSTEMROOT", "WINDIR", "SYSTEMDRIVE", "COMSPEC", "TEMP", "TMP", "OS", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS",
    };

    private static ProcessStartInfo Info(string path, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        foreach (var k in info.Environment.Keys.ToList()) if (!Kept.Contains(k)) info.Environment.Remove(k);
        return info;
    }

    /// <summary>What a short command printed, or null when it failed. It is stopped after 20 seconds.</summary>
    internal static string? Run(string path, IEnumerable<string> arguments, bool anyResult = false)
    {
        try
        {
            using var p = Process.Start(Info(path, arguments));
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEndAsync(); var errors = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(20_000)) { p.Kill(true); return null; }
            // Codex tells its login state on the error stream.
            return anyResult ? output.Result + errors.Result : p.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or AggregateException) { return null; }
    }

    /// <summary>Each feature this Codex version knows, and whether it is on. Unclear rows count as on.</summary>
    private static Dictionary<string, bool> Features(string path, IEnumerable<string> flags)
    {
        var found = new Dictionary<string, bool>();
        foreach (var row in (Run(path, [.. flags, "features", "list"]) ?? "").Split('\n'))
        {
            var words = row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1 && words[0].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') && words[0][0] != '-') found[words[0]] = words[^1] != "false";
        }
        return found;
    }
}
