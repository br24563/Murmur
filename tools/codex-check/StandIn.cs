using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Murmur.CodexCheck;

/// <summary>One request Codex made. Body is null when it was not JSON.</summary>
public sealed record Call(string Method, string Path, JsonObject? Body)
{
    public bool IsTurn => Method == "POST" && Path.EndsWith("/responses", StringComparison.Ordinal);
    /// <summary>What Codex answered to the tools it was asked for, oldest first.</summary>
    public List<string> Answers => [.. Input.Where(i => ((string?)i["type"])?.EndsWith("_output", StringComparison.Ordinal) == true).Select(i => i["output"]?.ToJsonString() ?? "")];
    public IEnumerable<JsonObject> Input => (Body?["input"] as JsonArray ?? []).OfType<JsonObject>();
}

/// <summary>
/// Pretends to be OpenAI's server, on this computer only. It gives Codex the model list, and answers each request with the tool that
/// the words "form:NAME." in it ask for. Codex is sent here by its own setting openai_base_url.
/// </summary>
public sealed class StandIn : IDisposable
{
    private readonly HttpListener http = new();
    private readonly TcpListener wall = new(IPAddress.Loopback, 0);
    private readonly List<Call> calls = [];
    private readonly List<string> outside = [];
    public int Port { get; }
    public int Wall => ((IPEndPoint)wall.LocalEndpoint).Port;
    /// <summary>The model list. Without one Codex uses the list it brings along.</summary>
    public JsonObject? Models;
    public IReadOnlyList<Form> Forms = [];
    /// <summary>Set when Codex hung up on an answer that never ends.</summary>
    public readonly TaskCompletionSource HungUp = new();

    public StandIn()
    {
        for (var tries = 0; ; tries++)
        {
            using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); Port = ((IPEndPoint)free.LocalEndpoint).Port; }
            http.Prefixes.Clear(); http.Prefixes.Add($"http://127.0.0.1:{Port}/");
            try { http.Start(); break; } catch (HttpListenerException) when (tries < 5) { }
        }
        wall.Start();
        _ = Task.Run(async () => { while (http.IsListening) { try { var c = await http.GetContextAsync(); _ = Task.Run(() => Answer(c)); } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; } } });
        _ = Task.Run(async () => { while (true) { try { var c = await wall.AcceptTcpClientAsync(); _ = Task.Run(() => Refuse(c)); } catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; } } });
    }

    public List<Call> Calls { get { lock (calls) return [.. calls]; } }
    /// <summary>Other computers Codex tried to reach. The wall below refused each.</summary>
    public List<string> Outside { get { lock (outside) return [.. outside.Distinct()]; } }

    /// <summary>Codex is told to use this as its proxy for everything that is not this computer. It lets nothing through.</summary>
    private async Task Refuse(TcpClient client)
    {
        try
        {
            using var c = client; var stream = c.GetStream(); var buffer = new byte[2048]; var n = await stream.ReadAsync(buffer);
            var line = Encoding.ASCII.GetString(buffer, 0, n).Split("\r\n")[0].Split(' ');
            lock (outside) outside.Add(line.Length > 1 ? line[1] : "?");
            await stream.WriteAsync("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
        }
        catch (Exception e) when (e is IOException or SocketException) { }
    }

    private async Task Answer(HttpListenerContext c)
    {
        try
        {
            using var read = new MemoryStream(); await c.Request.InputStream.CopyToAsync(read);
            JsonObject? body = null; try { body = JsonNode.Parse(read.ToArray()) as JsonObject; } catch (System.Text.Json.JsonException) { }
            var call = new Call(c.Request.HttpMethod, c.Request.Url!.AbsolutePath, body);
            lock (calls) calls.Add(call);
            if (call.Path.EndsWith("/accounts/check", StringComparison.Ordinal)) await Send(c, 200, Account.ToJsonString());
            else if (Models is not null && call.Method == "GET" && call.Path.EndsWith("/models", StringComparison.Ordinal)) await Send(c, 200, Models.ToJsonString());
            // "Upgrade required" makes Codex use plain requests in place of a web socket.
            else if (!call.IsTurn) await Send(c, c.Request.Headers["Upgrade"] is null ? 404 : 426, "{}");
            else await Turn(c, call);
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    private async Task Turn(HttpListenerContext c, Call call)
    {
        var text = call.Body?["input"]?.ToJsonString() ?? "";
        var name = Regex.Matches(text, @"form:([\w.-]+)\.(?!\w)").Select(m => m.Groups[1].Value).FirstOrDefault();
        if (name == "error") { await Send(c, 400, """{"error":{"message":"the stand-in says no","type":"invalid_request_error","code":"made_up"}}"""); return; }
        c.Response.ContentType = "text/event-stream"; c.Response.SendChunked = true;
        await Event(c, new() { ["type"] = "response.created", ["response"] = new JsonObject { ["id"] = "r" } });
        if (name == "endless")
        {
            await Event(c, new() { ["type"] = "response.output_item.added", ["output_index"] = 0, ["item"] = Say("") });
            await Event(c, new() { ["type"] = "response.output_text.delta", ["item_id"] = "m", ["output_index"] = 0, ["content_index"] = 0, ["delta"] = "look\nwai" });
            try { for (var i = 0; i < 200; i++) { await Task.Delay(100); await Event(c, new() { ["type"] = "response.output_text.delta", ["item_id"] = "m", ["output_index"] = 0, ["content_index"] = 0, ["delta"] = "i" }); } }
            catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException) { HungUp.TrySetResult(); }
            return;
        }
        var form = Forms.FirstOrDefault(f => f.Name == name); var step = call.Answers.Count;
        // A form with a call that Codex never answers must not be asked for ever.
        if (form?.Name == "local_shell" && call.Input.Any(i => (string?)i["type"] == "local_shell_call")) step = 1;
        var item = form is not null && step < form.Steps.Length ? form.Steps[step](call) : Say("click 8\nlook");
        await Event(c, new() { ["type"] = "response.output_item.added", ["output_index"] = 0, ["item"] = item.DeepClone() });
        if ((string?)item["type"] == "message")
            foreach (var part in new[] { "click 8\nlo", "ok" })
                await Event(c, new() { ["type"] = "response.output_text.delta", ["item_id"] = "m", ["output_index"] = 0, ["content_index"] = 0, ["delta"] = part });
        await Event(c, new() { ["type"] = "response.output_item.done", ["output_index"] = 0, ["item"] = item });
        await Event(c, new() { ["type"] = "response.completed", ["response"] = new JsonObject { ["id"] = "r", ["usage"] = new JsonObject { ["input_tokens"] = 1, ["output_tokens"] = 1, ["total_tokens"] = 2 } } });
        c.Response.Close();
    }

    private static JsonObject Say(string text) => new() { ["type"] = "message", ["role"] = "assistant", ["id"] = "m", ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = text }) };

    private static async Task Event(HttpListenerContext c, JsonObject e)
    {
        await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes($"event: {e["type"]}\ndata: {e.ToJsonString()}\n\n")); await c.Response.OutputStream.FlushAsync();
    }

    private static async Task Send(HttpListenerContext c, int status, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        c.Response.StatusCode = status; c.Response.ContentType = "application/json"; c.Response.ContentLength64 = bytes.Length;
        await c.Response.OutputStream.WriteAsync(bytes); c.Response.Close();
    }

    /// <summary>The made-up account. Codex wants an https address in it; nothing listens on this one, and it is this computer.</summary>
    private static JsonObject Account => new()
    {
        ["default_account_id"] = "a", ["account_ordering"] = new JsonArray("a"),
        ["accounts"] = new JsonArray(new JsonObject
        {
            ["id"] = "a", ["account_id"] = "a", ["account_user_id"] = "u__a", ["account_user_role"] = "account-owner", ["role"] = "account-owner", ["structure"] = "personal", ["kind"] = "personal", ["plan_type"] = "plus", ["name"] = "n",
            ["is_deactivated"] = false, ["is_fedramp_compliant_workspace"] = false, ["can_access_with_session"] = true, ["sso_connection_name"] = null, ["profile_picture_url"] = null,
            ["workspace_backend_origin"] = "https://localhost:1", ["account_routing_override"] = "us",
        }),
    };

    public void Dispose() { http.Close(); wall.Stop(); }
}
