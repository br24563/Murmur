// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using System.Runtime.CompilerServices;

namespace Murmur.Core;

/// <summary>An AI that turns a request and what is on screen into step lines.</summary>
public interface IBrain
{
    /// <summary>Plans one turn and yields one step line at a time. Throws a <see cref="BrainError"/> for a failure the owner should hear about.</summary>
    IAsyncEnumerable<string> Lines(string turn, CancellationToken token = default);
    /// <summary>Gets ready before the first request.</summary>
    void Warm();
    void Stop();
}

public sealed class BrainError : Exception
{
    public BrainError(string message) : base(message) { }
}

/// <summary>
/// A warm <c>claude.exe</c> process on the owner's own Claude Code login. It gets no
/// tools, no MCP servers and no settings: it can only return text.
/// </summary>
public sealed class ClaudeSession : IBrain, IDisposable
{
    private sealed class Request
    {
        public required string Turn { get; init; }
        public required ChannelWriter<string> Out { get; init; }
        public bool Finish(Exception? error = null) => error is null ? Out.TryComplete() : Out.TryComplete(error);
    }

    /// <summary>Sonnet for ordinary turns, without thinking. Opus takes over for hard ones.</summary>
    public const string QuickModel = "claude-sonnet-5-6", StrongModel = "claude-opus-5-6";
    private readonly object gate = new();
    private readonly string model;
    private readonly bool quick;
    private readonly string folder;
    private readonly string system;
    private readonly string? executableOverride;
    private readonly List<Request> waiting = new();
    private Process? process;
    private StreamWriter? input;
    private string text = "";
    private int turns, turnId, answers;
    private long lastWord = Environment.TickCount64;
    private Request? reply;
    private bool busy;
    private Tail errors = new();
    /// <summary>After this many turns a process is replaced: old target lists only add delay and cost.</summary>
    internal int MostTurns { get; init; } = 16;

    /// <summary>The next process. It gets ready while the old one still answers, so no request waits for the change.</summary>
    private sealed class Spare(Process process, StreamWriter input, Tail errors)
    {
        public Process Process => process;
        public StreamWriter Input => input;
        public Tail Errors => errors;
        public bool Ready;
    }
    private Spare? spare;

    public ClaudeSession(string model, bool quick, string folder, IEnumerable<string>? apps = null, string? executable = null)
    {
        this.model = model; this.quick = quick; this.folder = folder; executableOverride = executable;
        system = Prompt.Instructions(apps ?? Array.Empty<string>());
    }

    // ---- Finding claude.exe -------------------------------------------------------------------------------------

    /// <summary>
    /// The places to look for claude.exe, in order: the native installer's folder under the home folder, the WinGet links
    /// folder, then each PATH entry (with %VARS% expanded). Pure, so tests can run it on any system. claude.cmd is never a
    /// candidate: cmd.exe cuts a command line at 8,191 characters and quoting through it is unsafe.
    /// </summary>
    public static List<string> Candidates(string home, string? pathVar, char separator = ';', string? localAppData = null, Func<string, string?>? env = null)
    {
        var list = new List<string>();
        if (!string.IsNullOrEmpty(home)) list.Add(Path.Combine(home, ".local", "bin", "claude.exe"));
        if (!string.IsNullOrEmpty(localAppData)) list.Add(Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "claude.exe"));
        foreach (var dir in PathDirs(pathVar, separator, env)) list.Add(Path.Combine(dir, "claude.exe"));
        return list.Distinct().ToList();
    }

    /// <summary>PATH entries, trimmed, unquoted and with %NAME% expanded. Windows stores some entries unexpanded.</summary>
    internal static IEnumerable<string> PathDirs(string? pathVar, char separator, Func<string, string?>? env)
    {
        foreach (var raw in (pathVar ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = Expand(raw.Trim().Trim('"'), env);
            if (dir.Length > 0) yield return dir;
        }
    }

    /// <summary>Replaces %NAME% with its value. Unknown names stay as written, as cmd.exe does.</summary>
    public static string Expand(string text, Func<string, string?>? env)
    {
        if (env is null || !text.Contains('%')) return text;
        var sb = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            var start = text.IndexOf('%', i);
            var end = start < 0 ? -1 : text.IndexOf('%', start + 1);
            if (start < 0 || end < 0) { sb.Append(text, i, text.Length - i); break; }
            sb.Append(text, i, start - i);
            var name = text[(start + 1)..end];
            if (name.Length > 0 && env(name) is { } value) { sb.Append(value); i = end + 1; }
            else { sb.Append('%').Append(name); i = end; }
        }
        return sb.ToString();
    }

    /// <summary>The same folders, looking for the npm .cmd shim.</summary>
    internal static List<string> CmdCandidates(string home, string? pathVar, char separator = ';', string? localAppData = null, Func<string, string?>? env = null) =>
        Candidates(home, pathVar, separator, localAppData, env).Select(p => Path.ChangeExtension(p, ".cmd")).ToList();

    /// <summary>
    /// Where an npm install keeps a native claude.exe next to its claude.cmd shim. The shim itself is never run:
    /// it goes through cmd.exe, which cuts long command lines and re-reads quotes.
    /// </summary>
    public static List<string> NativeBesideShim(string shim)
    {
        var dir = Path.GetDirectoryName(shim) ?? "";
        var package = Path.Combine(dir, "node_modules", "@anthropic-ai", "claude-code");
        var list = new List<string>
        {
            Path.Combine(package, "bin", "claude.exe"),
            Path.Combine(package, "claude.exe"),
        };
        foreach (var arch in new[] { "win32-x64", "win32-arm64" })
        {
            var native = "claude-code-" + arch;
            list.Add(Path.Combine(dir, "node_modules", "@anthropic-ai", native, "claude.exe"));
            list.Add(Path.Combine(dir, "node_modules", "@anthropic-ai", native, "bin", "claude.exe"));
            list.Add(Path.Combine(package, "node_modules", "@anthropic-ai", native, "claude.exe"));
            list.Add(Path.Combine(package, "node_modules", "@anthropic-ai", native, "bin", "claude.exe"));
        }
        return list;
    }

    public const string ShimOnlyText = "Murmur needs Claude Code from its own Windows installer, not the one from npm. Settings shows the command.";

    /// <summary>
    /// The first claude.exe that exists, or null. An npm install counts when its package holds a native claude.exe.
    /// Throws a <see cref="BrainError"/> when only a claude.cmd shim exists.
    /// </summary>
    public static string? Locate(string home, string? pathVar, Func<string, bool> exists, char separator = ';', string? localAppData = null, Func<string, string?>? env = null)
    {
        var exe = Candidates(home, pathVar, separator, localAppData, env).FirstOrDefault(exists);
        if (exe is not null) return exe;
        var shims = CmdCandidates(home, pathVar, separator, localAppData, env).Where(exists).ToList();
        foreach (var shim in shims)
            if (NativeBesideShim(shim).FirstOrDefault(exists) is { } native) return native;
        if (shims.Count > 0) throw new BrainError(ShimOnlyText);
        return null;
    }

    public static string? Executable()
    {
        var home = Environment.GetEnvironmentVariable("USERPROFILE");
        if (string.IsNullOrEmpty(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(local)) local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Locate(home, Environment.GetEnvironmentVariable("PATH"), File.Exists, Path.PathSeparator, local, Environment.GetEnvironmentVariable);
    }

    // ---- The child's environment ---------------------------------------------------------------------------------

    /// <summary>Claude Code reads these two to find Git Bash and its login folder. Every other CLAUDE* and ANTHROPIC* variable is dropped.</summary>
    private static readonly HashSet<string> KeptClaudeVars = new(StringComparer.OrdinalIgnoreCase) { "CLAUDE_CODE_GIT_BASH_PATH", "CLAUDE_CONFIG_DIR" };

    /// <summary>True for a variable the child must not inherit (it could point Claude Code at another account, key or setting).</summary>
    public static bool Drops(string key) =>
        (key.StartsWith("CLAUDE", StringComparison.OrdinalIgnoreCase) || key.StartsWith("ANTHROPIC", StringComparison.OrdinalIgnoreCase)) && !KeptClaudeVars.Contains(key);

    /// <summary>Git Bash in its usual places. Claude Code for Windows looks for it at start; the first that exists wins.</summary>
    public static string? GitBash(Func<string, bool> exists, string? programFiles, string? programFilesX86, string? localAppData)
    {
        var list = new List<string>();
        foreach (var pf in new[] { programFiles, @"C:\Program Files" })
            if (!string.IsNullOrEmpty(pf)) list.Add(Path.Combine(pf, "Git", "bin", "bash.exe"));
        foreach (var pf in new[] { programFilesX86, @"C:\Program Files (x86)" })
            if (!string.IsNullOrEmpty(pf)) list.Add(Path.Combine(pf, "Git", "bin", "bash.exe"));
        if (!string.IsNullOrEmpty(localAppData)) list.Add(Path.Combine(localAppData, "Programs", "Git", "bin", "bash.exe"));
        return list.Distinct().FirstOrDefault(exists);
    }

    // ---- Timing --------------------------------------------------------------------------------------------------

    /// <summary>
    /// How long a turn may go without a new word. The first turn of a fresh process loads Claude Code and is slow on
    /// Windows, so it gets 40 s; later quick turns 10 s. The strong model thinks, so it gets a minute.
    /// </summary>
    public static int Limit(bool quick, int turns) => quick ? (turns <= 1 ? 40_000 : 10_000) : 60_000;

    /// <summary>Where the system prompt is written for --system-prompt-file: one file per process and prompt.</summary>
    public static string PromptFile(string folder, int pid, string system)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(system)))[..12].ToLowerInvariant();
        return Path.Combine(folder, "prompts", $"system-{pid}-{hash}.txt");
    }

    /// <summary>Set by the app to write short diagnostics (never the owner's words) to its log.</summary>
    public static Action<string>? Diagnostics { get; set; }

    // ---- IBrain --------------------------------------------------------------------------------------------------

    /// <summary>The first turn of a session is slow, so spend it before it is needed.</summary>
    public void Warm()
    {
        _ = Task.Run(async () =>
        {
            try { await foreach (var _ in Lines(WarmUp)) { } }
            catch { }
        });
    }

    private const string WarmUp = "App: none\nTargets:\n(none)\nRequest: reply done";

    public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateUnbounded<string>();
        var request = new Request { Turn = turn, Out = channel.Writer };
        lock (gate) { waiting.Add(request); Next(); }
        using var registration = cancellationToken.Register(() => Cancel(request, cancellationToken));
        await foreach (var line in channel.Reader.ReadAllAsync(CancellationToken.None)) yield return line;
    }

    /// <summary>
    /// A cancelled request leaves the queue. When it is the one Claude is answering, that turn is torn down and a fresh
    /// process warms up, so the next request never waits behind a reply nobody reads.
    /// </summary>
    private void Cancel(Request request, CancellationToken token)
    {
        var rewarm = false;
        lock (gate)
        {
            if (!waiting.Remove(request) && ReferenceEquals(reply, request))
            {
                var old = process;
                process = null; input = null; busy = false; reply = null;
                Kill(old);
                Next();
                rewarm = Idle;
            }
        }
        request.Finish(new OperationCanceledException(token));
        if (rewarm) Warm();
    }

    public void Stop() { lock (gate) Teardown(null); }

    public void Dispose() => Stop();

    // ---- Internals (all called with the gate held) ---------------------------------------------------------------

    /// <summary>Starts the next process and gives it its warm-up turn. When that fails, the old one goes on and a later turn tries again.</summary>
    private void Prepare()
    {
        Spare next;
        try { var (p, i, e) = Launch(); next = spare = new(p, i, e); }
        catch (BrainError) { return; }
        _ = Task.Run(async () =>
        {
            var ready = false;
            try
            {
                using var limit = new CancellationTokenSource(Limit(quick, 0));
                await next.Input.WriteAsync((Message(WarmUp) + "\n").AsMemory(), limit.Token).ConfigureAwait(false);
                await next.Input.FlushAsync(limit.Token).ConfigureAwait(false);
                while (await next.Process.StandardOutput.ReadLineAsync(limit.Token).ConfigureAwait(false) is { } line)
                {
                    if (Event(line) is not { } ev || (string?)ev["type"] != "result") continue;
                    ready = !Failed(ev);
                    break;
                }
            }
            catch (Exception) { }
            lock (gate)
            {
                if (!ReferenceEquals(spare, next)) return;   // stopped meanwhile
                if (!ready) { Kill(next.Process); spare = null; return; }
                next.Ready = true;
                if (!busy) Adopt();
            }
        });
    }

    /// <summary>Puts a process that is ready in the place of the old one, between two turns.</summary>
    private void Adopt()
    {
        if (spare is not { Ready: true } next) return;
        var old = process;
        spare = null; process = next.Process; input = next.Input; errors = next.Errors;
        text = ""; turns = 1;
        Kill(old);
        _ = Task.Run(() => ReadLoop(next.Process));
    }

    /// <summary>Nothing runs or gets ready, so the next request would pay for the start.</summary>
    private bool Idle => !busy && waiting.Count == 0 && process is null && spare is null;

    private static void Kill(Process? p)
    {
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(true); } catch { }
    }

    private void Next()
    {
        if (busy) return;
        Adopt();
        if (waiting.Count == 0) return;
        var req = waiting[0]; waiting.RemoveAt(0);
        try { Start(); }
        catch (Exception e) { req.Finish(e); Next(); return; }
        busy = true; text = ""; turns++; reply = req;
        turnId++; answers = 0; lastWord = Environment.TickCount64;
        Watch(turnId);
        try
        {
            input!.Write(Message(req.Turn) + "\n");
            input.Flush();
        }
        catch (Exception) { Teardown(new BrainError("Claude stopped. Try again.")); }
    }

    private static string Message(string turn) =>
        new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = turn } }.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>A stalled reply ends the request. Late steps must never run on a changed screen.</summary>
    private void Watch(int id)
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(1000).ConfigureAwait(false);
                lock (gate)
                {
                    if (!busy || turnId != id) return;
                    // The first turn of a fresh process is slower.
                    var limit = Limit(quick, turns);
                    if (Environment.TickCount64 - lastWord < limit) continue;
                    Teardown(new BrainError("Claude took too long, so I stopped. Try again."));
                    if (Idle) Warm();
                    return;
                }
            }
        });
    }

    private void Start()
    {
        if (process is { HasExited: false }) return;
        var (p, i, tail) = Launch();
        text = ""; turns = 0;
        process = p; input = i; errors = tail;
        _ = Task.Run(() => ReadLoop(p));
    }

    /// <summary>Starts claude.exe. Nobody reads its answers yet.</summary>
    private (Process, StreamWriter, Tail) Launch()
    {
        var path = executableOverride ?? Executable()
            ?? throw new BrainError("Claude Code is not installed. Settings shows how to get it, or choose another AI there.");
        Directory.CreateDirectory(folder);
        // The prompt goes in a file: a long command line is fragile on Windows, and the file keeps quotes and line breaks exact.
        var promptFile = PromptFile(folder, Environment.ProcessId, system);
        try { WritePrompt(promptFile, system); }
        catch (Exception e) { throw new BrainError($"Murmur could not write a file it needs ({e.GetType().Name}). Check that the disk is not full and try again."); }
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in new[] { "-p", "--model", model, "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
                                  "--include-partial-messages", "--tools", "", "--strict-mcp-config", "--setting-sources", "",
                                  "--disable-slash-commands", "--no-session-persistence", "--system-prompt-file", promptFile })
            info.ArgumentList.Add(a);
        if (!quick) { info.ArgumentList.Add("--effort"); info.ArgumentList.Add("low"); }
        foreach (var key in info.Environment.Keys.ToList())
            if (Drops(key)) info.Environment.Remove(key);
        if (OperatingSystem.IsWindows() && !info.Environment.Keys.Any(k => k.Equals("CLAUDE_CODE_GIT_BASH_PATH", StringComparison.OrdinalIgnoreCase))
            && GitBash(File.Exists, Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                       Environment.GetEnvironmentVariable("LOCALAPPDATA")) is { } bash)
            info.Environment["CLAUDE_CODE_GIT_BASH_PATH"] = bash;
        if (quick) info.Environment["MAX_THINKING_TOKENS"] = "0";
        // Claude Code's own telemetry and other extra traffic stay off.
        info.Environment["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1";
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            var pathKey = info.Environment.Keys.FirstOrDefault(k => k.Equals("PATH", StringComparison.OrdinalIgnoreCase)) ?? "PATH";
            info.Environment[pathKey] = dir + Path.PathSeparator + (info.Environment.TryGetValue(pathKey, out var old) ? old : "");
        }
        var p = new Process { StartInfo = info };
        var tail = new Tail();
        p.ErrorDataReceived += (_, e) => { if (e.Data is { } line) tail.Add(line); };
        try { p.Start(); }
        catch (Exception e)
        {
            Diagnostics?.Invoke("claude start failed: " + e.GetType().Name + ": " + e.Message);
            throw new BrainError("Claude Code could not start: " + Core.Text.Prefix(e.Message, 120));
        }
        p.StandardInput.AutoFlush = false;
        p.BeginErrorReadLine();
        return (p, p.StandardInput, tail);
    }

    private static readonly object PromptGate = new();

    /// <summary>
    /// Writes the prompt once per process and content. The quick and strong sessions share one file and may start at the same
    /// moment, so writes are serialised and a file that is already there is left alone (a running claude.exe may be reading it).
    /// Files older than a week, from earlier runs, are removed.
    /// </summary>
    private static void WritePrompt(string file, string system)
    {
        lock (PromptGate)
        {
            var dir = Path.GetDirectoryName(file)!;
            Directory.CreateDirectory(dir);
            if (File.Exists(file)) return;
            foreach (var old in Directory.EnumerateFiles(dir, "system-*.txt"))
            {
                try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-7)) File.Delete(old); }
                catch (Exception) { }
            }
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, system, new UTF8Encoding(false));
            File.Move(temp, file, true);
        }
    }

    private async Task ReadLoop(Process p)
    {
        try
        {
            string? line;
            while ((line = await p.StandardOutput.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                lock (gate)
                {
                    if (!ReferenceEquals(p, process)) return;
                    Read(line);
                }
            }
        }
        catch (Exception) { }
        lock (gate) { if (!ReferenceEquals(p, process)) return; }
        // The output ended. Give the process a moment to exit and its error stream to drain, so the owner hears the real reason.
        int? code = null;
        try
        {
            if (await Task.Run(() => p.WaitForExit(2000)).ConfigureAwait(false))
            {
                await Task.WhenAny(Task.Run(() => p.WaitForExit()), Task.Delay(500)).ConfigureAwait(false);
                code = p.ExitCode;
            }
        }
        catch (Exception) { }
        Tail tail;
        lock (gate) tail = errors;
        var said = tail.Format(code);
        Diagnostics?.Invoke("claude exited" + (code is { } c ? $" with code {c}" : "") + (tail.Lines.Count > 0 ? ": " + string.Join(" | ", tail.Lines) : ""));
        lock (gate)
        {
            if (ReferenceEquals(p, process)) Teardown(new BrainError(said));
        }
    }

    private void Teardown(Exception? error)
    {
        var old = process;
        process = null; input = null; busy = false;
        Kill(old);
        var r = reply; reply = null;
        r?.Finish(error ?? new OperationCanceledException());
        if (error is null)
        {
            foreach (var w in waiting) w.Finish(new OperationCanceledException());
            waiting.Clear();
            Kill(spare?.Process); spare = null;
        }
        else Next();
    }

    private static JsonObject? Event(string raw) { try { return JsonNode.Parse(raw) as JsonObject; } catch (JsonException) { return null; } }
    private static bool Failed(JsonObject result) => result["is_error"] is JsonValue v && v.TryGetValue<bool>(out var bad) && bad;

    /// <summary>What to tell the owner when Claude Code gives a reason. Its own advice, such as /login, is for its own window.</summary>
    internal static string Plain(string why)
    {
        bool Says(params string[] any) => any.Any(a => why.Contains(a, StringComparison.OrdinalIgnoreCase));
        if (Says("/login", "not logged in", "authenticat", "invalid api key")) return SignedOutText;
        if (Says("unknown option")) return "Your Claude Code does not fit this Murmur. In PowerShell run  claude update  and try again.";
        if (Says("unable to connect", "connection error", "ENOTFOUND", "ECONNREFUSED", "ETIMEDOUT")) return "Claude cannot be reached. Check the internet connection and try again.";
        return "Claude: " + Core.Text.Prefix(why, 160);
    }

    private const string SignedOutText = "Claude is not signed in. In PowerShell run  claude auth login  and try again.";

    private void Read(string raw)
    {
        if (Event(raw) is not { } ev) return;
        switch ((string?)ev["type"])
        {
            case "stream_event":
            {
                var inner = ev["event"] as JsonObject;
                // A second answer in one turn is a retry. Its steps may already have run.
                if ((string?)inner?["type"] == "message_start")
                {
                    answers++;
                    if (answers > 1) { Teardown(new BrainError("Claude's reply broke off, so I stopped. Try again.")); return; }
                }
                if (inner?["delta"] is not JsonObject delta || (string?)delta["type"] != "text_delta" || (string?)delta["text"] is not { } more) return;
                text += more; lastWord = Environment.TickCount64;
                int cut;
                while ((cut = text.IndexOf('\n')) >= 0)
                {
                    reply?.Out.TryWrite(text[..cut]);
                    text = text[(cut + 1)..];
                }
                return;
            }
            case "result":
            {
                if (Failed(ev))
                {
                    var why = (string?)ev["result"] ?? "request failed";
                    reply?.Finish(new BrainError(Plain(why)));
                }
                else
                {
                    if (text.Length > 0) reply?.Out.TryWrite(text);
                    reply?.Finish();
                }
                reply = null; busy = false;
                // Every so many turns, so that a process that will not start is not tried after each one.
                if (turns % MostTurns == 0 && spare is null) Prepare();
                Next();
                return;
            }
        }
    }
}

/// <summary>The last lines Claude Code wrote to its error stream, so a failed start can say why.</summary>
public sealed class Tail
{
    private readonly object gate = new();
    private readonly Queue<string> lines = new();
    public const int Most = 10;

    public void Add(string line)
    {
        var t = line.Trim();
        if (t.Length == 0) return;
        lock (gate)
        {
            lines.Enqueue(Text.Prefix(t, 300));
            while (lines.Count > Most) lines.Dequeue();
        }
    }

    public IReadOnlyList<string> Lines { get { lock (gate) return lines.ToList(); } }

    /// <summary>What the owner sees when the process ended. Without any error text a signed-out login is the usual reason.</summary>
    public string Format(int? exitCode)
    {
        var last = Lines.Skip(Math.Max(0, Lines.Count - 2)).ToList();
        if (last.Count == 0) return "Claude stopped. If it happens again, run  claude auth login  in PowerShell to sign in.";
        var said = string.Join(" | ", last);
        var plain = ClaudeSession.Plain(said);
        return plain.StartsWith("Claude: ", StringComparison.Ordinal) ? $"Claude stopped{(exitCode is { } c ? $" (exit code {c})" : "")}: {Text.Prefix(said, 110)} Try again." : plain;
    }
}
