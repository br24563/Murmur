using System.Text.RegularExpressions;

namespace Murmur.Core.Tests;

/// <summary>docs/TROUBLESHOOTING.md quotes Murmur in “curly quotes”. Whoever changes a message must change it there too.</summary>
public class TroubleshootingTests
{
    /// <summary>The project's folder, found from where the test runs: a Release build does not know where its code was.</summary>
    private static string Root()
    {
        var here = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(here.FullName, "docs", "TROUBLESHOOTING.md"))) here = here.Parent ?? throw new DirectoryNotFoundException("docs/TROUBLESHOOTING.md");
        return here.FullName;
    }

    /// <summary>Lines of the app's code, without comments and without the checks, which the owner never sees.</summary>
    private static readonly List<string> Code = new[] { "src/Murmur.App", "src/Murmur.Core" }
        .SelectMany(d => Directory.EnumerateFiles(Path.Combine(Root(), d), "*.cs"))
        .Where(f => !Path.GetFileName(f).Contains("Check")).SelectMany(File.ReadLines).Where(l => !l.TrimStart().StartsWith("//")).ToList();

    /// <summary>Three dots stand for a part that changes. All other parts are on one line of the code, in this order, inside one text.</summary>
    private static bool Says(string quote) => Code.Any(line => Regex.IsMatch(line, "\"" + @"[^""]*" + string.Join(@".+?", quote.Split("...").Select(p => Regex.Escape(p.Trim()))) + @"[^""]*" + "\""));

    [Fact]
    public void Every_message_it_quotes_is_in_the_code_word_for_word()
    {
        var quotes = Regex.Matches(File.ReadAllText(Path.Combine(Root(), "docs", "TROUBLESHOOTING.md")), "“([^”]+)”").Select(m => m.Groups[1].Value).Where(q => q != "curly quotes").ToList();
        Assert.True(quotes.Count > 20, $"only {quotes.Count} quotes found");
        Assert.Empty(quotes.Where(q => !Says(q)));
    }

    [Theory]
    [InlineData("Not enough free disk space for the speech model. It needs about ... MB on ... Make room and try again.", true)]
    [InlineData("Not enough free disk space for the model. It needs about ... MB on ... Make room and try again.", false)]
    [InlineData("Make room and try again. ... Not enough free disk space for the speech model.", false)]
    [InlineData("A click or the mouse does not stop a request", true)]
    public void It_notices_other_words(string quote, bool there) => Assert.Equal(there, Says(quote));
}
