using System.Net;

namespace Murmur.Core.Tests;

/// <summary>What a new owner reads when something is missing: what happened, what to do next, and short enough for the bar.</summary>
public class FirstUseTests
{
    /// <summary>About three lines of the bar.</summary>
    private const int Short = 190;

    [Theory]
    [InlineData("Not logged in · Please run /login", "claude auth login")]
    [InlineData("OAuth token has expired · Please run /login", "claude auth login")]
    [InlineData("Failed to authenticate. API Error: 401", "claude auth login")]
    [InlineData("error: unknown option '--no-session-persistence'", "claude update")]
    [InlineData("API Error: Unable to connect to API (ENOTFOUND)", "internet")]
    [InlineData("You've hit your limit · resets 3pm", "resets 3pm")]
    public void ClaudeSaysWhatToDo(string said, string next)
    {
        var line = ClaudeSession.Plain(said);
        Assert.Contains(next, line); Assert.DoesNotContain("/login", line); Assert.InRange(line.Length, 20, Short);
    }

    [Fact] public void AClaudeThatEndsAtTheStartSaysWhy()
    {
        var tail = new Tail(); Assert.Contains("claude auth login", tail.Format(1));
        tail.Add("error: unknown option '--x'"); Assert.Contains("claude update", tail.Format(1));
        var other = new Tail(); other.Add("Something broke"); Assert.Contains("Something broke", other.Format(3)); Assert.Contains("ry again", other.Format(3));
    }

    [Fact] public void TheNpmOnlyInstallSaysWhereToLook()
    {
        Assert.InRange(ClaudeSession.ShimOnlyText.Length, 20, Short); Assert.Contains("Settings", ClaudeSession.ShimOnlyText);
        Assert.Contains("install.ps1", Choice.Claude.Help(Setup.Missing));
    }

    [Fact] public void EveryGeminiFailureSaysWhatToDoNext()
    {
        foreach (var code in new[] { 400, 401, 403, 404, 429, 500, 503 })
        {
            var line = GeminiSession.Refused(code, "", GeminiSession.QuickModel).Message;
            Assert.Matches("Settings|Wait|Try again", line); Assert.InRange(line.Length, 20, Short);
        }
    }

    private static async Task<string> Download(HttpResponseMessage answer)
    {
        var folder = Directory.CreateTempSubdirectory("murmur-first").FullName;
        try
        {
            var i = new SpeechInstall(SpeechModels.Parakeet, folder, new HttpClient(new Fixed(answer)), s => s, () => null, _ => { });
            return SpeechInstall.Why(await Assert.ThrowsAnyAsync<Exception>(() => i.Run(default)));
        }
        finally { Directory.Delete(folder, true); }
    }
    private sealed class Fixed(HttpResponseMessage answer) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t) => Task.FromResult(answer); }

    [Fact] public async Task AServerErrorIsNotCalledAMissingConnection()
    {
        var line = await Download(new(HttpStatusCode.ServiceUnavailable));
        Assert.DoesNotContain("internet", line); Assert.Contains("503", line); Assert.Contains("later", line);
    }

    [Fact] public async Task AWifiSignInPageSaysSo()
    {
        var line = await Download(new(HttpStatusCode.OK) { Content = new StringContent("<html>", null, "text/html") });
        Assert.Contains("internet", line); Assert.Contains("sign", line);
    }

    [Fact] public async Task TooLittleRoomSaysWhatToDo()
    {
        var folder = Directory.CreateTempSubdirectory("murmur-first").FullName;
        try
        {
            var i = new SpeechInstall(SpeechModels.Parakeet, folder, new HttpClient(), s => s, () => 1000, _ => { });
            Assert.Contains("ry again", SpeechInstall.Why(await Assert.ThrowsAnyAsync<Exception>(() => i.Run(default))));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory, InlineData(4, 2, 2), InlineData(8, 4, 4), InlineData(4, 4, 3), InlineData(24, 16, 8), InlineData(2, 1, 2), InlineData(8, null, 7)]
    public void SpeechNeverUsesMoreThreadsThanCores(int processors, int? cores, int threads) => Assert.Equal(threads, Desktop.SpeechThreads(processors, cores));
}
