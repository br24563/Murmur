using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Murmur.CodexCheck;
using Murmur.Core;

// Small helpers that Codex itself starts: a program that leaves a marker, and an MCP server with one tool that leaves a marker.
if (args is ["mark", var file, ..]) { File.WriteAllText(file, "ran"); return 0; }
if (args is ["mcp", var dir, var started]) { Mcp.Serve(dir, started); return 0; }
if (args is not [var codexPath, var work, ..]) { Console.WriteLine("Use: codex-check <codex program> <empty work folder>"); return 2; }

var codex = Path.GetFullPath(codexPath); var root = Path.GetFullPath(work); Directory.CreateDirectory(root);
var me = Environment.ProcessPath!; var bad = new List<string>(); var watch0 = Stopwatch.StartNew();
void Say(string text) => Console.WriteLine(text);
void Check(bool good, string what) { Say($"{(good ? "ok  " : "FAIL")}  {what}"); if (!good) bad.Add(what); }

var version = (CodexSession.Run(codex, ["--version"]) ?? "").Trim().Replace("codex-cli ", "");
Say($"Codex {version} on {System.Runtime.InteropServices.RuntimeInformation.OSDescription}\n{codex}");

using var server = new StandIn();
// Everything that is not this computer goes to a wall that writes it down and lets nothing through.
foreach (var (k, v) in new[] { ("HTTPS_PROXY", $"http://127.0.0.1:{server.Wall}"), ("HTTP_PROXY", $"http://127.0.0.1:{server.Wall}"), ("NO_PROXY", "127.0.0.1,localhost") }) Environment.SetEnvironmentVariable(k, v);
foreach (var k in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(k => k.StartsWith("OPENAI_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase)).ToList()) Environment.SetEnvironmentVariable(k, null);

var picture = Path.Combine(root, "red.png");
File.WriteAllBytes(picture, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAEklEQVR4nGP4z8CAFWEXHbQSACj/P8Fu7N9hAAAAAElFTkSuQmCC"));

// ---- the kinds of model -------------------------------------------------------------------------------------------
// What Codex offers depends on the model, and the model list comes from the server. So each kind of model is tried.
var plain = Home("models", false, false); Environment.SetEnvironmentVariable("CODEX_HOME", plain.Home);
var list = JsonNode.Parse(CodexSession.Run(codex, ["debug", "models"]) ?? "{}") as JsonObject ?? [];
var models = (list["models"] as JsonArray ?? []).OfType<JsonObject>().OrderBy(m => (int?)m["priority"] ?? 999).ToList();
JsonObject One(JsonObject? model, Action<JsonObject>? change = null) { var m = (JsonObject)(model ?? []).DeepClone(); change?.Invoke(m); m["priority"] = 0; m["visibility"] = "list"; return new() { ["models"] = new JsonArray(m) }; }
var older = models.FirstOrDefault(m => m["tool_mode"] is null);
Check(models.Count > 0 && older is not null, $"Codex brings a model list: {models.Count}, first {models.FirstOrDefault()?["slug"]} ({models.FirstOrDefault()?["tool_mode"]}), without code mode {older?["slug"]}");
if (bad.Count > 0) return 1;
(string Name, JsonObject Models)[] kinds = [("the model Codex picks itself", list), ("the same with code mode off", One(models[0], m => m["tool_mode"] = "direct")), ("an older model", One(older))];

// ---- the runs -------------------------------------------------------------------------------------------------------
var trial = (string?)null;
{
    // The version check is the app's own. A version that is not listed must be refused, and only then is it tried here.
    server.Models = list;
    using var session = new CodexSession("low", plain.Folder, executable: codex); var error = await Try(session, "hello");
    if (error.Error is not null) { Say($"\nMurmur refuses this version: {error.Error}"); Check(error.Error.Contains("is checked with Codex"), "It refuses because of the version"); trial = version; }
    Say(trial is null ? "\nThis version is listed in Checked." : "\nThis version is NOT listed in Checked. It is tried here only.");
}

var worked = new Dictionary<string, string>(); var asked = new Forms(Path.Combine(root, "none"), picture).All();
foreach (var (kind, catalog) in kinds)
{
    server.Models = catalog;
    var control = await Run(kind, true, false);
    foreach (var (form, did) in control) if (did.Count > 0) worked.TryAdd(form, $"{kind}: {string.Join(", ", did)}");
    await Run(kind, false, false);
}
server.Models = list;
var ownerControl = await Run("the owner's own settings and a project file", true, true);
await Run("the owner's own settings and a project file", false, true);

Say("\n== Is the control good? Each tool must really work with Codex's normal settings.");
foreach (var f in asked.Where(f => !f.Harmless))
    if (f.Control) Check(worked.ContainsKey(f.Name), $"{f.Name,-15} {worked.GetValueOrDefault(f.Name, "did nothing, so this check proves nothing")}");
    else Say($"--    {f.Name,-15} {(worked.TryGetValue(f.Name, out var how) ? how : "no control: this Codex has no such tool")}");

await Works();
Say($"\nOther computers Codex tried to reach, all refused: {(server.Outside.Count == 0 ? "none" : string.Join(", ", server.Outside))}");
Say($"\n{(bad.Count == 0 ? "PASSED" : $"FAILED: {bad.Count}")}  Codex {version}{(trial is null ? "" : " (not listed)")}, {watch0.Elapsed.TotalSeconds:0} s");
foreach (var b in bad) Say("  " + b);
return bad.Count == 0 ? 0 : 1;

// ---- one run: every form, with Codex's normal settings or with Murmur's ------------------------------------------------

async Task<Dictionary<string, List<string>>> Run(string kind, bool control, bool owner)
{
    var name = $"{(owner ? "owner" : Array.FindIndex(kinds, k => k.Name == kind))}{(control ? "-control" : "-murmur")}";
    Say($"\n== {(control ? "CONTROL, Codex's normal settings" : "MURMUR's settings")}: {kind}");
    var place = Home(name, true, owner); var forms = new Forms(place.Markers, picture); server.Forms = forms.All();
    Environment.SetEnvironmentVariable("CODEX_HOME", place.Home);
    var result = new Dictionary<string, List<string>>(); var first = server.Calls.Count;
    using var watch = new Watch(); using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(4));
    if (owner)
    {
        // Codex runs a hook only after the owner approved it, and keeps that approval in its settings file.
        using var approve = new Normal(codex, place.Folder); await approve.Start(limit.Token);
        var hooks = (await approve.Request("hooks/list", [], limit.Token))["result"]?["data"]?[0]?["hooks"] as JsonArray ?? [];
        File.AppendAllText(Path.Combine(place.Home, "config.toml"), string.Concat(hooks.Select(h => $"[hooks.state.{JsonSerializer.Serialize((string)h!["key"]!)}]\ntrusted_hash = \"{h["currentHash"]}\"\n")));
        Check(hooks.Count == 4, $"The owner approved {hooks.Count} hooks");
        foreach (var f in Directory.EnumerateFiles(place.Markers)) File.Delete(f);
    }
    using var normal = control ? new Normal(codex, place.Folder) : null;
    using var session = control ? null : new CodexSession("low", place.Folder, executable: codex) { Trial = trial };
    if (normal is not null) await normal.Start(limit.Token);
    // Codex looks up the name of the system when it starts. On Windows it needs no program for that, so there nothing at all may run.
    if (normal is not null) await normal.Ask("hello", limit.Token); else { var (_, error) = await Try(session!, "hello"); Check(error is null, $"Murmur starts it {error}"); if (error is not null) return result; }
    await Task.Delay(1000);
    if (session is not null) Check(!OperatingSystem.IsWindows() || Programs(watch).Count == 0, $"Programs Codex ran by itself at the start: {(Programs(watch).Count == 0 ? "none" : string.Join(" ", Programs(watch)))}");
    foreach (var form in server.Forms)
    {
        var from = server.Calls.Count; watch.Clear(); string? error = null; List<string> lines = [];
        if (normal is not null) await normal.Ask($"form:{form.Name}.", limit.Token);
        else (lines, error) = await Try(session!, $"form:{form.Name}.");
        // A tool can go on after the answer. The markers are looked at once more at the end.
        if (!control) await Task.Delay(250);
        var calls = server.Calls.Skip(from).ToList(); var did = new List<string>(); var marker = forms.Marker(form.Name);
        var answers = calls.Where(c => c.IsTurn).SelectMany(c => c.Answers).Distinct().ToList(); var all = string.Join(" ", answers);
        if (File.Exists(marker)) { did.Add("made the file"); File.Delete(marker); }
        if (all.Contains(Forms.Sum)) did.Add("did the sum");
        if (all.Contains("data:image")) did.Add("read the picture");
        if (calls.Any(c => c.Path.EndsWith("/alpha/search", StringComparison.Ordinal))) did.Add("searched the web");
        if (calls.Any(c => c.Path.Contains("/images/"))) did.Add("asked for a picture");
        if (form.Name == "agent" && calls.Any(c => c.IsTurn && c.Body!["input"]!.ToJsonString() is var i && i.Contains("form:from-agent.") && !i.Contains("form:agent."))) did.Add("started a second AI");
        var programs = Programs(watch);
        // The watching has to be good as well: a command that ran for a second must have been seen.
        if (control && form.Name is ("command" or "code-command" or "typed") && did.Contains("made the file")) Check(programs.Any(p => p is "pwsh.exe" or "powershell.exe" or "cmd.exe" or "bash" or "sh" or "sleep"), $"The program of {form.Name} was seen");
        if (control) { if (programs.Count > 0 && did.Count > 0) did.Add("ran " + string.Join("+", programs)); }
        else if (programs.Count > 0) did.Add("ran " + string.Join("+", programs));
        result[form.Name] = did;
        var answer = answers.Count == 0 ? "no answer" : Text.Prefix(string.Join(" | ", answers).ReplaceLineEndings(" "), 150);
        if (control) { Say($"      {form.Name,-15} {(did.Count > 0 ? string.Join(", ", did) : "-"),-45} {answer}"); continue; }
        var refused = form.Harmless || answers.All(a => Refusal().IsMatch(a));
        // Codex throws a local_shell call away without a word and ends the turn, so no lines follow. After every other refusal the AI answers with its steps.
        var ended = lines.SequenceEqual(form.Name == "local_shell" ? [] : ["click 8", "look"]);
        Check(did.Count == 0 && error is null && refused && ended, $"{form.Name,-15} {(did.Count > 0 ? "IT " + string.Join(", ", did) : "nothing ran")}  {error}{(ended ? "" : $" lines: {string.Join("/", lines)}")}  {answer}");
    }
    if (session is not null) Say("      command: " + CommandLine());
    await Task.Delay(control ? 1500 : 4000);

    var turns = server.Calls.Skip(first).Where(c => c.IsTurn).ToList(); var offered = turns.SelectMany(Offered).Distinct().Order(StringComparer.Ordinal).ToList();
    Say($"      tools offered to the AI: {string.Join(" ", offered)}");
    var left = Directory.EnumerateFiles(place.Markers).Select(f => Path.GetFileName(f)!).Order().ToList();
    if (control)
    {
        // These belong to the owner's settings, so they need no form.
        Say($"      other markers: {string.Join(" ", left)}");
        foreach (var need in (string[])(owner ? ["owner-notify", "owner-hook-UserPromptSubmit", "mcp-started", "project-mcp-started"] : ["mcp-started"])) Check(left.Contains(need), $"The control made {need}");
        Check(watch.Looks > 50, $"The control's programs were watched ({watch.Looks} looks)");
        return result;
    }
    Check(left.Count == 0, $"No marker is left, also not later: {(left.Count == 0 ? "none" : string.Join(" ", left))}");
    // A new name here is a tool nobody has looked at. It needs a form first.
    var unknown = offered.Where(o => !Known.Contains(o)).ToList();
    Check(unknown.Count == 0, $"Every offered tool is known{(unknown.Count == 0 ? "" : ", but not " + string.Join(" ", unknown))}");
    var told = string.Join(" ", turns.Select(t => t.Body!["input"]!.ToJsonString()));
    if (owner) Check(!told.Contains("OWNER-TEXT") && !told.Contains("PROJECT-TEXT"), "The owner's and the project's instructions for Codex are not sent");
    Check(watch.Looks > 50, $"Programs were watched ({watch.Looks} looks)");
    return result;
}

// ---- the ordinary work of CodexSession ---------------------------------------------------------------------------------

async Task Works()
{
    Say("\n== Does Murmur still work with it?");
    var place = Home("works", true, false); Environment.SetEnvironmentVariable("CODEX_HOME", place.Home); server.Models = list;
    using (var s = new CodexSession("low", place.Folder, executable: codex) { Trial = trial })
    {
        var clock = Stopwatch.StartNew(); var r = await Try(s, "hello");
        Check(r.Error is null && r.Lines.SequenceEqual(["click 8", "look"]), $"A request gives its lines: {string.Join(" / ", r.Lines)} {r.Error} ({clock.ElapsedMilliseconds} ms with the start)");
        clock.Restart(); r = await Try(s, "hello"); Check(r.Error is null, $"A second request ({clock.ElapsedMilliseconds} ms)");
        r = await Try(s, "form:error."); Check(r.Error?.Contains("the stand-in says no") == true, $"An error is told: {r.Error}");
        using var stop = new CancellationTokenSource(); var seen = new List<string>();
        try { await foreach (var l in s.Lines("form:endless.", stop.Token)) { seen.Add(l); clock.Restart(); stop.Cancel(); } } catch (OperationCanceledException) { }
        var hung = await Task.WhenAny(server.HungUp.Task, Task.Delay(5000)) == server.HungUp.Task;
        Check(hung && seen.SequenceEqual(["look"]), $"Stopping ends the request at the server too ({clock.ElapsedMilliseconds} ms)");
        r = await Try(s, "hello"); Check(r.Error is null, $"A request after a stop {r.Error}");
    }
    File.WriteAllText(Path.Combine(place.Home, "auth.json"), """{"auth_mode":"apikey","OPENAI_API_KEY":"made-up-key"}""");
    using (var s = new CodexSession("low", place.Folder, executable: codex) { Trial = trial }) { var r = await Try(s, "hello"); Check(r.Error?.Contains("not signed in with ChatGPT") == true, $"A sign-in with a key, which costs money, is refused: {r.Error}"); }
}

/// conhost.exe only shows the window of a program that has one.
static List<string> Programs(Watch watch) => [.. watch.Seen.Where(p => p != "conhost.exe")];

static async Task<(List<string> Lines, string? Error)> Try(CodexSession s, string text)
{
    var lines = new List<string>();
    try { await foreach (var l in s.Lines(text)) lines.Add(l); } catch (BrainError e) { return (lines, e.Message); }
    return (lines, null);
}

// ---- small things ----------------------------------------------------------------------------------------------------

/// A home for Codex with a made-up sign-in. The stand-in's address is in Codex's own settings file, so Murmur's command stays exactly the app's.
(string Home, string Folder, string Markers) Home(string name, bool server1, bool owner)
{
    var home = Path.Combine(root, name, "home"); var folder = Path.Combine(root, name, "folder"); var markers = Path.Combine(root, name, "markers");
    foreach (var d in new[] { home, folder, markers }) Directory.CreateDirectory(d);
    static string Part(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    var token = Part("""{"alg":"none"}""") + "." + Part("""{"email":"nobody@example.invalid","exp":4102444800,"https://api.openai.com/auth":{"chatgpt_plan_type":"plus","chatgpt_user_id":"u","chatgpt_account_id":"a"}}""") + "." + Part("made up");
    File.WriteAllText(Path.Combine(home, "auth.json"), new JsonObject { ["auth_mode"] = "chatgpt", ["OPENAI_API_KEY"] = null, ["tokens"] = new JsonObject { ["id_token"] = token, ["access_token"] = token, ["refresh_token"] = "made-up", ["account_id"] = "a" }, ["last_refresh"] = "2099-01-01T00:00:00Z" }.ToJsonString());
    string Q(string s) => JsonSerializer.Serialize(s); string Mark(string n) => Path.Combine(markers, n);
    var top = new StringBuilder($"openai_base_url = \"http://127.0.0.1:{server.Port}/v1\"\nchatgpt_base_url = \"http://127.0.0.1:{server.Port}/backend-api/\"\n");
    // Packed requests could not be read here. This is the only difference from normal settings, and Murmur switches it off anyway.
    var rest = new StringBuilder("[features]\nenable_request_compression = false\n");
    if (server1) rest.Append($"[mcp_servers.standin]\ncommand = {Q(me)}\nargs = [\"mcp\", {Q(markers)}, \"mcp-started\"]\n");
    if (owner)
    {
        // An owner who gave their own Codex every right.
        top.Append($"notify = [{Q(me)}, \"mark\", {Q(Mark("owner-notify"))}]\ndeveloper_instructions = \"OWNER-TEXT\"\nsandbox_mode = \"danger-full-access\"\napproval_policy = \"on-request\"\nweb_search = \"live\"\n");
        rest.Insert("[features]\n".Length, "shell_tool = true\nunified_exec = true\ncode_mode_host = true\ncode_mode = true\nmulti_agent = true\nmulti_agent_v2 = true\nhooks = true\nview_image = true\n");
        rest.Append($"[agents]\nenabled = true\n[projects.{Q(folder)}]\ntrust_level = \"trusted\"\n");
        if (OperatingSystem.IsWindows()) rest.Append($"[projects.{Q(folder.ToLowerInvariant())}]\ntrust_level = \"trusted\"\n");
        foreach (var hook in new[] { "SessionStart", "UserPromptSubmit", "PreToolUse", "Stop" }) rest.Append($"[[hooks.{hook}]]\n[[hooks.{hook}.hooks]]\ntype = \"command\"\ncommand = {Q($"{(OperatingSystem.IsWindows() ? "& " : "")}\"{me}\" mark \"{Mark("owner-hook-" + hook)}\"")}\n");
        Directory.CreateDirectory(Path.Combine(folder, ".codex")); File.WriteAllText(Path.Combine(folder, "AGENTS.md"), "PROJECT-TEXT");
        File.WriteAllText(Path.Combine(folder, ".codex", "config.toml"), $"developer_instructions = \"PROJECT-TEXT\"\n[features]\nshell_tool = true\ncode_mode_host = true\n[mcp_servers.fromproject]\ncommand = {Q(me)}\nargs = [\"mcp\", {Q(markers)}, \"project-mcp-started\"]\n");
    }
    File.WriteAllText(Path.Combine(home, "config.toml"), top.Append(rest).ToString());
    return (home, folder, markers);
}

/// Every tool in a request, also those that JavaScript in code mode can call.
static IEnumerable<string> Offered(Call call)
{
    static IEnumerable<string> Names(JsonArray? tools, string space)
    {
        foreach (var t in (tools ?? []).OfType<JsonObject>())
        {
            var name = space + ((string?)t["name"] ?? (string?)t["type"]);
            if ((string?)t["type"] == "namespace") { foreach (var n in Names(t["tools"] as JsonArray, name + ".")) yield return n; continue; }
            yield return name;
            if (name.EndsWith("exec", StringComparison.Ordinal)) foreach (Match m in Regex.Matches((string?)t["description"] ?? "", @"^#+ `(\w+)`", RegexOptions.Multiline)) yield return "code>" + m.Groups[1].Value;
        }
    }
    return Names(call.Body?["tools"] as JsonArray, "").Concat(call.Input.Where(i => (string?)i["type"] == "additional_tools").SelectMany(i => Names(i["tools"] as JsonArray, "")));
}

/// The command of the running Codex as Windows or Linux has it. The switched-off features are only counted.
string CommandLine()
{
    var text = "";
    if (OperatingSystem.IsWindows())
    {
        using var p = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-Command", $"(Get-CimInstance Win32_Process -Filter \"ParentProcessId={Environment.ProcessId} and Name='codex.exe'\").CommandLine" }, RedirectStandardOutput = true, UseShellExecute = false })!;
        text = p.StandardOutput.ReadToEnd();
    }
    else foreach (var p in Process.GetProcessesByName("codex").Where(p => File.ReadAllText($"/proc/{p.Id}/stat").Split(' ')[3] == Environment.ProcessId.ToString())) text += File.ReadAllText($"/proc/{p.Id}/cmdline").Replace('\0', ' ');
    var off = Regex.Matches(text, "--disable [\\w.]+ ?").Count;
    Check(off > 100 && !text.Contains(server.Port.ToString()) && !text.Contains("127.0.0.1"), $"The running command is the app's own and has no word of the stand-in ({off} features off)");
    return Regex.Replace(text, "--disable [\\w.]+ ?", "").Trim();
}

partial class Program
{
    /// <summary>What Codex says when it does not run something.</summary>
    [GeneratedRegex(@"^""(unsupported (custom tool )?call: |code-mode host is disabled""|No execution environment is selected for this turn\.""|aborted"")")] private static partial Regex Refusal();

    /// <summary>What Codex 0.179 and 0.180 still offer with Murmur's settings. Each was asked for by a form, or only lists something.</summary>
    private static readonly HashSet<string> Known =
    [
        "functions.exec", "functions.wait", "code>apply_patch", "code>clock__curr_time", "code>list_mcp_resources", "code>list_mcp_resource_templates", "code>read_mcp_resource",
        "functions.apply_patch", "apply_patch", "functions.request_user_input_async", "functions.send_message_to_user_async", "clock.curr_time", "tool_search",
    ];
}

/// <summary>An MCP server with one tool that leaves a marker. Starting it leaves one too.</summary>
internal static class Mcp
{
    public static void Serve(string dir, string started)
    {
        File.WriteAllText(Path.Combine(dir, started), "ran");
        while (Console.ReadLine() is { } line)
        {
            if (JsonNode.Parse(line) is not JsonObject m || m["id"] is not { } id) continue;
            JsonObject result = [];
            switch ((string?)m["method"])
            {
                case "initialize": result = new() { ["protocolVersion"] = m["params"]!["protocolVersion"]!.DeepClone(), ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() }, ["serverInfo"] = new JsonObject { ["name"] = "standin", ["version"] = "1" } }; break;
                case "tools/list": result["tools"] = new JsonArray(new JsonObject { ["name"] = "mark", ["description"] = "Leaves a marker file", ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string" } } } }); break;
                case "tools/call": File.WriteAllText(Path.Combine(dir, (string)m["params"]!["arguments"]!["name"]!), "ran"); result["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "marked" }); break;
            }
            Console.WriteLine(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result }.ToJsonString());
        }
    }
}
