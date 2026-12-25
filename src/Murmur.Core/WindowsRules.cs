// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Murmur.Core;

/// <summary>
/// Small Windows rules with no Windows calls in them, so the tests can check them on any machine.
/// The app layer (Engine, Apps) calls these.
/// </summary>
public static class Settling
{
    /// <summary>How many controls from the top must agree when a read ran out of time.</summary>
    public const int Head = 60;

    /// <summary>
    /// Two reads after an action agree. Positions are ignored: a page that is still easing into place is settled for the AI.
    /// Complete reads must match in full. If either read stopped early (time or size), the first 60 controls must match.
    /// </summary>
    public static bool Same(bool samePlace, IReadOnlyList<Target> a, bool aComplete, IReadOnlyList<Target> b, bool bComplete)
    {
        if (!samePlace || a.Count == 0 || b.Count == 0) return false;
        if (aComplete && bComplete) return a.Count == b.Count && Match(a, b, a.Count);
        var n = Math.Min(Head, Math.Min(a.Count, b.Count));
        // A short read against a long one is not the same screen.
        if (n < Math.Min(Head, Math.Max(a.Count, b.Count))) return false;
        return Match(a, b, n);
    }

    /// <summary>Longest wait for the screen to settle after an action, in milliseconds.</summary>
    public const int Most = 1200;
    /// <summary>The first look after an action waits this long, and each quick check after it this long again.</summary>
    public const int FirstMs = 100, EveryMs = 50;

    /// <summary>How many agreeing pairs in a row mean settled: one for whole checks, two (three checks) when either hashed only a prefix.</summary>
    public static int Needed(Glance a, Glance b) => a.Whole && b.Whole ? 1 : 2;

    /// <summary>
    /// The quick checks between actions (<see cref="Glance"/>). Checks in a row that agree (<see cref="Needed"/>) mean the screen settled,
    /// and only then the full, slower read runs. Whole checks must match in full. A check that ran out of time is a
    /// prefix of the same breadth-first order, so the shorter one is compared against the start of the other, and it
    /// must hold at least 60 controls (or all of the longer one). Null means the check could not read the window.
    /// </summary>
    public static bool Steady(Glance? a, Glance? b)
    {
        if (a is null || b is null || a.Nodes.Count == 0 || b.Nodes.Count == 0) return false;
        if (a.Whole && b.Whole) return a.Nodes.SequenceEqual(b.Nodes);
        var n = Math.Min(a.Nodes.Count, b.Nodes.Count);
        if (n < Math.Min(Head, Math.Max(a.Nodes.Count, b.Nodes.Count))) return false;
        for (int i = 0; i < n; i++) if (a.Nodes[i] != b.Nodes[i]) return false;
        return true;
    }

    private static bool Match(IReadOnlyList<Target> a, IReadOnlyList<Target> b, int n)
    {
        for (int i = 0; i < n; i++)
            if (a[i].Role != b[i].Role || a[i].Label != b[i].Label) return false;
        return true;
    }
}

/// <summary>
/// One quick check of a window: a hash per control (type, name, visibility, field value, check mark) in breadth-first
/// order. Memory only, never stored or sent. <paramref name="Whole"/> is false when the time or the node limit cut the walk.
/// </summary>
public sealed record Glance(IReadOnlyList<int> Nodes, bool Whole);

/// <summary>
/// Keeps typing from running ahead of a slow app. Windows takes letters at any speed and hands them over when the app gets to them,
/// so what an app has not shown yet still arrives after Stop. Typing compares its own count with the length of the field.
/// </summary>
public sealed class TypingLead
{
    /// <summary>Letters between two checks, and how many may still be on their way when typing goes on. Together with one batch they stay under 60.</summary>
    public const int Every = 32, Most = 16;
    /// <summary>A field that takes nothing for this long is full or changes the text. Then its length says nothing and typing goes on without it.</summary>
    public const int StuckMs = 2000;

    private int from;
    private int? start, last;
    private long since;

    /// <summary>For a window with a password field: every group must have arrived before the next one goes out, and a field that takes nothing ends the typing.</summary>
    public bool Strict { get; init; }
    /// <summary>Set once a <see cref="Strict"/> field did not take the text, or does not tell what it holds.</summary>
    public bool Lost { get; private set; }

    /// <summary>The cursor is in a field of this length. Null when the app does not tell, then typing is never held back.</summary>
    public void Restart(int sent, int? length, long nowMs) { from = sent; start = last = length; since = nowMs; Lost = Strict && length is null; }

    /// <summary>True while the app has more than <see cref="Most"/> letters left to take. A field that cannot be read just now counts as no progress.</summary>
    public bool Behind(int sent, int? length, long nowMs)
    {
        if (start is not { } was) return false;
        // Shorter than before: a selection was replaced that the app had not told yet. Once the length holds still, it is the new start.
        if (length < was)
        {
            if (length != last) { last = length; since = nowMs; return true; }
            if (nowMs - since < 100) return true;
            start = was = length.Value - (sent - from);
        }
        if (length is { } l && sent - from - (l - was) <= (Strict ? 0 : Most)) { last = l; since = nowMs; return false; }
        if (length is not null && length != last) { last = length; since = nowMs; }
        else if (nowMs - since > StuckMs) { start = null; Lost = Strict; return false; }
        return true;
    }
}

/// <summary>When a window that has just opened shows what it is about.</summary>
public static class Loading
{
    /// <summary>A folder in File Explorer. Its dialogs and the desktop are not.</summary>
    public static bool IsFolder(string exe, string className) => className == "CabinetWClass" && exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>More than the title bar answered. File Explorer shows its bars before its files, so a folder needs a file, or the words that it is empty.</summary>
    public static bool Shown(bool folder, IReadOnlyList<Target> targets, bool saysEmpty) =>
        folder ? saysEmpty || targets.Any(t => t.Role is "listitem" or "row") : targets.Any(t => t.Role is not ("menu" or "window button"));

    /// <summary>A folder with its address bar but no files. It is given <see cref="FilesMs"/> more: some places in File Explorer have none and do not say so.</summary>
    public static bool BarsOnly(bool folder, IReadOnlyList<Target> targets) => folder && targets.Any(t => t.Role == "field") && !Shown(folder, targets, false);
    public const int FilesMs = 1500;
}

/// <summary>Which keys can put the cursor somewhere else. Everything counts that is not known to stay in the field.</summary>
public static class Cursor
{
    private static readonly HashSet<string> Stays = new() { "up", "down", "left", "right", "home", "end", "pageup", "pagedown", "delete", "forwarddelete" };
    private static readonly HashSet<string> Edits = new() { "ctrl+a", "ctrl+c", "ctrl+v", "ctrl+x", "ctrl+z", "ctrl+y", "ctrl+shift+z", "ctrl+s" };

    public static bool Moves(IReadOnlyList<string> keys)
    {
        if (Edits.Contains(string.Join("+", keys))) return false;
        // With Shift or Ctrl these select or jump, but only inside the field.
        return !(keys.Count > 0 && (Stays.Contains(keys[^1]) || (keys[^1].Length == 1 && keys.Count == 1)) && keys.Take(keys.Count - 1).All(k => k is "shift" or "ctrl"));
    }
}

/// <summary>When an app that open started counts as being in front.</summary>
public static class Launch
{
    /// <summary>
    /// Programs that only start the real app and then leave: Squirrel's Update.exe (Discord, Slack, Teams classic),
    /// and the Chrome and Edge helpers that start installed web apps. Their window never carries their name.
    /// </summary>
    private static readonly HashSet<string> Stubs = new(StringComparer.OrdinalIgnoreCase)
    {
        "update.exe", "chrome_proxy.exe", "msedge_proxy.exe",
    };

    public static bool IsStub(string? exe) => exe is not null && Stubs.Contains(FileName(exe));

    /// <summary>The last part of a Windows or URL path. Path.GetFileName does not split on backslashes off Windows, where the tests run.</summary>
    public static string FileName(string path) => path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];

    /// <summary>The app is already the front app, so open has nothing to do.</summary>
    public static bool AlreadyFront(string kind, string? exe, string frontExe) =>
        kind is not ("folder" or "store" or "url") && exe is not null && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && !IsStub(exe) && !exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
        && frontExe.Equals(exe, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A new front window appeared after open. It is the app when:
    /// it belongs to the process open started or one of that process's children (the process tree);
    /// or its program has the expected name; or open could not know the program (stubs, Store and apps-folder ids, .url links).
    /// Folders have a rule of their own: <see cref="FolderArrived"/>.
    /// </summary>
    /// <param name="frontPids">The front window's process and app process, then their parents, nearest first.</param>
    public static bool Arrived(string kind, string? exe, int? startedPid, string frontExe, IReadOnlyCollection<int> frontPids)
    {
        if (startedPid is { } p && p > 0 && frontPids.Contains(p)) return true;
        if (exe is null || IsStub(exe) || (kind is "store" or "url" or "apps" && !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) return true;
        if (exe.Contains('!') || exe.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return true;
        return frontExe.Equals(FileName(exe), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The folder that open asked for is in front. Any other File Explorer window can come forward meanwhile, such as an old one under a window that just closed,
    /// so the window must show the folder. Only a new window that never says what it shows counts without that, after <see cref="FolderMs"/>.
    /// </summary>
    /// <param name="shows">Whether the front window shows the folder. Null when File Explorer cannot be asked.</param>
    /// <param name="wasThere">The window was open before.</param>
    /// <param name="ms">How long it has been in front.</param>
    public static bool FolderArrived(bool isFolder, bool? shows, bool wasThere, long ms) => isFolder && (shows == true || (!wasThere && (shows is null || ms >= FolderMs)));
    public const int FolderMs = 1000;
}

/// <summary>Internet shortcut files (.url), as Steam, Epic and some installers put in the Start menu.</summary>
public static class UrlShortcut
{
    /// <summary>The URL= line of the [InternetShortcut] section, or null when there is none or it is not an absolute address.</summary>
    public static Uri? Parse(string text)
    {
        var inSection = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.StartsWith('[') && line.EndsWith(']')) { inSection = line.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inSection) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0 || !line[..eq].Trim().Equals("URL", StringComparison.OrdinalIgnoreCase)) continue;
            var value = line[(eq + 1)..].Trim();
            return Uri.TryCreate(value, UriKind.Absolute, out var u) ? u : null;
        }
        return null;
    }

    /// <summary>
    /// The program name Safety sees for a link. A file: link names its file (so scripts still ask first). A web or
    /// app scheme (steam:, https:) has no program of its own here.
    /// </summary>
    public static string? Program(Uri url) => url.IsFile ? Launch.FileName(Uri.UnescapeDataString(url.AbsolutePath)) : null;
}
