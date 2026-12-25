using System.ComponentModel;
using System.Diagnostics;

namespace Murmur.Core.Tests;

public class LogTextTests
{
    /// <summary>A search opens a web address that holds the owner's words, and .NET puts what it could not open into the error.</summary>
    [Fact]
    public void A_failed_start_does_not_put_the_owners_words_in_the_log()
    {
        var address = Path.Combine(Path.GetTempPath(), "no such place", "search?q=divorce%20lawyer");
        var e = Assert.ThrowsAny<Win32Exception>(() => Process.Start(new ProcessStartInfo(address) { UseShellExecute = false }));
        Assert.Contains("divorce", e.Message);
        foreach (var line in new[] { LogText.Of("shell", e), LogText.Of("request", new InvalidOperationException("outside", e)) })
        {
            Assert.DoesNotContain("divorce", line);
            Assert.Contains("Win32Exception", line);
            Assert.Contains(e.NativeErrorCode.ToString(), line);
        }
    }

    [Fact]
    public void Other_failures_keep_their_message() => Assert.StartsWith("mic: System.IO.IOException: The disk is full", LogText.Of("mic", new IOException("The disk is full")));
}
