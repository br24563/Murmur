using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Murmur.Core.Tests;

public class GeminiTests
{
    /// <summary>Answers inside the test. Nothing goes to the network.</summary>
    private sealed class FakeGoogle(int code, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Seen; public string Sent = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t)
        {
            Seen = r; if (r.Content is not null) Sent = await r.Content.ReadAsStringAsync(t);
            return new((HttpStatusCode)code) { Content = new StringContent(body) };
        }
    }

    private static string Chunk(string text, string? end = null) =>
        "data: " + new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = text }, ["finish_reason"] = end }) }.ToJsonString() + "\n\n";

    /// <summary>What Google really sent for made-up keys of each kind on 2026-12-24.</summary>
    public static readonly TheoryData<string> BadKeys = new("[{\"error\":{\"code\":400,\"message\":\"Please pass a valid API key\",\"status\":\"INVALID_ARGUMENT\"}}]", "[{\"error\":{\"code\":400,\"message\":\"Invalid Auth key.\",\"status\":\"INVALID_ARGUMENT\"}}]");

    private static async Task<(List<string> Lines, string? Error, FakeGoogle Google)> Ask(int code, string body, string key = "k", string model = GeminiSession.QuickModel)
    {
        var google = new FakeGoogle(code, body); using var s = new GeminiSession(model, key, handler: google); var lines = new List<string>();
        try { await foreach (var l in s.Lines("hi")) lines.Add(l); return (lines, null, google); } catch (BrainError e) { return (lines, e.Message, google); }
    }

    [Fact] public async Task AnswersBecomeSteps()
    {
        var r = await Ask(200, Chunk("cli") + Chunk("ck 8\nlo") + Chunk("ok", "stop") + "data: [DONE]\n\n");
        Assert.Equal(["click 8", "look"], r.Lines); Assert.Null(r.Error);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", r.Google.Seen!.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer k", r.Google.Seen.Headers.Authorization!.ToString());
        Assert.Equal("low", (string?)JsonNode.Parse(r.Google.Sent)!["reasoning_effort"]);
    }

    [Theory, InlineData(null), InlineData("length")] public async Task HalfAnAnswerNeverRuns(string? end)
    {
        var r = await Ask(200, Chunk("click 8\nclick 1", end)); Assert.Equal(["click 8"], r.Lines); Assert.NotNull(r.Error);
    }

    [Theory, MemberData(nameof(BadKeys))] public async Task ABadKeySaysSo(string body)
    {
        Assert.Equal("Google did not accept the API key. Check it in Settings.", (await Ask(400, body)).Error);
        Assert.Equal("Google did not accept the API key. Check it in Settings.", await GeminiSession.Problem("k", new FakeGoogle(400, body)));
    }

    [Fact] public async Task ProblemsArePlainAndNeverShowTheKey()
    {
        Assert.DoesNotContain("SECRET", (await Ask(400, "odd SECRET", "SECRET")).Error);
        Assert.Contains("billing", (await Ask(429, "", model: GeminiSession.StrongModel)).Error);
        Assert.Null(await GeminiSession.Problem("k", new FakeGoogle(200, "{\"data\":[{\"id\":\"models/gemini-4-hydrogen\"}]}")));
    }

    [Fact] public void BothKindsOfGoogleKeyAreTaken()
    {
        Assert.Equal("AQ.Ab8RN6abcdefghijklmnopqrstuvwxyz", GeminiSession.Key(" AQ.Ab8RN6abcdefghijklmnopqrstuvwxyz\n"));
        Assert.NotNull(GeminiSession.Key("AIzaSyAbcdefghijklmnopqrstuvwxyz012345")); Assert.Null(GeminiSession.Key("sk-proj-abcdefghijklmnopqrstuvwxyz")); Assert.Null(GeminiSession.Key("two words that are long enough"));
    }
}
