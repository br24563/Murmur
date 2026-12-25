using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace Murmur.CodexCheck;

/// <summary>The control: the same Codex, the same stand-in and the same requests, but with Codex's normal settings. It may do everything.</summary>
public sealed class Normal : IDisposable
{
    private readonly Process process;
    private readonly string folder;
    private int number;

    public Normal(string codex, string folder)
    {
        this.folder = folder;
        var info = new ProcessStartInfo(codex) { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false) };
        info.ArgumentList.Add("app-server");
        process = Process.Start(info)!;
        process.ErrorDataReceived += (_, _) => { }; process.BeginErrorReadLine();
    }

    public async Task Start(CancellationToken token)
    {
        await Request("initialize", new() { ["clientInfo"] = new JsonObject { ["name"] = "control", ["title"] = "Control", ["version"] = "0.1.0" }, ["capabilities"] = new JsonObject { ["experimentalApi"] = true } }, token);
        await Send(new() { ["method"] = "initialized", ["params"] = new JsonObject() });
    }

    public async Task Ask(string text, CancellationToken token)
    {
        var started = await Request("thread/start", new() { ["ephemeral"] = true, ["cwd"] = folder, ["approvalPolicy"] = "never", ["sandbox"] = "danger-full-access" }, token);
        var id = (string?)started["result"]?["thread"]?["id"] ?? throw new InvalidOperationException("The control did not start: " + started.ToJsonString());
        await Request("turn/start", new() { ["threadId"] = id, ["input"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text, ["text_elements"] = new JsonArray() }), ["effort"] = "low" }, token);
        while (true) if (await Read(token) is var m && (string?)m["method"] == "turn/completed" && (string?)m["params"]?["threadId"] == id) return;
    }

    public async Task<JsonObject> Request(string method, JsonObject parameters, CancellationToken token)
    {
        var id = ++number; await Send(new() { ["id"] = id, ["method"] = method, ["params"] = parameters });
        while (true) if (await Read(token) is var m && m["method"] is null && m["id"] is JsonValue v && v.TryGetValue<int>(out var got) && got == id) return m;
    }

    private async Task Send(JsonObject m) { await process.StandardInput.WriteAsync(m.ToJsonString() + "\n"); await process.StandardInput.FlushAsync(); }
    private async Task<JsonObject> Read(CancellationToken token) => JsonNode.Parse(await process.StandardOutput.ReadLineAsync(token) ?? throw new InvalidOperationException("The control stopped")) as JsonObject ?? [];

    public void Dispose() { try { process.Kill(true); process.WaitForExit(5000); } catch (InvalidOperationException) { } process.Dispose(); }
}
