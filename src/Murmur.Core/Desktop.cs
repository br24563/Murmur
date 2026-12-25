// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Murmur.Core;

/// <summary>
/// Pure rules about Windows desktop windows, keys and timing. The app layer reads the facts (class names, styles,
/// process names) with Win32 and asks here, so the rules can be tested on any system.
/// </summary>
public static class Desktop
{
    // ---- Shell windows ---------------------------------------------------------------------------------------------

    /// <summary>The taskbar, tray, task view, Start and search surfaces. They are never "the app in front".</summary>
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging",
    };

    /// <summary>Processes whose CoreWindow is a shell surface (Start, search, the action centre and flyouts).</summary>
    private static readonly HashSet<string> ShellHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost.exe", "SearchHost.exe", "SearchApp.exe", "SearchUI.exe", "ShellExperienceHost.exe",
    };

    /// <summary>
    /// True for a shell window: a known shell class, or a Windows.UI.Core.CoreWindow owned by a shell host process,
    /// or any window that is invisible or cloaked by DWM (such as a suspended Store app or a window on another desktop).
    /// </summary>
    public static bool IsShell(string className, string? exe, bool visible = true, bool cloaked = false)
    {
        if (!visible || cloaked) return true;
        if (ShellClasses.Contains(className)) return true;
        return className == "Windows.UI.Core.CoreWindow" && exe is not null && ShellHosts.Contains(FileName(exe));
    }

    /// <summary>The desktop, tooltips and other windows that are never a popup of an app.</summary>
    private static readonly HashSet<string> NeverPopup = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "tooltips_class32", "SysShadow", "IME", "MSCTFIME UI",
    };

    /// <summary>Classes of real popups: a menu, a combo box list.</summary>
    private static readonly HashSet<string> PopupClasses = new(StringComparer.Ordinal) { "#32768", "ComboLBox" };

    /// <summary>
    /// A window above the front one that belongs to it: owned by it (directly or through an owner chain), or a menu or
    /// list popup, or a Chromium popup (Chrome_WidgetWin_1 with WS_POPUP). Tool windows, tooltips and the desktop never count.
    /// </summary>
    public static bool IsPopupOf(string className, bool ownedByFront, bool popupStyle, bool toolWindow, string? exe)
    {
        if (IsShell(className, exe) || NeverPopup.Contains(className) || className.StartsWith("tooltips_class", StringComparison.Ordinal)) return false;
        if (PopupClasses.Contains(className)) return true;
        if (toolWindow) return false;
        if (ownedByFront) return true;
        return className == "Chrome_WidgetWin_1" && popupStyle;
    }

    /// <summary>The file name of a Windows path, on any system (Path.GetFileName on a Mac ignores backslashes).</summary>
    public static string FileName(string path) => path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];

    // ---- Talk keys -------------------------------------------------------------------------------------------------

    /// <summary>One choice of talk key. <see cref="Swallow"/> keys never reach apps (Caps Lock would toggle, Copilot would open).</summary>
    public sealed record TalkKey(string Id, string Name, uint Vk, bool Swallow);

    /// <summary>The talk keys on offer. Right Ctrl is the default: right Alt is AltGr on many layouts.</summary>
    public static readonly IReadOnlyList<TalkKey> TalkKeys = BuildTalkKeys();

    public const string DefaultTalkKey = "rightctrl";

    private static List<TalkKey> BuildTalkKeys()
    {
        var list = new List<TalkKey>
        {
            new("rightctrl", "right Ctrl", 0xA3, false),
            new("rightalt", "right Alt", 0xA5, false),
            // The Copilot key sends Win+Shift+F23.
            new("copilot", "the Copilot key", 0x86, true),
            new("capslock", "Caps Lock", 0x14, true),
        };
        for (int f = 13; f <= 24; f++) list.Add(new("f" + f, "F" + f, (uint)(0x7C + f - 13), true));
        return list;
    }

    /// <summary>The talk key for a saved id. Unknown ids fall back to right Ctrl.</summary>
    public static TalkKey Talk(string? id) => TalkKeys.FirstOrDefault(k => k.Id == id) ?? TalkKeys[0];

    /// <summary>
    /// The owner held the talk key alone long enough to mean talk, not a shortcut such as right Ctrl+C.
    /// Before this the microphone already records, so no word is lost, but nothing shows.
    /// </summary>
    public const int TalkShowMs = 250;

    /// <summary>
    /// How many threads read the words. Two threads that share one core get in each other's way, so never more than there are cores.
    /// Measured on GitHub's machine with 2 cores and 4 processors: 2 threads take a fifth to a third less time than 3.
    /// </summary>
    public static int SpeechThreads(int processors, int? cores) => Math.Max(2, Math.Min(AudioMath.Threads(processors), cores ?? int.MaxValue));

    // ---- Typing pace -----------------------------------------------------------------------------------------------

    private static readonly HashSet<string> SlowTypers = new(StringComparer.OrdinalIgnoreCase)
    {
        // Browsers
        "chrome.exe", "msedge.exe", "brave.exe", "firefox.exe", "opera.exe", "vivaldi.exe", "arc.exe", "comet.exe", "msedgewebview2.exe",
        // Terminals
        "windowsterminal.exe", "wt.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "openconsole.exe", "mintty.exe",
        "wezterm-gui.exe", "alacritty.exe", "warp.exe", "tabby.exe", "hyper.exe",
        // Electron apps
        "code.exe", "cursor.exe", "windsurf.exe", "slack.exe", "discord.exe", "teams.exe", "ms-teams.exe", "notion.exe", "obsidian.exe",
        "figma.exe", "claude.exe", "chatgpt.exe", "signal.exe", "postman.exe", "spotify.exe", "whatsapp.exe", "linear.exe", "github desktop.exe",
    };

    /// <summary>
    /// Characters per input batch and the pause between batches. Browsers, terminals and Electron apps drop or reorder
    /// characters that arrive too fast, so they get smaller batches and longer gaps.
    /// </summary>
    public static (int Batch, int GapMs) TypingPace(string? exe) =>
        exe is not null && SlowTypers.Contains(FileName(exe)) ? (4, 15) : (8, 10);

    // ---- Modifiers -------------------------------------------------------------------------------------------------

    /// <summary>Shift, Ctrl, Alt and both Windows keys. Injected keys pick these up when the owner still holds one.</summary>
    public static readonly IReadOnlyList<int> HeldModifiers = new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C };
}
