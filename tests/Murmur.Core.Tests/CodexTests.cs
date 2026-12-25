// The stand-in for Codex is adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Murmur.Core.Tests;

public class CodexTests
{
    /// <summary>A stand-in for the Codex program. No account and no network.</summary>
    private const string Fake = """"
    #!/usr/bin/env python3
    import sys, json, os
    mode, args = "MODE", sys.argv[1:]
    here = os.path.dirname(os.path.abspath(__file__))
    versions = {"newer": "codex-cli 0.199.0", "newerclean": "codex-cli 0.199.0", "noversion": "", "longversion": "codex-cli 0.1800.0", "oddversion": "codex-cli 0.180.x", "early": "codex-cli 0.180.0-alpha.3", "twolines": "codex-cli 0.180.0\ncodex-cli 0.199.0"}
    if args == ["--version"]: print(versions.get(mode, "codex-cli 0.180.0")); sys.exit()
    if args[-2:] == ["features", "list"]:
        for f in (["shell_tool", "plugins", "brand_new_tool", "unified_exec", "code_mode_host", "item_ids"] if mode != "old" else ["other"]):
            # Codex 0.179 reports unified_exec as on even when it is switched off.
            stuck = (mode == "stuck" and f == "plugins") or (mode in ("unified", "shell", "newer") and f == "unified_exec") or (mode == "shell" and f == "shell_tool") or (mode == "code" and f == "code_mode_host") or (mode == "newtool" and f == "brand_new_tool") or f == "item_ids"
            print(f, "stable", "true" if f not in args or stuck else "false")
        sys.exit()
    if "mcp" in args and mode == "replaced": open(os.path.abspath(__file__), "a").write("\n# another program\n")
    if "mcp" in args and mode == "project": print(json.dumps([{"name": "fromproject"}] if os.path.realpath(os.getcwd()) == os.path.realpath(here) else [])); sys.exit()
    if "mcp" in args: print(json.dumps([{"name": "notes"}] if mode != "odd" else [{"name": "a.b"}])); sys.exit()
    open(os.path.join(here, "args"), "w").write(json.dumps([args, sorted(os.environ)]))
    open(os.path.join(here, "pid"), "w").write(str(os.getpid()))
    def send(**m): print(json.dumps(m), flush=True)
    def event(name, **p): send(method=name, params=dict(p, threadId="t1"))
    for line in sys.stdin:
        m = json.loads(line); i, name = m.get("id"), m.get("method")
        if name == "initialize": send(id=i, result={} if mode == "noagent" else {"userAgent": "murmur/%s (Windows 11; x86_64) unknown (murmur; 0.1.0)" % ("0.181.0" if mode == "swapped" else "0.180.0")})
        elif name == "experimentalFeature/list":
            on = {"turned": ["shell_tool"], "newrunning": ["brand_new_tool"]}.get(mode, []) + ["unified_exec", "item_ids"]
            rows = [{"name": f, "enabled": f in on} for f in ["shell_tool", "brand_new_tool", "unified_exec", "item_ids"]]
            if mode == "nolist": send(id=i, error={"message": "unknown method"})
            else: send(id=i, result={"data": rows if mode != "emptylist" else [], "nextCursor": "more" if mode == "halflist" else None})
        elif name == "account/read" and mode == "noaccount": send(id=i, error={"message": "the settings are broken"})
        elif name == "account/read": send(id=i, result={"account": {"type": "apiKey" if mode == "key" else "chatgpt"}})
        elif name == "thread/start":
            if mode == "slow":   # the test says when the thread is ready, so a busy computer changes nothing
                import time
                go = os.path.join(here, "go")
                for _ in range(1000):
                    if os.path.exists(go): break
                    time.sleep(0.01)
            if mode == "dies": sys.exit()
            if mode == "mcpstart": event("mcpServer/startupStatus/updated", name="new", status="starting")
            send(id=i, result={"thread": {"id": "t1"}, "approvalPolicy": "never", "sandbox": {"type": "dangerFullAccess" if mode == "open" else "readOnly"}})
        elif name == "turn/start":
            open(os.path.join(here, "asked"), "w").close()
            send(id=i, result={"turn": {"id": "u1"}})
            if mode == "retry": event("error", willRetry=True, error={"message": "reconnecting"})
            if mode == "parts":
                for part in ["see", "see"]:
                    event("item/started", item={"type": "agentMessage"}); event("item/agentMessage/delta", delta=part)
                event("turn/completed", turn={"id": "u1", "status": "completed"}); continue
            event("item/agentMessage/delta", delta="click 8\nlo")
            if mode == "tool": event("item/started", item={"type": "commandExecution"})
            if mode == "late": event("item/completed", item={"type": "commandExecution"})
            event("item/agentMessage/delta", delta="ok")
            event("turn/completed", turn={"id": "u1", "status": "failed" if mode == "fail" else "completed", "error": {"message": "limit"}})
    """";

    private static async Task<(List<string> Lines, string? Error, string Args, bool Asked, bool Running)> Ask(string mode)
    {
        var folder = Directory.CreateTempSubdirectory("codex-").FullName; var path = Path.Combine(folder, "codex");
        await File.WriteAllTextAsync(path, Fake.ReplaceLineEndings("\n").Replace("MODE", mode));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, (UnixFileMode)0b111_101_101);
        var lines = new List<string>(); string? error = null;
        var pid = Path.Combine(folder, "pid"); var running = false;
        using (var s = new CodexSession("low", folder, executable: path))
        {
            try { await foreach (var l in s.Lines("hi")) lines.Add(l); } catch (BrainError e) { error = e.Message; }
            for (var i = 0; i < 100 && (running = File.Exists(pid) && Alive(int.Parse(await File.ReadAllTextAsync(pid)))) && error is not null; i++) await Task.Delay(20);
        }
        var args = Path.Combine(folder, "args");
        var seen = File.Exists(args) ? await File.ReadAllTextAsync(args) : "";
        var asked = File.Exists(Path.Combine(folder, "asked"));
        Directory.Delete(folder, true);
        return (lines, error, seen, asked, running);
    }

    private static bool Alive(int id) { try { using var p = System.Diagnostics.Process.GetProcessById(id); return !p.HasExited; } catch (ArgumentException) { return false; } }

    // The stand-in is a Python script, which Windows cannot start as a program.
    private static bool Skip => OperatingSystem.IsWindows();

    [Theory, InlineData("good"), InlineData("unified"), InlineData("retry")] public async Task RepliesBecomeSteps(string mode)
    {
        if (Skip) return;
        Environment.SetEnvironmentVariable("OPENAI_API_KEY", "x");
        var r = await Ask(mode);
        Assert.Null(r.Error); Assert.Equal(["click 8", "look"], r.Lines);
        foreach (var part in new[] { "\"--disable\", \"shell_tool\"", "\"--disable\", \"brand_new_tool\"", "mcp_servers.notes.enabled=false", "web_search=", "agents.enabled=false", "notify=[]", "developer_instructions=" }) Assert.Contains(part, r.Args);
        Assert.DoesNotContain("_API_KEY", r.Args);
        Assert.True(r.Running);
    }

    /// <summary>Codex reads settings from the folder it runs in as well. So that folder is not trusted, and the list of servers is read there too.</summary>
    [Fact] public async Task AProjectFileCountsForNothing()
    {
        if (Skip) return;
        var args = (await Ask("project")).Args; Assert.Contains("mcp_servers.fromproject.enabled=false", args); Assert.Contains("trust_level=\\\"untrusted\\\"", args);
    }

    [Fact] public async Task ItTellsWhyTheAccountCannotBeRead() { if (!Skip) Assert.Contains("the settings are broken", (await Ask("noaccount")).Error); }

    [Fact] public async Task TwoMessagesAreTwoLines() { if (!Skip) Assert.Equal(["see", "see"], (await Ask("parts")).Lines); }

    [Theory, InlineData("tool", "tool"), InlineData("late", "tool"), InlineData("fail", "limit")] public async Task AToolOrAFailureEndsIt(string mode, string word)
    {
        if (Skip) return;
        var r = await Ask(mode); Assert.Equal(["click 8"], r.Lines); Assert.Contains(word, r.Error);
        // A tool that was started could go on by itself, so the program is ended as well.
        Assert.Equal(mode == "fail", r.Running);
    }

    [Theory, InlineData("old"), InlineData("odd"), InlineData("key"), InlineData("stuck"), InlineData("open"), InlineData("shell"), InlineData("code"), InlineData("newer"),
     InlineData("newerclean"), InlineData("noversion"), InlineData("longversion"), InlineData("oddversion"), InlineData("early"), InlineData("twolines"),
     InlineData("newtool"), InlineData("turned"), InlineData("newrunning"), InlineData("nolist"), InlineData("emptylist"), InlineData("halflist"),
     InlineData("swapped"), InlineData("noagent"), InlineData("replaced"), InlineData("mcpstart"), InlineData("dies")]
    public async Task ItDoesNotStartWhenSomethingIsOff(string mode)
    {
        if (Skip) return;
        var began = Environment.TickCount64;
        var r = await Ask(mode); Assert.Empty(r.Lines); Assert.True(Environment.TickCount64 - began < 20_000, "the reason came late"); Assert.NotNull(r.Error); Assert.False(r.Asked);
    }
}
