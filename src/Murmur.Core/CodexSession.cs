// Ported to C# from OsmoDive's CodexSession.swift (MIT, Copyright (c) 2026 Shrey Vaughn), with stricter tool checks. See NOTICES.md.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;

// tools/codex-check runs this class against the real codex.exe. The app is not on this list, so it cannot reach Trial below.
[assembly: InternalsVisibleTo("Murmur.CodexCheck")]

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

    private const string UsedTool = "ChatGPT tried to use a tool, so I stopped.";

    /// <summary>Anything else means Codex started a tool, and the request stops.</summary>
    private static readonly HashSet<string> TextOnly = ["userMessage", "agentMessage", "reasoning", "plan", "contextCompaction"];

    /// <summary>
    /// What may still be on after everything was switched off, because Codex cannot switch it off. Anything else that stays on, known or new, and Codex does not start.
    /// unified_exec is the only one that names a tool: with shell_tool off it is not offered and does nothing. tools/codex-check proves that for every version below.
    /// </summary>
    private static readonly HashSet<string> StaysOn =
    [
        "unified_exec", "daemon_updates", "analytics_plan_history", "item_ids", "realtime_conversation", "resize_all_images", "terminal_resize_reflow", "tool_search_always_defer_mcp_tools", "tui_app_server", "worktrees",
    ];

    /// <summary>Only these versions start. Before one is added here, tools/codex-check has to pass with it: see RESULTS.md there.</summary>
    private static readonly string[] Checked = ["0.179", "0.180"];

    /// <summary>One exact version that is being checked and is not listed yet. Only tools/codex-check sets it. Every other rule stays.</summary>
    internal string? Trial { get; init; }

    /// <summary>
    /// Settings on top of the switched-off features. Agents, because the newest models get them back from OpenAI's model list, and each asks the AI on its own.
    /// The program that the owner's own Codex runs after every answer, and the owner's extra instructions: both are for other work.
    /// </summary>
    private static readonly string[] Settings = ["web_search=\"disabled\"", "model_provider=\"openai\"", "agents.enabled=false", "notify=[]", "developer_instructions=\"\""];

    /// <summary>GPT models read the rules more literally than Claude. These lines keep them on the same steps.</summary>
    private const string Note = "\n\nMore rules:\n- Write each step on its own line.\n- You always can act on the screen through these steps. Never say you cannot access an app or control: pick the step that finds it.\n- You have no tools to call. Answer only with step lines.";

    private readonly string system = Prompt.Instructions(apps ?? []) + Note;
    private readonly object gate = new();
    private readonly Dictionary<int, Action<JsonObject?, string?>> asked = [];
    private readonly Dictionary<string, Turn> turns = [];
    /// <summary>Requests before their thread exists: those that wait for Codex to start, and those that wait for the thread.</summary>
    private readonly List<Turn> waiting = [], opening = [];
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
        opening.Add(t);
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
            // The running program is asked once more: settings can change while it runs, and a company can set some from afar.
            Request("experimentalFeature/list", new JsonObject { ["threadId"] = id, ["limit"] = 10_000 }, (features, wrong) =>
            {
                var now = new Dictionary<string, bool>();
                foreach (var f in features?["data"] as JsonArray ?? []) if ((string?)(f as JsonObject)?["name"] is { } name) now[name] = f!["enabled"] is not JsonValue v || !v.TryGetValue<bool>(out var on) || on;
                if (!now.ContainsKey("shell_tool") || features!["nextCursor"] is not null || StillOn(now) is { Length: > 0 }) { Teardown(new BrainError($"The tools in Codex are not all off ({(now.Count == 0 ? "it gave no list" : StillOn(now))}), so I stopped it.")); return; }
                Ask(t, id);
            });
        });
    }

    private void Ask(Turn t, string id)
    {
        // Cancelled while the thread started: ask nothing, so none of the plan is used.
        if (t.Ended) return;
        opening.Remove(t); turns[id] = t;
        var input = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = t.Text, ["text_elements"] = new JsonArray() });
        Request("turn/start", new JsonObject { ["threadId"] = id, ["input"] = input, ["effort"] = effort }, (started, wrong) =>
        {
            if ((string?)(started?["turn"] as JsonObject)?["id"] is not { } turn) { Drop(t, new BrainError(wrong ?? "ChatGPT did not start.")); return; }
            t.Id = turn;
            if (t.Ended) Interrupt(id, turn);
        });
    }

    private void Drop(Turn t, Exception error)
    {
        waiting.Remove(t); opening.Remove(t);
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
        var program = Stamp(path);
        // Every feature Codex lists goes off, so a tool added in a later version is off as well.
        // Then Codex is asked again, and it only starts when they really are off.
        var said = (Run(path, ["--version"], folder: folder) ?? "").Trim();
        var version = Regex.Match(said, @"\Acodex-cli (([0-9]+\.[0-9]+)\.[0-9]+)\z") is { Success: true } m && Checked.Contains(m.Groups[2].Value) ? m.Groups[1].Value : Trial is not null && said == "codex-cli " + Trial ? Trial : null;
        if (version is null) throw new BrainError($"Murmur is checked with Codex {string.Join(" and ", Checked)}, and this is {(said.Length == 0 ? "an unknown version" : Text.Prefix(said, 40))}, so I did not start it.");
        // Codex reads settings from the folder it runs in as well, once that is marked as trusted. For Murmur it never is.
        // On Windows it looks for the name in small letters first, and then for the name as it is.
        var here = Path.GetFullPath(folder); var spellings = OperatingSystem.IsWindows() ? new[] { here, here.ToLowerInvariant() }.Distinct() : [here];
        string[] alone = ["-c", $"projects={{{string.Join(",", spellings.Select(n => JsonSerializer.Serialize(n, Json) + "={trust_level=\"untrusted\"}"))}}}"];
        var listed = Features(path, alone, folder);
        if (!listed.ContainsKey("shell_tool")) throw new BrainError("This version of Codex is not supported. Update Codex and try again.");
        var disable = listed.Keys.Order(StringComparer.Ordinal).SelectMany(f => new[] { "--disable", f }).Concat(alone).ToArray();
        var after = Features(path, disable, folder);
        if (!after.ContainsKey("shell_tool") || StillOn(after) is { Length: > 0 }) throw new BrainError($"I could not switch off the tools in Codex {version} ({StillOn(after)}), so I did not start it.");
        JsonArray? servers = null;
        try { servers = JsonNode.Parse(Run(path, [.. disable, "mcp", "list", "--json"], folder: folder) ?? "") as JsonArray; } catch (JsonException) { }
        if (servers is null) throw new BrainError("I could not read the MCP servers in Codex, so I did not start it.");
        var names = servers.Select(s => (string?)(s as JsonObject)?["name"] ?? "").ToList();
        if (names.Any(n => n.Length == 0 || !n.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))) throw new BrainError("I could not switch off an MCP server in Codex, so I did not start it.");

        var info = Info(path, ["app-server", .. disable, .. Settings.Concat(names.Select(n => $"mcp_servers.{n}.enabled=false")).SelectMany(c => new[] { "-c", c })], folder);
        info.RedirectStandardInput = true;
        info.StandardInputEncoding = new UTF8Encoding(false);
        var p = Process.Start(info) ?? throw new BrainError("Codex did not start.");
        p.ErrorDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        // An update can swap the program at any moment. What was checked above has to be what runs now.
        if (program is null || Stamp(path) != program) { End(p); throw new BrainError("Codex was updated while I was starting it. Try again."); }
        lock (gate)
        {
            process = p; ready = false;
            Request("initialize", new JsonObject { ["clientInfo"] = new JsonObject { ["name"] = "murmur", ["title"] = "Murmur", ["version"] = "0.1.0" }, ["capabilities"] = new JsonObject { ["experimentalApi"] = true } }, (result, error) =>
            {
                if (result is null) { Teardown(new BrainError(error ?? "Codex did not start.")); return; }
                // The running program names its own version.
                if ((string?)result["userAgent"] is not { } agent || !agent.StartsWith($"murmur/{version} ", StringComparison.Ordinal)) { Teardown(new BrainError("Codex was updated while I was starting it. Try again.")); return; }
                Send(new JsonObject { ["method"] = "initialized", ["params"] = new JsonObject() });
                Request("account/read", new JsonObject { ["refreshToken"] = false }, (account, wrong) =>
                {
                    if (account is null) { Teardown(new BrainError(wrong ?? "Codex did not start.")); return; }
                    // An API key sign-in would cost money per request, which is not what was chosen.
                    if ((string?)(account["account"] as JsonObject)?["type"] != "chatgpt") { Teardown(new BrainError("Codex is not signed in with ChatGPT. Open PowerShell and run: codex login")); return; }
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
        var open = turns.Values.Concat(waiting).Concat(opening).ToList();
        turns.Clear(); waiting.Clear(); opening.Clear();
        open.ForEach(t => t.Finish(error));
        if (old is not null) End(old);
    }

    private static void End(Process p) { try { if (!p.HasExited) p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }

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
            if (t is not null) Teardown(new BrainError(UsedTool));
            return;
        }
        // Every server is switched off by name. One that starts anyway was added since, so Codex goes, before it is asked anything.
        if (method == "mcpServer/startupStatus/updated") { Teardown(new BrainError("Codex started an MCP server, so I stopped it. Try again.")); return; }
        if (t is null) return;
        t.Last = Environment.TickCount64;
        void Give(IEnumerable<string> lines) { foreach (var l in lines) { t.Said = true; t.Out.Writer.TryWrite(l); } }
        switch (method)
        {
            case "item/started" or "item/completed":
                var kind = (string?)(p!["item"] as JsonObject)?["type"] ?? "";
                // Ending the program also ends whatever the tool started.
                if (!TextOnly.Contains(kind)) Teardown(new BrainError(UsedTool));
                // A new message is a new line, so "look" and "look" never become "looklook".
                else if (kind == "agentMessage" && method == "item/started") Give(t.Lines.End());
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

    private static ProcessStartInfo Info(string path, IEnumerable<string> arguments, string? folder)
    {
        var info = new ProcessStartInfo(path)
        {
            // Every command runs in the folder of the session, so all of them see the same settings.
            WorkingDirectory = folder ?? "", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        foreach (var k in info.Environment.Keys.ToList()) if (!Kept.Contains(k)) info.Environment.Remove(k);
        return info;
    }

    /// <summary>What a short command printed, or null when it failed. It is stopped after 20 seconds.</summary>
    internal static string? Run(string path, IEnumerable<string> arguments, bool anyResult = false, string? folder = null)
    {
        try
        {
            using var p = Process.Start(Info(path, arguments, folder));
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEndAsync(); var errors = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(20_000)) { p.Kill(true); return null; }
            // Codex tells its login state on the error stream.
            return anyResult ? output.Result + errors.Result : p.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or AggregateException) { return null; }
    }

    /// <summary>What is on and may not be, in words for the message. Empty when all is well.</summary>
    private static string StillOn(Dictionary<string, bool> features) => string.Join(", ", features.Where(f => f.Value && !StaysOn.Contains(f.Key)).Select(f => f.Key).Order(StringComparer.Ordinal).Take(8));

    /// <summary>Tells one program file from another. Links are followed, because an update often only moves the link.</summary>
    private static string? Stamp(string path)
    {
        try
        {
            var file = new FileInfo(File.ResolveLinkTarget(path, true)?.FullName ?? path);
            return $"{file.FullName} {file.Length} {file.CreationTimeUtc.Ticks} {file.LastWriteTimeUtc.Ticks}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Each feature this Codex version knows, and whether it is on. Unclear rows count as on.</summary>
    private static Dictionary<string, bool> Features(string path, IEnumerable<string> flags, string folder)
    {
        var found = new Dictionary<string, bool>();
        foreach (var row in (Run(path, [.. flags, "features", "list"], folder: folder) ?? "").Split('\n'))
        {
            var words = row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1 && words[0].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') && words[0][0] != '-') found[words[0]] = words[^1] != "false";
        }
        return found;
    }
}
