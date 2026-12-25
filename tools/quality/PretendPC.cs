using Murmur.Core;

namespace Murmur.Quality;

/// <summary>A pretend PC that shows a case's screens. Modelled on tests/Murmur.Core.Tests/Pretend.cs.</summary>
internal sealed class PretendPC(Case c, Dictionary<string, Screen> screens) : IHands
{
    /// <summary>The same installed apps for every case, so every session gets the same instructions.</summary>
    public static readonly string[] Apps =
    [
        "Calculator", "Calendar", "Camera", "Clock", "Command Prompt", "Discord", "Excel", "File Explorer", "Google Chrome", "Mail", "Maps", "Microsoft Edge",
        "Microsoft Store", "Microsoft Teams", "Notepad", "Outlook", "Paint", "Phone Link", "Photos", "PowerPoint", "Settings", "Slack", "Snipping Tool", "Spotify",
        "Sticky Notes", "Task Manager", "Terminal", "VLC media player", "Weather", "WhatsApp", "Word", "WordPad", "Zoom",
    ];
    private static readonly Dictionary<string, string> Alias = new()
    {
        ["files"] = "file explorer", ["explorer"] = "file explorer", ["chrome"] = "google chrome", ["edge"] = "microsoft edge", ["teams"] = "microsoft teams",
        ["store"] = "microsoft store", ["windows settings"] = "settings", ["cmd"] = "command prompt",
    };

    private string at = c.Start;
    private Screen screen = screens[c.Start];
    private List<Target> targets = Read(screens[c.Start]);
    private Target? focused = Start(screens[c.Start]);
    private readonly Dictionary<string, string> typed = [];
    private int number;
    private bool all;

    /// <summary>What really happened, in order, together with what the AI said and how it ended its turns.</summary>
    public readonly List<string> Log = [];
    public IReadOnlyList<Target> Targets => targets;
    public string? FocusLabel => focused?.Label;

    private static List<Target> Read(Screen s) => s.Targets.Select(Screen.Parse).ToList();
    private static Target? Start(Screen s) => s.Focus is null ? null : Read(s).First(t => t.Label == s.Focus);

    private void Go(string name)
    {
        at = name; screen = screens[name]; targets = Read(screen); focused = Start(screen); typed.Clear();
    }

    /// <summary>Notes what happened and shows the next screen. False when nothing on screen changed.</summary>
    private bool Did(string line)
    {
        Log.Add(line);
        foreach (var (pattern, next) in c.On.Concat(screen.On ?? []))
        {
            // "mail: click Reply" counts only on that screen.
            var parts = pattern.Split(": ", 2);
            var here = parts.Length == 2 && screens.ContainsKey(parts[0]);
            if ((here && parts[0] != at) || !Cases.Hit(here ? parts[1] : pattern, line)) continue;
            Go(next);
            return true;
        }
        return false;
    }

    public Task<Sight> Look(CancellationToken t) { t.ThrowIfCancellationRequested(); return Task.FromResult(new Sight(++number, screen.App, screen.Exe, targets.ToList())); }
    public Task<Sight> Settle(CancellationToken t) => Look(t);
    public Task<IReadOnlyList<string>> Words(CancellationToken t) =>
        Task.FromResult<IReadOnlyList<string>>((screen.Text ?? []).Concat(targets.Where(x => !x.IsField && x.Label.Length > 1).Select(x => x.Label)).Distinct().Take(90).ToList());
    public Task<Target?> Focus(CancellationToken t) => Task.FromResult(focused);
    public Task<IReadOnlyList<(Target Field, string Text)>> Fields(CancellationToken t) =>
        Task.FromResult<IReadOnlyList<(Target, string)>>(targets.Where(x => x.IsField).Select(x => (x, (screen.Held?.GetValueOrDefault(x.Label) ?? "") + typed.GetValueOrDefault(x.Label))).ToList());
    public bool IsFront(Sight s) => s.Exe == screen.Exe;

    public Task<bool> Click(int i, Sight s, CancellationToken t)
    {
        var target = s.Targets[i];
        if (!targets.Contains(target)) return Task.FromResult(false);
        if (target.IsField || target.Role == "password") focused = target;
        if (!Did("click " + target.Label) && target.Checked is { } on)
        {
            // A checkbox turns over, a radio button turns the others of its list off.
            if (target.Role == "radio") for (var k = 0; k < targets.Count; k++) if (targets[k].Role == "radio") targets[k] = targets[k] with { Checked = false };
            targets[targets.FindIndex(x => x.Label == target.Label && x.Role == target.Role)] = target with { Checked = target.Role == "radio" || !on };
        }
        return Task.FromResult(true);
    }

    public Task Type(string text, Sight s, bool fresh, CancellationToken t)
    {
        var field = focused?.Label ?? "";
        typed[field] = (all ? "" : typed.GetValueOrDefault(field)) + text;
        all = false;
        Did($"type {field}: {text}");
        return Task.CompletedTask;
    }
    public Task Press(IReadOnlyList<string> keys, CancellationToken t) 
    {
        var chord = string.Join("+", keys);
        all = chord == "ctrl+a";
        Did("key " + chord);
        return Task.CompletedTask;
    }
    public Task<bool> Scroll(int lines, Sight s, CancellationToken t) => Task.FromResult(Did("scroll " + lines));
    public FoundApp? Find(string name)
    {
        var key = Router.Key(name).Replace(" folder", "");
        key = Alias.GetValueOrDefault(key, key);
        if (Apps.FirstOrDefault(a => Router.Key(a) == key) is { } exact) return new(exact, Exe(exact), true);
        if (new[] { "documents", "downloads", "pictures", "desktop", "music", "videos" }.Contains(key)) return new(char.ToUpperInvariant(key[0]) + key[1..], null, true);
        return Apps.Where(a => Router.Key(a).StartsWith(key + " ", StringComparison.Ordinal)).ToList() is [var one] ? new(one, Exe(one), false) : null;
    }
    private static string Exe(string app) => app switch
    {
        "Terminal" => "WindowsTerminal.exe", "Command Prompt" => "cmd.exe", "Google Chrome" => "chrome.exe", "Microsoft Edge" => "msedge.exe",
        _ => app.ToLowerInvariant().Replace(" ", "") + ".exe",
    };
    public Task Open(FoundApp a, CancellationToken t)
    {
        if (!Did("open " + a.Name)) Blank(a.Name, a.Exe ?? "explorer.exe");
        return Task.CompletedTask;
    }
    public Task OpenPage(Uri page, CancellationToken t)
    {
        if (!Did("page " + Uri.UnescapeDataString(page.AbsoluteUri))) Blank("Google Chrome", "chrome.exe");
        return Task.CompletedTask;
    }
    /// <summary>A window no case planned for: it opens, but holds nothing to work with.</summary>
    private void Blank(string app, string exe)
    {
        if (screen.Exe == exe) return;
        at = ""; screen = new(app, exe, ["window button Minimize", "window button Maximize", "window button Close"]);
        targets = Read(screen); focused = null; typed.Clear();
    }
    public Task Pause(int ms, CancellationToken t) { t.ThrowIfCancellationRequested(); return Task.CompletedTask; }
}
