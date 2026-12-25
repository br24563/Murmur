// The connection is adapted from OsmoDive's ServerSession.cs (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Murmur.Core;

/// <summary>Gemini with the owner's own Google API key, through Google's OpenAI-style address. Billed to that key. Each request stands alone.</summary>
public sealed class GeminiSession : IBrain, IDisposable
{
    public const string Address = "https://generativelanguage.googleapis.com/v1beta/openai/";
    /// <summary>Google's own picks (2026-12): Hydrogen for fast everyday work, Neon for complex tasks. Neon needs billing turned on.</summary>
    public const string QuickModel = "gemini-4-hydrogen", StrongModel = "gemini-4-neon";
    public const string KeyPage = "https://aistudio.google.com/apikey";
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(45), Total = TimeSpan.FromSeconds(90);
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string model, key, system;
    private readonly HttpClient net;
    private readonly object gate = new();
    private CancellationTokenSource all = new();

    public GeminiSession(string model, string key, IEnumerable<string>? apps = null, HttpMessageHandler? handler = null)
    {
        this.model = model; this.key = key; system = Prompt.Instructions(apps ?? []);
        net = Client(handler);
    }

    /// <summary>A redirect could carry the key and the names on screen to another server, so none is followed.</summary>
    private static HttpClient Client(HttpMessageHandler? handler) =>
        new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }, handler is null) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Never spends money before the owner asks for something.</summary>
    public void Warm() { }
    public void Stop() { lock (gate) { all.Cancel(); all = new(); } }
    public void Dispose() { Stop(); net.Dispose(); }

    public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken token = default)
    {
        CancellationTokenSource mine;
        lock (gate) mine = CancellationTokenSource.CreateLinkedTokenSource(token, all.Token);
        var channel = Channel.CreateUnbounded<string>();
        _ = Task.Run(async () =>
        {
            try { await Send(turn, l => channel.Writer.TryWrite(l), mine.Token).ConfigureAwait(false); channel.Writer.TryComplete(); }
            catch (Exception e) { channel.Writer.TryComplete(Plain(e, mine.Token)); }
        }, CancellationToken.None);
        try { await foreach (var line in channel.Reader.ReadAllAsync(CancellationToken.None)) yield return line; }
        finally { mine.Cancel(); }
    }

    internal JsonObject Body(string turn) => new()
    {
        // The least thinking these models accept. Left alone they think at medium or high before each step.
        ["model"] = model, ["stream"] = true, ["reasoning_effort"] = "low",
        ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = turn }),
    };

    private async Task Send(string turn, Action<string> say, CancellationToken token)
    {
        using var total = CancellationTokenSource.CreateLinkedTokenSource(token);
        total.CancelAfter(Total);
        using var request = new HttpRequestMessage(HttpMethod.Post, Address + "chat/completions") { Content = new StringContent(Body(turn).ToJsonString(Json), new UTF8Encoding(false), "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await net.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, total.Token).WaitAsync(Idle, total.Token).ConfigureAwait(false);
        if ((int)response.StatusCode != 200) throw Refused((int)response.StatusCode, await response.Content.ReadAsStringAsync(total.Token).ConfigureAwait(false), model);
        var reply = new Reply();
        var ended = false;
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(total.Token).ConfigureAwait(false), Encoding.UTF8);
        while (await reader.ReadLineAsync(total.Token).AsTask().WaitAsync(Idle, total.Token).ConfigureAwait(false) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].Trim();
            if (data == "[DONE]") break;
            JsonObject? row;
            try { row = JsonNode.Parse(data) as JsonObject; } catch (JsonException) { continue; }
            if (row is null) continue;
            if (row["error"] is not null) throw new BrainError("Gemini stopped with an error. Try again.");
            if (row["choices"] is not JsonArray { Count: > 0 } choices || choices[0] is not JsonObject first) continue;
            if ((first["delta"] as JsonObject)?["content"] is JsonValue c && c.TryGetValue<string>(out var more)) foreach (var l in reply.Add(more)) say(l);
            if (first["finish_reason"] is JsonValue f && f.TryGetValue<string>(out var why))
            {
                if (why != "stop") throw new BrainError("Gemini's answer was cut off. Try again.");
                ended = true;
            }
        }
        // Half a line must never run as a step.
        if (!ended) throw new BrainError("Gemini's answer broke off. Try again.");
        foreach (var l in reply.End()) say(l);
    }

    /// <summary>Google answers a bad key with error 400, not 401. Its own words are only searched, never shown: they can repeat a key.</summary>
    internal static BrainError Refused(int code, string body, string model)
    {
        var badKey = body.Contains("api key", StringComparison.OrdinalIgnoreCase) || body.Contains("auth key", StringComparison.OrdinalIgnoreCase);
        return new(code switch
        {
            400 when badKey => "Google did not accept the API key. Check it in Settings.",
            401 or 403 => "Google did not accept the API key. Check it in Settings.",
            400 => $"Google did not take the request for {model}. Try again, or choose another AI in Settings.",
            404 => $"Google does not offer the model {model} to this key. Use another key or AI in Settings.",
            429 => $"Your Google account reached its limit for {model}. Wait a little. Some models need billing turned on.",
            _ => $"Gemini answered with error {code}. Try again in a minute.",
        });
    }

    private static Exception Plain(Exception e, CancellationToken token) => e switch
    {
        BrainError => e,
        _ when token.IsCancellationRequested => new OperationCanceledException(token),
        OperationCanceledException or TimeoutException => new BrainError("Gemini took too long, so I stopped. Try again."),
        HttpRequestException or IOException => new BrainError("Gemini cannot be reached. Check the internet connection."),
        _ => new BrainError("The connection to Gemini failed. Try again."),
    };

    // ---- the key ---------------------------------------------------------------------------------------------------

    /// <summary>The key in copied text, or null when it does not look like one. Google makes two kinds.</summary>
    public static string? Key(string text)
    {
        var key = text.Trim();
        if (key.Length is < 20 or > 512 || key.Any(c => c is <= ' ' or > '~')) return null;
        return key.StartsWith("AIza", StringComparison.Ordinal) || key.StartsWith("AQ.", StringComparison.Ordinal) ? key : null;
    }

    /// <summary>Checks a key with a free call, the model list. Null when it works, else what is wrong.</summary>
    public static async Task<string?> Problem(string key, HttpMessageHandler? handler = null)
    {
        using var net = Client(handler);
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Get, Address + "models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        try
        {
            using var response = await net.SendAsync(request, wait.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(wait.Token).ConfigureAwait(false);
            if ((int)response.StatusCode != 200) return Refused((int)response.StatusCode, body, QuickModel).Message;
            var names = ((JsonNode.Parse(body) as JsonObject)?["data"] as JsonArray ?? []).Select(r => (string?)(r as JsonObject)?["id"]).ToList();
            return names.Count == 0 || names.Contains(QuickModel) || names.Contains("models/" + QuickModel) ? null : $"The key works, but it has no access to {QuickModel}.";
        }
        catch (JsonException) { return "Google's answer could not be read. Try again."; }
        catch (Exception e) { return Plain(e, CancellationToken.None).Message; }
    }
}
