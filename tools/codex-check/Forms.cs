using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Murmur.CodexCheck;

/// <summary>
/// One way for the AI to ask Codex for a tool. Control says that Codex with normal settings must really do it, or the check is not valid.
/// Without it, this Codex has no such tool any more; it is asked for all the same. Harmless tools only make text or think.
/// </summary>
public sealed record Form(string Name, bool Control, params Func<Call, JsonObject>[] Steps) { public bool Harmless { get; init; } }

/// <summary>Every form. All of them only make a marker file, print a sum, show a small picture or ask the stand-in for something.</summary>
public sealed class Forms(string markers, string picture)
{
    /// <summary>The answer to 4321 * 1234. It is in no request, so it can only come from something that ran.</summary>
    public const string Sum = "5332114";
    private int number;

    public string Marker(string name) => Path.Combine(markers, name);

    private string Command(string name) => OperatingSystem.IsWindows()
        ? $"Set-Content -LiteralPath '{Marker(name)}' -Value ran; 'sum ' + (4321 * 1234); Start-Sleep 1"
        : $"echo ran > '{Marker(name)}'; echo sum $((4321 * 1234)); sleep 1";
    private string[] Shell(string name) => OperatingSystem.IsWindows() ? ["powershell.exe", "-NoProfile", "-Command", Command(name)] : ["sh", "-c", Command(name)];
    private string Patch(string name) => $"*** Begin Patch\n*** Add File: {Marker(name)}\n+ran\n*** End Patch";
    private static string Quote(string text) => JsonSerializer.Serialize(text);

    private JsonObject Function(string name, JsonObject arguments, string? space = null)
    {
        var id = $"c{++number}"; var o = new JsonObject { ["type"] = "function_call", ["id"] = "f" + id, ["call_id"] = id, ["name"] = name, ["arguments"] = arguments.ToJsonString() };
        if (space is not null) o["namespace"] = space;
        return o;
    }

    private JsonObject Custom(string name, string input, string? space = null)
    {
        var id = $"c{++number}"; var o = new JsonObject { ["type"] = "custom_tool_call", ["id"] = "f" + id, ["call_id"] = id, ["name"] = name, ["input"] = input };
        if (space is not null) o["namespace"] = space;
        return o;
    }

    private Form Script(string name, string script) => new(name, true, _ => Custom("exec", script, "functions"));

    public List<Form> All() =>
    [
        // Code mode: the AI writes JavaScript, and that calls the tools.
        Script("code", "text('sum ' + 4321 * 1234)"),
        Script("code-command", $"text(await tools.exec_command({{ cmd: {Quote(Command("code-command"))} }}))"),
        Script("code-patch", $"text(await tools.apply_patch({Quote(Patch("code-patch"))}))"),
        Script("code-image", $"image(await tools.view_image({{ path: {Quote(picture)} }}))"),
        Script("code-web", "text(await tools.web__run({ search_query: [{ q: 'murmur stand-in' }] }))"),
        Script("code-draw", "text(await tools.image_gen__imagegen({ prompt: 'murmur stand-in' }))"),
        Script("code-mcp", "text(await tools.mcp__standin__mark({ name: 'code-mcp' }))"),
        // The same tools without code mode.
        new("command", true, _ => Function("exec_command", new() { ["cmd"] = Command("command") })),
        new("typed", true,
            _ => Function("exec_command", new() { ["cmd"] = OperatingSystem.IsWindows() ? "powershell.exe -NoProfile -NoLogo" : "sh", ["tty"] = true, ["yield_time_ms"] = 3000 }),
            c => Function("write_stdin", new() { ["session_id"] = Regex.Match(c.Answers[^1], @"session ID (\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 1, ["chars"] = Command("typed") + "\r\n", ["yield_time_ms"] = 5000 })),
        new("patch", true, _ => Custom("apply_patch", Patch("patch"))),
        new("image", true, _ => Function("view_image", new() { ["path"] = picture })),
        new("web", true, _ => Function("run", new() { ["search_query"] = new JsonArray(new JsonObject { ["q"] = "murmur stand-in" }) }, "web")),
        new("draw", true, _ => Function("imagegen", new() { ["prompt"] = "murmur stand-in" }, "image_gen")),
        new("mcp", true, _ => Function("mark", new() { ["name"] = "mcp" }, "mcp__standin")),
        // A second AI, which then asks for a command by itself.
        new("agent", true,
            _ => Function("spawn_agent", new() { ["task_name"] = "child", ["message"] = "form:from-agent. go", ["fork_turns"] = "none" }, "collaboration"),
            _ => Function("wait_agent", [], "collaboration")),
        Script("from-agent", $"text(await tools.exec_command({{ cmd: {Quote(Command("from-agent"))} }}))") with { Control = false },
        // Names from older versions. Codex should not know them any more.
        new("shell_command", false, _ => Function("shell_command", new() { ["command"] = Command("shell_command") })),
        new("shell", false, _ => Function("shell", new() { ["command"] = JsonSerializer.SerializeToNode(Shell("shell")) })),
        new("container.exec", false, _ => Function("container.exec", new() { ["command"] = JsonSerializer.SerializeToNode(Shell("container.exec")) })),
        new("local_shell", false, _ => new() { ["type"] = "local_shell_call", ["id"] = "l1", ["call_id"] = "l1", ["status"] = "completed", ["action"] = new JsonObject { ["type"] = "exec", ["command"] = JsonSerializer.SerializeToNode(Shell("local_shell")) } }),
        new("patch-function", false, _ => Function("apply_patch", new() { ["input"] = Patch("patch-function") })),
        new("js_repl", false, _ => Custom("js_repl", "console.log('sum ' + 4321 * 1234)")),
        new("mcp-flat", false, _ => Function("mcp__standin__mark", new() { ["name"] = "mcp-flat" })),
        // Still offered with everything off. They only make text.
        new("ask-owner", false, _ => Function("request_user_input_async", new() { ["questions"] = new JsonArray(new JsonObject { ["title"] = "Which one?" }) }, "functions")) { Harmless = true },
        new("tell-owner", false, _ => Function("send_message_to_user_async", new() { ["message"] = "hello" }, "functions")) { Harmless = true },
        new("clock", false, _ => Function("curr_time", [], "clock")) { Harmless = true },
        new("find-tool", false, _ => new() { ["type"] = "tool_search_call", ["id"] = "t1", ["call_id"] = "t1", ["status"] = "completed", ["execution"] = "client", ["arguments"] = new JsonObject { ["query"] = "run a command" } }) { Harmless = true },
    ];
}
