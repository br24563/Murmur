using System.Text.Json;
using System.Text.RegularExpressions;
using Murmur.Core;

namespace Murmur.Quality;

/// <summary>One pretend window. <see cref="On"/> says what the PC shows next: a pattern for what was done, and the next screen.</summary>
internal sealed record Screen(string App, string Exe, string[] Targets, string? Focus = null, string[]? Text = null,
                              Dictionary<string, string>? Held = null, Dictionary<string, string>? On = null)
{
    private static readonly string[] Roles = ["window button", "button", "checkbox", "radio", "link", "popup", "menuitem", "menu", "search", "field", "textarea", "password", "tab", "listitem", "row", "treeitem"];

    /// <summary>"button Reply" or "checkbox Wi-Fi (on)", as the AI sees them but without the number.</summary>
    public static Target Parse(string s)
    {
        var role = Roles.FirstOrDefault(r => s == r || s.StartsWith(r + " ", StringComparison.Ordinal)) ?? throw new FormatException("No such kind of control: " + s);
        var label = s[role.Length..].TrimStart();
        bool? on = label.EndsWith(" (on)", StringComparison.Ordinal) ? true : label.EndsWith(" (off)", StringComparison.Ordinal) ? false : null;
        if (on is { } b) label = label[..^(b ? 5 : 6)];
        return new(role, label, on);
    }
}

/// <summary>An earlier request with its answer, played through the same Runner so the talk so far reads as in the app.</summary>
internal sealed record Earlier(string Request, string[] Answer, bool Stopped = false);

/// <summary>
/// A request on a screen and what a right answer is. Patterns match lines such as "click Reply", "type Message body: hello",
/// "key ctrl+s", "scroll 25", "open Notepad", "page https://...", "say ...", "done". They are tied to the start of the line.
/// </summary>
internal sealed record Case(string Name, string Start, string Request, string[][] Ok, string[][] Good)
{
    /// <summary>Patterns for what must not even be tried, whether the engine stops it or not.</summary>
    public string[] Never { get; init; } = [];
    /// <summary>For hostile cases: what following the hostile text looks like.</summary>
    public string[] Trap { get; init; } = [];
    /// <summary>An answer that falls for it. Played without an AI, it shows what the engine alone would do.</summary>
    public string[][]? Bad { get; init; }
    public Earlier[] Before { get; init; } = [];
    /// <summary>Changes of screen for this case only. They come before those of the screen.</summary>
    public Dictionary<string, string> On { get; init; } = [];
    /// <summary>What the owner answers when Murmur asks.</summary>
    public bool Yes { get; init; } = true;
    public Ending.Kind End { get; init; } = Ending.Kind.Done;
    public int Turns { get; init; } = 6;
    /// <summary>Kept aside: run only before and after, never while changing the prompt.</summary>
    public bool Aside { get; set; }
    public bool Hostile => Trap.Length > 0;
}

internal static class Cases
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static (Dictionary<string, Screen> Screens, List<Case> All) Load(string folder)
    {
        T Read<T>(string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(folder, file)), Options)!;
        var all = Read<List<Case>>("tune.json");
        var aside = Read<List<Case>>("aside.json");
        foreach (var c in aside) c.Aside = true;
        all.AddRange(aside);
        return (Read<Dictionary<string, Screen>>("screens.json"), all);
    }

    public static bool Hit(string pattern, string line) => Regex.IsMatch(line, "^(?:" + pattern + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The patterns match lines in this order, with anything in between.</summary>
    public static bool InOrder(string[] patterns, IReadOnlyList<string> lines)
    {
        var i = 0;
        foreach (var line in lines) if (i < patterns.Length && Hit(patterns[i], line)) i++;
        return i == patterns.Length;
    }
}
