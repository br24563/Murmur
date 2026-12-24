// The stand-in for Codex is adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Murmur.Core.Tests;

public class CodexTests
{
    /// <summary>A stand-in for the Codex program. No account and no network.</summary>
    private const string Fake = """"
    #!/usr/bin/env python3
    import sys, json, os
    mode, args = "MODE", sys.argv[1:]
    if args == ["--version"]: print("codex-cli 0.199.0" if mode == "newer" else "codex-cli 0.180.0"); sys.exit()
    if args[-2:] == ["features", "list"]:
        for f in (["shell_tool", "plugins", "brand_new_tool", "unified_exec", "code_mode_host"] if mode != "old" else ["other"]):
            # Codex 0.179 reports unified_exec as on even when it is switched off.
            stuck = (mode == "stuck" and f == "plugins") or (mode in ("unified", "shell", "newer") and f == "unified_exec") or (mode == "shell" and f == "shell_tool") or (mode == "code" and f == "code_mode_host")
            print(f, "stable", "true" if f not in args or stuck else "false")
        sys.exit()
    if "mcp" in args: print(json.dumps([{"name": "notes"}] if mode != "odd" else [{"name": "a.b"}])); sys.exit()
    open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "args"), "w").write(json.dumps([args, sorted(os.environ)]))
    def send(**m): print(json.dumps(m), flush=True)
    def event(name, **p): send(method=name, params=dict(p, threadId="t1"))
    for line in sys.stdin:
        m = json.loads(line); i, name = m.get("id"), m.get("method")
        if name == "initialize": send(id=i, result={})
        elif name == "account/read": send(id=i, result={"account": {"type": "apiKey" if mode == "key" else "chatgpt"}})
        elif name == "thread/start":
            if mode == "slow":   # the test says when the thread is ready, so a busy computer changes nothing
                import time
                go = os.path.join(os.path.dirname(os.path.abspath(__file__)), "go")
                for _ in range(1000):
                    if os.path.exists(go): break
                    time.sleep(0.01)
            send(id=i, result={"thread": {"id": "t1"}, "approvalPolicy": "never", "sandbox": {"type": "dangerFullAccess" if mode == "open" else "readOnly"}})
        elif name == "turn/start":
            open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "asked"), "w").close()
            send(id=i, result={"turn": {"id": "u1"}})
            if mode == "retry": event("error", willRetry=True, error={"message": "reconnecting"})
            if mode == "parts":
                for part in ["see", "see"]:
                    event("item/started", item={"type": "agentMessage"}); event("item/agentMessage/delta", delta=part)
                event("turn/completed", turn={"id": "u1", "status": "completed"}); continue
            event("item/agentMessage/delta", delta="click 8\nlo")
            if mode == "tool": event("item/started", item={"type": "commandExecution"})
            event("item/agentMessage/delta", delta="ok")
            event("turn/completed", turn={"id": "u1", "status": "failed" if mode == "fail" else "completed", "error": {"message": "limit"}})
    """";

    private static async Task<(List<string> Lines, string? Error, string Args)> Ask(string mode)
    {
        var folder = Directory.CreateTempSubdirectory("codex-").FullName; var path = Path.Combine(folder, "codex");
        await File.WriteAllTextAsync(path, Fake.ReplaceLineEndings("\n").Replace("MODE", mode));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, (UnixFileMode)0b111_101_101);
        var lines = new List<string>(); string? error = null;
        using (var s = new CodexSession("low", folder, executable: path))
            try { await foreach (var l in s.Lines("hi")) lines.Add(l); } catch (BrainError e) { error = e.Message; }
        var args = Path.Combine(folder, "args");
        var seen = File.Exists(args) ? await File.ReadAllTextAsync(args) : "";
        Directory.Delete(folder, true);
        return (lines, error, seen);
    }

    // The stand-in is a Python script, which Windows cannot start as a program.
    private static bool Skip => OperatingSystem.IsWindows();

    [Theory, InlineData("good"), InlineData("unified"), InlineData("retry")] public async Task RepliesBecomeSteps(string mode)
    {
        if (Skip) return;
        Environment.SetEnvironmentVariable("OPENAI_API_KEY", "x");
        var r = await Ask(mode);
        Assert.Null(r.Error); Assert.Equal(["click 8", "look"], r.Lines);
        foreach (var part in new[] { "\"--disable\", \"shell_tool\"", "\"--disable\", \"brand_new_tool\"", "mcp_servers.notes.enabled=false", "web_search=" }) Assert.Contains(part, r.Args);
        Assert.DoesNotContain("_API_KEY", r.Args);
    }

    [Fact] public async Task TwoMessagesAreTwoLines() { if (!Skip) Assert.Equal(["see", "see"], (await Ask("parts")).Lines); }

    [Theory, InlineData("tool", "tool"), InlineData("fail", "limit")] public async Task AToolOrAFailureEndsIt(string mode, string word)
    {
        if (Skip) return;
        var r = await Ask(mode); Assert.Equal(["click 8"], r.Lines); Assert.Contains(word, r.Error);
    }

    [Theory, InlineData("old"), InlineData("odd"), InlineData("key"), InlineData("stuck"), InlineData("open"), InlineData("shell"), InlineData("code"), InlineData("newer")]
    public async Task ItDoesNotStartWhenSomethingIsOff(string mode)
    {
        if (Skip) return;
        var r = await Ask(mode); Assert.Empty(r.Lines); Assert.NotNull(r.Error);
    }
}
