// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Murmur.Core;

/// <summary>Which operating system the model is told it controls. Only Windows is implemented here.</summary>

/// <summary>A control on screen that a step can act on.</summary>
public sealed record Target(string Role, string Label, bool? Checked = null, RectD Rect = default)
{
    public bool IsField => Role is "field" or "textarea" or "search";
}

/// <summary>One line of model output, parsed. Anything unrecognised never runs.</summary>
public abstract record Step
{
    public sealed record Click(int N) : Step;
    public sealed record Type(int? N, string Text) : Step;
    public sealed record Key(IReadOnlyList<string> Keys) : Step
    {
        public bool Equals(Key? other) => other is not null && Text.SeqEq(Keys, other.Keys);
        public override int GetHashCode() => Text.SeqHash(Keys);
    }
    /// <summary>Lines, positive is down.</summary>
    public sealed record Scroll(int Lines) : Step;
    public sealed record Open(string Name) : Step;
    /// <summary>Site and search words (may be empty).</summary>
    public sealed record Web(string Site, string Query) : Step;
    /// <summary>The screen changed, plan again.</summary>
    public sealed record Look : Step;
    /// <summary>Plan again with the text on screen.</summary>
    public sealed record Read : Step;
    /// <summary>A fact or plan to keep for the rest of the request.</summary>
    public sealed record Note(string Text) : Step;
    /// <summary>Hand over to the stronger model.</summary>
    public sealed record Hard : Step;
    public sealed record Say(string Text) : Step;
    public sealed record Done : Step;

    /// <summary>A model sometimes writes the whole plan on one line, as in the step list of the prompt: click 11 "All Clear" | click 22 "1" | done.
    /// That line becomes its steps, but only when every piece is a step. Any other line stays as it is.</summary>
    public static IReadOnlyList<string> Pieces(string raw)
    {
        if (Parse(raw) is not null || !raw.Contains(" | ", StringComparison.Ordinal)) return [raw];
        var bits = raw.Split(" | ").Select(b => b.Trim()).ToArray();
        return bits.Length > 1 && bits.All(b => Parse(b) is not null) ? bits : [raw];
    }

    /// <summary>The same stream with one-line plans split into their steps.</summary>
    public static async IAsyncEnumerable<string> Pieces(IAsyncEnumerable<string> lines)
    {
        await foreach (var line in lines)
            foreach (var piece in Pieces(line)) yield return piece;
    }

    /// <summary>One line of model output. Anything unrecognised is null and never runs.</summary>
    public static Step? Parse(string raw)
    {
        var line = Core.Text.TrimSpaces(raw);
        var parts = Core.Text.Split(line, ' ', 1);
        if (parts.Count == 0) return null;
        var verb = parts[0].ToLowerInvariant();
        var rest = parts.Count > 1 ? Core.Text.TrimSpaces(parts[1]) : "";
        switch (verb)
        {
            case "click":
            {
                var bits = Core.Text.Split(rest, ' ', 1);
                var n = bits.Count > 0 ? Core.Text.Int(bits[0]) : null;
                if (n is null || !(bits.Count == 1 || Unquote(bits[1]) is not null)) return null;
                // 0 is a control the next screen will show. It needs a name to be found by.
                return n == 0 && bits.Count == 1 ? null : new Click(n.Value);
            }
            case "type":
            {
                if (rest.StartsWith('"') && Unquote(rest) is { } text) return new Type(null, text);
                var bits = Core.Text.Split(rest, ' ', 1);
                if (bits.Count != 2) return null;
                var n = Core.Text.Int(bits[0]);
                // type N "field name" "text": the name form also comes with a number from the list.
                if (n is not null && Pair(bits[1]) is { } both) return new Type(n, both.Text);
                if (n == 0) return null;
                var t = Unquote(bits[1]);
                return n is null || t is null ? null : new Type(n, t);
            }
            case "key": return Keys.Parse(rest) is { } k ? new Key(k) : null;
            case "scroll":
            {
                var bits = Core.Text.Split(rest.ToLowerInvariant(), ' ');
                if (bits.Count == 0 || (bits[0] != "up" && bits[0] != "down")) return null;
                var way = bits[0];
                var n = Math.Min(60, Math.Max(1, bits.Count > 1 ? Core.Text.Int(bits[1]) ?? 9 : 9));
                return new Scroll(way == "down" ? n : -n);
            }
            case "open": return UnquoteLoose(rest) is { } o ? new Open(o) : null;
            case "web":
            {
                var bits = Core.Text.Split(rest, ' ', 1);
                var site = bits.Count > 0 ? Sites.Name(bits[0]) : null;
                if (site is null) return null;
                if (bits.Count == 1) return new Web(site, "");
                var words = bits[1] == "\"\"" ? "" : Unquote(bits[1]);
                if (words is null || Sites.Url(site, words) is null) return null;
                return new Web(site, words);
            }
            case "say": return UnquoteLoose(rest) is { } s ? new Say(s) : null;
            case "note": return UnquoteLoose(rest) is { } nt ? new Note(nt) : null;
            case "look" when rest.Length == 0: return new Look();
            case "read" when rest.Length == 0: return new Read();
            case "hard" when rest.Length == 0: return new Hard();
            case "done" when rest.Length == 0: return new Done();
            default: return null;
        }
    }

    /// <summary>
    /// The model names each control it clicks. A wrong number then shows up as a wrong name.
    /// <paramref name="among"/> is the whole list: a name that is exactly another control's name means that control.
    /// </summary>
    public static bool Names(string raw, Target target, IReadOnlyList<Target>? among = null)
    {
        if (target.Label.Length == 0) return true;
        var bits = Core.Text.Split(Core.Text.TrimSpaces(raw), ' ', 2);
        if (bits.Count != 3) return false;
        var said = Unquote(bits[2]) is { } q ? Core.Text.TrimSpaces(q) : null;
        return !string.IsNullOrEmpty(said) && Fits(said, target, among);
    }

    /// <summary>A said name fits a control when it is the start of its label. The list shows the role first, so "row Anna Lee" fits too.</summary>
    internal static bool Fits(string said, Target target, IReadOnlyList<Target>? among = null)
    {
        // The list shows a mark after the name, as in "Night light (off)". Exactly that mark may come with it.
        if (target.Checked is { } on && said.EndsWith(on ? " (on)" : " (off)", StringComparison.Ordinal) && Fits(said[..said.LastIndexOf(" (", StringComparison.Ordinal)], target, among)) return true;
        var a = Router.Key(said); var b = Router.Key(target.Label);
        if (a.Length == 0 || b.Length == 0) return said == target.Label;
        bool Starts(string x) => x == b || b.StartsWith(x + " ", StringComparison.Ordinal) || (Core.Text.Count(x) >= 12 && b.StartsWith(x, StringComparison.Ordinal));
        if (Starts(a)) return true;
        if (among is not null && among.Any(t => t != target && Router.Key(t.Label) == a)) return false;
        var role = Router.Key(target.Role) + " ";
        return role.Length > 1 && a.StartsWith(role, StringComparison.Ordinal) && Starts(a[role.Length..]);
    }

    /// <summary>The name in click 0 "Send" or type 0 "To" "text": a control the plan expects on the next screen.</summary>
    public static string? Later(string raw)
    {
        var bits = Core.Text.Split(Core.Text.TrimSpaces(raw), ' ', 2);
        if (bits.Count != 3 || bits[1] != "0") return null;
        var name = bits[0].ToLowerInvariant() switch { "click" => Unquote(bits[2]), "type" => Pair(bits[2])?.Name, _ => null };
        return name?.Trim() is { Length: > 0 } n ? n : null;
    }

    /// <summary>Every control a name can mean. An exact name comes first, then the start of a label. Text goes only into fields.</summary>
    public static List<int> Matches(string name, IReadOnlyList<Target> targets, bool typing)
    {
        var wanted = Router.Key(name);
        if (wanted.Length == 0) return new();
        var pool = Enumerable.Range(0, targets.Count).Where(i => targets[i].Label.Length > 0 && (typing ? targets[i].IsField : targets[i].Role != "window button")).ToList();
        var exact = pool.Where(i => Router.Key(targets[i].Label) is var l && (l == wanted || Router.Key(targets[i].Role) + " " + l == wanted)).ToList();
        return exact.Count > 0 ? exact : pool.Where(i => Fits(name, targets[i])).ToList();
    }

    /// <summary>
    /// Whether a name match is the new control, not one the old screen had. <paramref name="old"/>: the screen before the step had one of that name.
    /// A screen that never changes, such as a keypad, counts after a moment, but only for a harmless click: never typing, sending, paying or deleting.
    /// </summary>
    public static bool Fresh(bool old, bool changed, bool typing, bool waited, bool harmless) => !old || changed || (!typing && waited && harmless);

    private static readonly System.Text.RegularExpressions.Regex OpenWords = Core.Text.Rx(@"(?i)\b(open|show|go to|go back to|take me|bring up|pull up|switch to|play|start|launch|view)\b");
    /// <summary>The owner wants something to open, so a last click that changed nothing has not done the job.</summary>
    public static bool Opens(string request) => OpenWords.IsMatch(request);

    /// <summary>Whether the screen answered a click on a row. A row that only became selected leaves the list as it was, apart from a button or two.</summary>
    public static bool Reacted(Target row, IReadOnlyList<Target> before, IReadOnlyList<Target> now)
    {
        static HashSet<string> Names(IReadOnlyList<Target> all) => all.Select(t => $"{t.Role} {t.Label} {t.Checked}").ToHashSet();
        var changed = Names(before); changed.SymmetricExceptWith(Names(now));
        return !now.Any(t => t.Role == row.Role && t.Label == row.Label) || changed.Count > 2;
    }

    /// <summary>A web step already put these words in the search field. Typing them again adds them to it.</summary>
    public static bool Retypes(string text, Target field, IEnumerable<string> searched)
    {
        var words = Router.Key(text);
        return field.Role is "field" or "search" && words.Length > 0 && searched.Any(s => Router.Key(s) == words);
    }

    /// <summary>Two quoted strings, such as "To" "anna@example.com".</summary>
    internal static (string Name, string Text)? Pair(string s)
    {
        var quoted = new List<string>(); var part = new StringBuilder(); bool inside = false, escaped = false;
        foreach (var c in s)
        {
            if (inside)
            {
                part.Append(c);
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') { inside = false; quoted.Add(part.ToString()); part.Clear(); }
            }
            else if (c == '"') { inside = true; part.Append(c); }
            else if (c != ' ') return null;
        }
        return !inside && quoted.Count == 2 && Unquote(quoted[0]) is { } a && Unquote(quoted[1]) is { } b ? (a, b) : null;
    }

    internal static string? Unquote(string s)
    {
        if (s.Length < 2 || !s.StartsWith('"') || !s.EndsWith('"')) return null;
        try { return JsonSerializer.Deserialize<string>(s) ?? s[1..^1]; }
        catch (JsonException) { return s[1..^1]; }
    }

    internal static string? UnquoteLoose(string s)
    {
        var v = Unquote(s) ?? s;
        return v.Length == 0 ? null : v;
    }
}

/// <summary>Key names and modifiers for the key step. The app layer maps them to Windows virtual keys.</summary>
public static class Keys
{
    private static readonly HashSet<string> Named = BuildNames();
    public static IReadOnlySet<string> Names => Named;
    public static readonly IReadOnlyList<string> Modifiers = new[] { "ctrl", "alt", "shift", "win" };
    private static readonly Dictionary<string, string> Alias = new()
    {
        // Mac habits map to their Windows twin, so a model that writes cmd+s still works.
        ["cmd"] = "ctrl", ["command"] = "ctrl", ["control"] = "ctrl", ["option"] = "alt", ["opt"] = "alt",
        ["windows"] = "win", ["super"] = "win", ["meta"] = "win",
        ["enter"] = "return", ["esc"] = "escape", ["backspace"] = "delete", ["spacebar"] = "space", ["plus"] = "=", ["minus"] = "-", ["equal"] = "=", ["equals"] = "=",
        ["del"] = "forwarddelete", ["pgup"] = "pageup", ["pgdn"] = "pagedown",
    };

    private static HashSet<string> BuildNames()
    {
        var set = new HashSet<string>();
        foreach (var c in "abcdefghijklmnopqrstuvwxyz0123456789") set.Add(c.ToString());
        foreach (var c in new[] { "=", "-", "]", "[", "'", ";", ",", "/", ".", "\\", "`" }) set.Add(c);
        foreach (var n in new[] { "return", "tab", "space", "delete", "escape", "forwarddelete", "home", "end", "pageup", "pagedown", "left", "right", "down", "up" }) set.Add(n);
        for (int i = 1; i <= 12; i++) set.Add("f" + i);
        return set;
    }

    /// <summary>A sign on its own means the sign, as on a calculator: "key +" is shift and =, never the = key.</summary>
    private static readonly Dictionary<string, string[]> Signs = new()
    {
        ["+"] = new[] { "shift", "=" }, ["plus"] = new[] { "shift", "=" }, ["*"] = new[] { "shift", "8" }, ["asterisk"] = new[] { "shift", "8" },
    };

    public static List<string>? Parse(string raw)
    {
        if (Signs.TryGetValue(raw.Trim().ToLowerInvariant(), out var sign)) return sign.ToList();
        var text = raw.ToLowerInvariant();
        foreach (var (a, b) in new[] { ("page up", "pageup"), ("page down", "pagedown"), ("+", " ") }) text = text.Replace(a, b);
        var keys = Text.Split(text, ' ').Select(k => Alias.TryGetValue(k, out var v) ? v : k).ToList();
        // The Windows key alone opens Start, where typing searches. Win+S is the same search without a key-up trick.
        // It is not a safe combo: Safety asks first, as for any search box that can start programs.
        if (keys is ["win"]) return new List<string> { "win", "s" };
        if (keys.Count is < 1 or > 5) return null;
        if (!Named.Contains(keys[^1])) return null;
        if (!keys.Take(keys.Count - 1).All(Modifiers.Contains)) return null;
        if (new HashSet<string>(keys).Count != keys.Count) return null;
        return keys;
    }
}
