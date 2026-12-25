// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Murmur.Core;

public abstract record Verdict
{
    public sealed record Allow : Verdict;
    public sealed record Confirm(string Text) : Verdict;
    public sealed record Deny(string Text) : Verdict;

}

/// <summary>
/// What else is known when a step is checked. <paramref name="Words"/> is the text in the window, <paramref name="Typed"/> what this app was given
/// before, <paramref name="Filled"/> whether a form holds text that a reload would lose. Without it, a step that needs it asks.
/// </summary>
public sealed record Around(IReadOnlyList<Target> Targets, IReadOnlyList<string> Words, string Typed = "", bool Filled = true);

/// <summary>
/// Every step from every lane passes here right before it runs.
/// Rules follow Freefall's gate.py (MIT), with label checks added.
/// On Windows the "bundle" argument is the process executable name, such as WindowsTerminal.exe.
/// </summary>
public static class Safety
{
    private const RegexOptions O = RegexOptions.CultureInvariant;

    private static readonly Regex Risky = new(@"(?i)\b(send|reply all|forward|delete|remove|erase|trash|discard|don['’]?t save|pay|buy|purchase|order|checkout|check out|subscribe|unsubscribe|transfer|withdraw|donate|submit|post|publish|tweet|share|invite|confirm|approve|accept|agree|authorize|allow|grant|install|uninstall|reset|format|sign out|log out|shut down|restart|deploy|merge|overwrite|replace|clear all)\b", O);

    /// <summary>More of the same for buttons, links and menus. In a list these words are mostly the name of a mail, a file or a song.</summary>
    private static readonly Regex RiskyButton = new(@"(?i)(^(re ?)?(run|execute|launch|book|call|place|bid|bet|empty|block|leave|end|unlock|kill|ban|vote|comment|enrol+|register|apply for|upload|update|sell|trade|swap|exchange|raise|all in|fire|push|commit|release|drop|connect|answer|decline|dial|record|sign|get|get (app|it|now)|quit)$" +
        @"|^(run|execute|book|call|empty|block|leave|vote|upload|report|end|kill) (?!(on|up|down|to|a page)\b)\w|^cancel \w|^place (it|your|the|an?|orders?|bids?|bets?|now|call)\b|^(join|complete|invest|stake|redeem|claim|pledge|contribute|remit|unlock|commit|push|sell|e sign) \w|^(join|invest|stake|redeem|claim|pledge|contribute|remit)$|^sign (?!in\b)\w|^update (now|all|and|account|payment|plan)|^open anyway|^clear (?!(search|filters?|formatting|selection|text|entry)\b)\w" +
        @"|\b(resend|payments?|reserve|upgrade|renew|top up|add funds|deposit|charge|sign up|join now|logout|logoff|log off|signout|shutdown|reboot|power off|wipe|purge|destroy|terminate|deactivate|disable|enable|turn off(?! (captions|subtitles|microphone|camera|mic)\b)" +
        @"|turn on (sharing|remote|access|location)|grant|revoke|unpair|disconnect|unfriend|move to (bin|junk|spam)|without saving|anyway|trust|give access|make (public|owner|admin)|close (tabs?|window|all|account|anyway|other tabs|app|document)" +
        @"|(show|reveal|view|copy) (password|secret|key|recovery)|factory|revert|roll ?back|restore defaults?|unsend|recall|start (your |a |my )?(free |new )?(trial|membership|subscription|recording|sharing)|link account|authorise|turn in|hand in|go public|recycle|bin|spam|opt (in|out)" +
        @"|add (cards?|members?|people|users?|admins?)|save card|(video|voice|audio|phone) call|repost|retweet|reblog|reorder|cash out|suspend|freeze|disarm|force quit|notify|do not save|close my|apply to all" +
        @"|change (password|email|phone|address|plan|card|pin|owner|permissions?)|payout|refund|dispatch|broadcast|go live|make an offer|make offer)\b)", O);

    private static readonly Regex Price = new(@"[$€£¥₹]\s?\d|\d\s?(€|£|zł|Kč|kr\b|USD\b|EUR\b|GBP\b|CHF\b|CZK\b|PLN\b)", O);

    /// <summary>Lines of a window that make an answer matter.</summary>
    private static readonly Regex Weighty = new(@"(?i)can(no|['’])t be (undone|reversed|recovered)|cannot be|permanent|irreversibl|are you sure|order total|payment|billing|card (number|ending)|subscription|\bwill be (deleted|removed|erased|lost|sent|charged|shared|installed)", O);

    // Mac original: the first line below (rm -rf, sudo, mkfs, dd, fork bomb, curl or wget piped to a shell, the Mac disk tools).
    // The second line adds PowerShell and cmd patterns for Windows.
    private static readonly Regex Shell = new(
        @"(?i)(rm\s+-[a-z]*r[a-z]*f|rm\s+-[a-z]*f[a-z]*r|\bsudo\b|\bmkfs\b|\bdd\s+if=|:\(\)\s*\{|curl[^|]*\|\s*(ba|z)?sh|wget[^|]*\|\s*(ba|z)?sh|\bdiskutil\s+erase|csrutil\s+disable" +
        @"|\biex\b|invoke-expression|(invoke-webrequest|iwr)[^|]*\|\s*iex|remove-item\b[^\n]*-recurse|\brd\s+/s|\brmdir\s+/s|\bdel\s+(/[a-z]\s+)*/[sq]\b|\bformat\s+[a-z]:|\breg\s+delete|set-executionpolicy|\bbcdedit|\bvssadmin\s+delete|\bcipher\s+/w" +
        @"|\b(ri|rm|del|erase|rmdir|rd|remove-item)\s[^\n]*\s-r(ecurse)?\b|\bicm\b|invoke-command|scriptblock\]?::create|start-process\b[^\n]*-verb\s+runas" +
        @"|\bdiskpart\b|\bmshta\b|-encodedcommand\b|\s-enc?\s|downloadstring|frombase64string|\bcertutil\b[^\n]*-urlcache|\bbitsadmin\b" +
        // Disks, accounts, scheduled tasks, ownership, the registry and loading code into system hosts.
        @"|\bformat-volume\b|\bclear-disk\b|\bremove-partition\b|\bshutdown(\.exe)?\b[^\n]*\s[/-][srpf]\b|\bnet(\.exe)?\s+(user|localgroup)\b|\bschtasks(\.exe)?\b[^\n]*[/-]create\b" +
        @"|\bwmic\b|\btakeown\b|\bicacls\b|\breg(\.exe)?\s+(add|import|load|restore)\b|\brundll32\b|\bregsvr32\b" +
        // The same commands in their other spellings, and switching off what protects the PC.
        @"|\brm\s+(-\S+\s+)*(-r\b|-R\b|--recursive)|\b(rd|rmdir|del|erase)\s*/[sq]\b|\b(rd|rmdir|del|erase)\s[^\n]*\s/[sq]\b|\bformat(\.com)?\s+(/\S+\s+)*[a-z]:(?!\w)|\breg(\.exe)?\s+delete\b" +
        @"|\b(powershell|pwsh)(\.exe)?\b[^\n]*\s[-/]e[a-z]*\s|(curl|wget|iwr|irm)\b[^|\n]*\|\s*(python|perl|ruby|node|cmd|powershell|pwsh|(ba|z|da|fi|k)?sh)\b|\b(ba|z|da)?sh\s+(-c\s+)?(<|\$)\(\s*(curl|wget)" +
        @"|\b(set|add|remove)-mppreference\b|\bnetsh\s+(adv)?firewall\b|\b(stop|restart)-computer\b|\bclear-(recyclebin|content|eventlog)\b|\bwevtutil(\.exe)?\s+cl|\bsc(\.exe)?\s+(delete|create|stop|config)\s" +
        @"|\b(new-localuser|add-localgroupmember|new-service|register-scheduledtask|remove-itemproperty|initialize-disk)\b|\bfind\s[^\n]*\s-(delete|exec\s+rm)\b|\bdd\s[^\n]*\bof=|\b(ri|rm|remove-item)\b[^\n]*\s-re\w*|\b(del|erase)\s+(/\w\s+)*\S*\*|\btaskkill\b[^\n]*\s/\w|\bch(mod|own)\s+-r\b|\bdrop\s+(table|database|schema)\s+\w+\s*;" +
        @"|\bmsiexec\b[^\n]*\s/|\brunas\s+/|\brobocopy\b[^\n]*/(mir|purge)|\bcrontab\s+-r|\buserdel\s|\biptables\s+-f|>\s*/dev/(sd|nvme|disk)|\b(shred|wipefs)\s+(-\w|/dev)|\bfsutil\s+\w" +
        @"|%\w+:~|\bjavascript:(?=\S)|\bjavascript:[^\n]*(\w\(|=)|\bvbscript:|\bdata:text/html)", O);

    /// <summary>The text is a command that destroys or takes over something, in any app and however it is spaced or quoted.</summary>
    private static bool Dangerous(string text)
    {
        var plain = string.Concat(text.EnumerateRunes().Where(r => Core.Text.IsNewline((char)Math.Min(r.Value, 0xFFFF)) || Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Format or UnicodeCategory.Control)).Select(r => r.ToString())).Normalize(NormalizationForm.FormKC);
        plain = Regex.Replace(plain, @"\$\{?IFS\}?", " ", O);
        plain = Regex.Replace(plain, @"[\\'""`]", "", O);
        return Shell.IsMatch(plain.Replace("^", "")); // cmd escapes such as r^m^d^i^r
    }


    private static readonly Regex Runs = new(@"(?i)\b(run|execute|debug|paste|play|start|launch|continue)\b", O);

    // Mac original: bundle IDs (com.apple.dt., iterm, raycast, xcode, automator, shortcuts, keyboardmaestro...). Windows matches executable names.
    /// <summary>Apps where typed or pasted text can run as code. Matched broadly: a wrong match only costs a question.</summary>
    private static readonly Regex CodeApps = new(
        @"(?i)(windowsterminal|\bwt\.exe|cmd\.exe|powershell|pwsh|\bwsl|bash|conhost|mintty|wezterm|alacritty|hyper|tabby|warp|kitty|ghostty|" +
        @"\bpythonw?\b|\bpy\.exe|\bnode\.exe|\bssh\.exe|diskpart|cscript|wscript|mshta|\bruby|\birb\b|perl|\bphp|sqlcmd|\bpsql|\bmysql|" +
        @"\bcode\b|vscode|vscodium|cursor|windsurf|devenv|rider|idea|pycharm|webstorm|sublime_text|notepad\+\+|\bzed\b|" +
        @"claude|chatgpt|codex|autohotkey|powertoys|powerautomate|pad\.console|taskscheduler|taskschd|regedit|\bmmc\b|jupyter|rstudio|docker|" +
        @"openconsole|putty|\bkitty|mobaxterm|termius|securecrt|ubuntu|debian|\bkali|msys|cygwin|vim|emacs|eclipse|netbeans|clion|goland|phpstorm|rubymine|datagrip|studio64|spyder|thonny|\bssms|azuredatastudio|dbeaver|heidisql|pgadmin|" +
        // Another PC in a window: what is typed there cannot be checked.
        @"mstsc|msrdc|vmconnect|virtualbox|vmware|anydesk|teamviewer|rustdesk|parsec|\bvnc|vncviewer|" +
        // Start and Windows search: typed words plus Return run a program, like the Run box.
        @"searchhost|searchapp|searchui|startmenuexperiencehost)", O);

    private static readonly Regex Terminals = new(@"(?i)(windowsterminal|\bwt\.exe|cmd\.exe|powershell|pwsh|\bwsl|bash|conhost|openconsole|mintty|wezterm|alacritty|putty)", O);

    /// <summary>Apps whose switches change Windows itself, at once and without an OK.</summary>
    private static readonly Regex SystemApps = new(@"(?i)(systemsettings|sechealthui|securityhealth|\bmmc\b|control\.exe|regedit|optionalfeatures|useraccountcontrol|taskmgr|msconfig)", O);

    /// <summary>A console, code field, Run box or folder address inside an app that is otherwise harmless.</summary>
    private static readonly Regex CodeFields = new(@"(?i)\b(console|terminal|command (prompt|line)|shell|script|repl|code editor|editor content|query editor|sql)\b", O);

    private static readonly Regex GuardedApps = new(
        @"(?i)\b(terminal|command prompt|powershell|windows powershell|cmd|registry editor|task scheduler|settings|credential manager|disk management|computer management|group policy|local group policy|services|warp|wezterm|alacritty|hyper|mintty|console|script editor|autohotkey)", O);

    /// <summary>Typed text reaches a shell in these apps, so every entry is shown and asked.</summary>
    public static bool RunsCode(string bundle) => bundle.Length == 0 || CodeApps.IsMatch(bundle);

    private static bool RunsCode(string bundle, Target? field) => RunsCode(bundle) || (field is not null && (CodeFields.IsMatch(Words.Plain(field.Label))
        || (bundle.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(field.Label, @"(?i)^\W*(open|address|öffnen|otevřít|adres|dirección|indirizzo)", O))));

    /// <summary>A field for a password, or named like one.</summary>
    public static bool Secret(Target field) => field.Role == "password" || (field.IsField && field.Role != "search" && (Words.Secret(Name(field.Label)) || Words.Secret(Name(field.Label).Replace(" ", ""))));

    /// <summary>Characters that a question cannot show truthfully: line breaks, controls, invisible and text-direction marks.</summary>
    private static bool Hidden(Rune c) => Rune.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
        or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned;

    private static string Shown(string text)
    {
        var sb = new StringBuilder();
        foreach (var r in text.EnumerateRunes()) sb.Append(Hidden(r) ? "·" : r.ToString());
        return sb.ToString();
    }

    /// <summary>Text from a screen for a question: on one line, cut, and unable to close the quotes around it.</summary>
    private static string Cited(string text, int most)
    {
        var one = Shown(Regex.Replace(text.Trim(), @"\s*[\r\n]+\s*", " ")).Replace('“', '\'').Replace('”', '\'');
        return Core.Text.Count(one) > most ? Core.Text.Prefix(one, most) + "…" : one;
    }

    /// <summary>A name as plain words, for comparing: "&amp;OK" is ok.</summary>
    private static string Name(string label) => string.Join(" ", Regex.Split(Words.Plain(label).ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0));

    /// <summary>
    /// <paramref name="app"/> and <paramref name="bundle"/> describe what was found; bundle is null for a folder.
    /// <paramref name="alias"/> is set only for an exact match in the fixed name table, never for a guess from part of a name.
    /// </summary>
    public static Verdict CheckOpen(string app, string? bundle, string? alias, string request)
    {
        var label = Cited(app, 60);
        if (GuardedApps.IsMatch(app) || Regex.IsMatch(Words.Plain(app), @"(?i)\b(un)?install|\bsetup\b", O) || (bundle is not null && RunsCode(bundle))) return new Verdict.Confirm($"Open {label}?");
        var said = " " + Router.Key(request) + " ";
        var named = new[] { app, alias ?? "" }.Select(Router.Key).Any(k => k.Length > 0 && said.Contains(" " + k + " ", StringComparison.Ordinal));
        return named ? new Verdict.Allow() : new Verdict.Confirm($"Open {label}? You did not name it.");
    }

    /// <summary>
    /// Text on a screen must not be able to pick an address. The owner said it exactly, or asked to go to its name: "open example" for example.com.
    /// Other words never count, and only .com is guessed. Null means not said, false means only the name was said.
    /// </summary>
    public static bool? SaidAddress(string site, string request)
    {
        static string Bare(string w) => w.StartsWith("www.", StringComparison.Ordinal) ? w[4..] : w;
        site = Bare(site.ToLowerInvariant());
        var edge = ".,!?;:\"'()“”‘’".ToCharArray();
        var words = request.ToLowerInvariant().Replace(" dot ", ".").Split((char[]?)null).Select(w => Bare(w.Trim(edge))).Where(w => w.Length > 0).ToList();
        if (words.Contains(site)) return true;
        var parts = site.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || parts[1] != "com") return null;
        for (int start = 1; start < words.Count; start++)
        {
            if (!new[] { "open", "visit", "to", "launch" }.Contains(words[start - 1])) continue;
            var joined = "";
            foreach (var w in words.Skip(start).Take(4)) { joined += w; if (joined == parts[0]) return false; }
        }
        return null;
    }

    /// <summary>A web address can carry text off this PC, so words the owner did not say are shown first.</summary>
    public static Verdict CheckWeb(string site, string query, string request)
    {
        var said = new HashSet<string>(Core.Text.Split(Router.Key(request.ToLowerInvariant().Replace(" dot ", ".")), ' '));
        bool named;
        if (site.Contains('.'))
        {
            if (SaidAddress(site, request) is not { } exact) return new Verdict.Deny("I only open addresses you say.");
            named = exact;
        }
        else named = said.Contains(site) || (site == "google" && query.Length > 0) || (site == "x" && said.Contains("twitter"));
        var spoken = Core.Text.Split(Router.Key(query), ' ').All(said.Contains);
        // Invisible characters are not words, but they can carry text.
        if (named && spoken && !query.EnumerateRunes().Any(Hidden)) return new Verdict.Allow();
        return new Verdict.Confirm(query.Length == 0 ? $"Open {site}?" : $"Search {site} for “{Shown(query)}”?");
    }

    // Mac original: cmd+l/t/f/c/a/z/shift+z/s/n/r/[/]/=/-, ctrl+tab, ctrl+shift+tab, shift+tab, cmd+tab.
    // cmd becomes ctrl, the app switcher becomes alt+tab, and redo ctrl+y is added.
    private static readonly HashSet<string> SafeCombos = new()
    {
        "ctrl+l", "ctrl+t", "ctrl+f", "ctrl+c", "ctrl+a", "ctrl+z", "ctrl+y", "ctrl+shift+z", "ctrl+s", "ctrl+n", "ctrl+[", "ctrl+]", "ctrl+=", "ctrl+-",
        "ctrl+tab", "ctrl+shift+tab", "shift+tab", "alt+tab",
    };
    private static readonly HashSet<string> SafeKeys = new() { "up", "down", "left", "right", "tab", "escape", "pageup", "pagedown", "home", "end" };

    /// <summary>Combos that open a system door. They are always shown first, whatever app is in front.</summary>
    /// <summary>Keys that reach a shell in one step. Refused in both modes; the open step starts apps instead.</summary>
    private static readonly Dictionary<string, string> Shut = new()
    {
        ["win+r"] = "I never open the Run box. Ask me to open the app instead.",
        ["win+x"] = "I never open the power user menu. It reaches the terminal.",
    };

    private static readonly Dictionary<string, string> Doors = new()
    {
        ["ctrl+alt+delete"] = "Open the security screen? It can sign out or shut down.",
        ["ctrl+shift+escape"] = "Open Task Manager? It can end programs.",
    };

    private static bool IsList(string role) => role is "row" or "listitem" or "treeitem";
    /// <summary>Controls that do something at once, so a name that says nothing is a reason to ask.</summary>
    private static bool Acts(string role) => role is "button" or "window button" or "link" or "menuitem" or "menu" or "listitem";

    private static bool IsRisky(string label, bool list = false)
    {
        var plain = Words.Plain(label);
        // As it is, with a hyphen or full stop as a space, and without any space: "Check-out", "S.e.n.d", "Sen d".
        foreach (var v in new[] { label, plain, Name(label), Name(label).Replace(" ", "") })
            if (Risky.IsMatch(v) || Words.Risky(v) || Sends(v) || (!list && RiskyButton.IsMatch(v))) return true;
        // Nobody writes a button with a space after each letter.
        return Regex.IsMatch(plain, @"(?:(?<!\p{L})\p{L}(?!\p{L})[^\p{L}\p{N}]*){4,}", O);
    }

    private static bool Latin(Rune r) => r.Value < 0x250 || r.Value is >= 0x1E00 and < 0x1F00;

    /// <summary>One word with letters of two alphabets, or with letters that only look like ordinary ones.</summary>
    private static bool Mixed(string label) => Regex.Split(label, @"[^\p{L}\p{M}\p{Cf}]+").Any(w =>
    {
        var letters = w.EnumerateRunes().Where(Rune.IsLetter).ToList();
        return letters.Any(r => r.Value is (>= 0x250 and < 0x2B0) or (>= 0x1D00 and < 0x1DC0) or (>= 0xA720 and < 0xA800))
            || (letters.Count > 2 && letters.Any(Latin) && letters.Any(r => r.Value is >= 0x370 and < 0x590));
    });

    /// <summary>Signs whose meaning is everyday knowledge: a calculator, a menu, a player, a star.</summary>
    private const string Signs = "+-−–—×÷=*/.,%()√^<‹«>›»…⋮⋯☰≡▾▼▲▴⌄⌃⏮⏭⏸⏯⏵▶►🔍🔎★☆?:✕✖";

    /// <summary>Why a name says too little to click without asking, or null.</summary>
    private static string? Unclear(Target t)
    {
        var letters = t.Label.EnumerateRunes().Where(Rune.IsLetter).ToList();
        if (Mixed(t.Label)) return "Its letters are not what they look like.";
        if (!Acts(t.Role) && t.Role is not ("checkbox" or "radio" or "popup")) return null;
        if (letters.Count == 0 && !t.Label.EnumerateRunes().Any(Rune.IsDigit))
            return t.Label.EnumerateRunes().All(r => Rune.IsWhiteSpace(r) || r.Value == 0xFE0F || Signs.Contains(r.ToString(), StringComparison.Ordinal)) ? null : "I can't tell what it does.";
        // Links and lists are full of names in other alphabets. A button in one is a word that no list here knows.
        if (t.Role is not ("link" or "listitem") && letters.Any(r => !Latin(r)) && !(letters.Count == 1 && letters[0].Value is >= 0x370 and < 0x400)) return "I can't read its name.";
        return t.Role is not ("link" or "listitem") && Core.Text.Count(t.Label) >= MostName ? "Its name goes on, but I can't see the rest." : null;
    }

    /// <summary>The Windows side cuts names here.</summary>
    private const int MostName = 119;

    /// <summary>A click that sends a message or mail.</summary>
    public static bool Sends(string label) => Regex.IsMatch(Words.Plain(label), @"(?i)^\W*(re)?send\b", O) || Words.Sends(Words.Plain(label));

    /// <summary>The text of a window without the names of its controls.</summary>
    private static List<string> Prose(Around around)
    {
        var names = around.Targets.Select(t => t.Label.Trim()).ToHashSet();
        return around.Words.Where(w => w.Trim().Length > 0 && !names.Contains(w.Trim())).ToList();
    }

    private static bool Matters(string line, bool price = true) => (price && Price.IsMatch(line)) || Weighty.IsMatch(line) || (line.Contains('?') && (Risky.IsMatch(line) || Words.Risky(line)));

    /// <summary>What a dialog or form is about, as it says itself. Null when that cannot be read, or with <paramref name="weighty"/> when nothing in it matters.</summary>
    private static string? About(Around? around, bool weighty = false)
    {
        if (around is null) return null;
        var prose = Prose(around);
        var lines = prose.Where(l => Matters(l)).Take(2).ToList();
        if (lines.Count == 0) lines = prose.Where(l => l.Contains('?')).Concat(weighty ? [] : prose).Distinct().Take(2).ToList();
        return lines.Count == 0 ? null : " It says: " + string.Join(" ", lines.Select(l => "“" + Cited(l, 90) + "”"));
    }

    /// <summary>
    /// What a Yes depends on in the text of a window: its title, amounts and questions. When this is not the same after a question, the Yes was for
    /// something else. Clocks, counters and new lines further down do not count.
    /// </summary>
    public static IReadOnlyList<string> Stakes(IReadOnlyList<string> words) =>
        [.. words.Take(1).Select(w => string.Concat(w.Where(char.IsLetter))), .. words.Where(w => Price.IsMatch(w) || Weighty.IsMatch(w) || w.Contains('?'))];

    /// <summary>Whether a reload would lose something. Address bars and searches always hold text.</summary>
    public static bool Filled(IReadOnlyList<(Target Field, string Text)> fields) =>
        fields.Any(f => f.Field.Role != "search" && f.Text.Trim().Length > 0 && !Name(f.Field.Label).Contains("search", StringComparison.Ordinal) && !Regex.IsMatch(f.Text.Trim(), @"^[^\s@]+[.:/][^\s@]+$", O));

    /// <summary>Whether an answer such as Next or Save carries something out here. Not knowing counts as yes.</summary>
    private static bool Decides(string name, Around? around)
    {
        if (around is null || Prose(around) is not { Count: > 0 } prose) return true;
        if (Words.Cancels(name)) return prose.Any(l => Regex.IsMatch(l, @"(?i)\bcancel", O) || Words.Cancels(Name(l)));
        return around.Targets.Any(t => Acts(t.Role) && Words.Cancels(Name(t.Label))) || prose.Any(l => Matters(l, !Words.Steps(name)));
    }

    private static Verdict CheckClick(Target t, string bundle, Around? around)
    {
        var name = Name(t.Label);
        string Click(string? more = null)
        {
            // A risky word further on must not be cut off.
            var most = IsRisky(Core.Text.Prefix(t.Label, 60)) || !IsRisky(t.Label) ? 60 : 240;
            return $"Click “{Cited(t.Label, most)}”?" + (more is null ? "" : " " + more);
        }
        if (t.Role is not ("button" or "window button" or "link" or "menuitem" or "menu" or "tab" or "checkbox" or "radio" or "popup" or "field" or "textarea" or "search" or "password") && !IsList(t.Role))
            return new Verdict.Confirm(t.Label.Length == 0 ? "Click something with no name?" : Click("I don't know what kind of control it is."));
        if (t.Label.Trim().Length == 0) return new Verdict.Confirm($"Click a {t.Role} with no name?");
        if (IsRisky(t.Label, IsList(t.Role)))
        {
            var price = around is null || Sends(t.Label) ? null : Prose(around).FirstOrDefault(l => Price.IsMatch(l));
            return new Verdict.Confirm(Click(price is null ? null : $"It says: “{Cited(price, 90)}”"));
        }
        if (RunsCode(bundle) && (Runs.IsMatch(t.Label) || Words.Runs(t.Label) || t.Label.IndexOfAny(['▶', '►', '⏵']) >= 0)) return new Verdict.Confirm(Click());
        if (Unclear(t) is { } why) return new Verdict.Confirm(Click(why));
        if (t.Role is "button" && Price.IsMatch(t.Label)) return new Verdict.Confirm(Click());
        if (t.Role is "checkbox" or "radio" && SystemApps.IsMatch(bundle)) return new Verdict.Confirm(Click("It changes a setting."));
        if (t.Role == "window button" && !Words.Sizes(name)) return new Verdict.Confirm(Click());
        if (!Acts(t.Role)) return new Verdict.Allow();
        var answer = (name is "" && t.Label.IndexOfAny(['✕', '✖']) >= 0) || name == "x" ? "close" : name;
        if (Words.Answers(answer) || ((Words.MayAnswer(answer) || Words.Cancels(answer) || Words.Counts(answer)) && Decides(answer, around))) return new Verdict.Confirm(Click() + About(around));
        if (Known(t, name, bundle)) return new Verdict.Allow();
        if (t.Role is "button" or "menuitem") return new Verdict.Confirm(Click($"I don't know what this {(t.Role == "button" ? "button" : "menu item")} does.") + About(around, true));
        // Links, menus and lists mostly carry the names of things. The ones that sound or stand like a button ask.
        if (Words.Orders(name, t.Role == "listitem" ? 2 : 5) || BesideCancel(t, around?.Targets ?? []))
            return new Verdict.Confirm(Click(t.Role == "link" ? "This link may do more than open a page." : "It may do more than show something.") + About(around, true));
        return new Verdict.Allow();
    }

    /// <summary>
    /// The name is on the list of harmless ones, or is only everyday signs or one digit. Nobody but the owner's Yes makes an unknown name known:
    /// also when the owner said it, it can be about money, a vote or a message.
    /// </summary>
    private static bool Known(Target t, string name, string bundle) => name.Length == 0 || Words.Harmless(name)
        // One letter in brackets is the key for it: "Play (k)".
        || Words.Harmless(Name(Regex.Replace(t.Label, @"\s*\(\p{L}\)\s*$", "", O)))
        || Regex.IsMatch(t.Label.Trim(), @"^(\d|\p{IsGreek})$", O)
        // In Windows three dots say that a dialog comes first.
        || Regex.IsMatch(t.Label.Trim(), @"^(?i)open(\.\.\.|…)$", O)
        // The app itself says what kind of names its buttons carry. A web page cannot be one of these.
        || (name.StartsWith("play ", StringComparison.Ordinal) && Players.IsMatch(bundle)) || (name is "clear" or "add" or "subtract" or "multiply" or "divide" && Calculators.IsMatch(bundle))
        || (bundle.Equals("SystemSettings.exe", StringComparison.OrdinalIgnoreCase) && t.Label.Contains(',') && Pages.IsMatch(name));

    private static readonly Regex Calculators = new(@"(?i)^(calculatorapp|calculator|calc|win32calc)\.exe$", O);
    /// <summary>A card that opens a page of Settings: the page's name, then a list of what is on it.</summary>
    private static readonly Regex Pages = new(@"^(display|sound|notifications|power battery|storage|colou?rs|mouse|touchpad|typing|themes|background|lock screen|taskbar|fonts|printers scanners|cameras|nearby sharing|multitasking|clipboard|about|date time|language region|text size|narrator|magnifier|contrast themes|captions)( \w+){2,}$", O);
    private static readonly Regex Players = new(@"(?i)^(spotify|applemusic|itunes|vlc|wmplayer|microsoft\.media\.player|tidal|deezer|foobar2000|musicbee|winamp)\.exe$", O);

    /// <summary>A short name of a link or list item right beside a Cancel: a dialog that draws its buttons as links.</summary>
    public static bool BesideCancel(Target t, IReadOnlyList<Target> all)
    {
        if (t.Role is not ("link" or "listitem") || Words.Harmless(Name(t.Label)) || Name(t.Label).Split(' ').Length > 4) return false;
        return Enumerable.Range(0, all.Count).Any(i => Same(all[i], t) && Enumerable.Range(i - 2, 5).Any(k => k >= 0 && k < all.Count && Acts(all[k].Role) && Words.Cancels(Name(all[k].Label))));
    }

    /// <summary>A field that can hold a message, not its address line, subject or a search. Return there can send it.</summary>
    public static bool Body(Target field)
    {
        var k = Name(field.Label);
        return field.IsField && field.Role != "search" && !Words.To(k) && !Words.Copies(k) && !new[] { "from", "subject" }.Any(x => k == x || k.StartsWith(x + " ", StringComparison.Ordinal));
    }

    /// <summary>
    /// Who a message goes to and how it starts, so a yes is never blind. Null when neither can be read.
    /// The text of <paramref name="focus"/>, the field Return is pressed in, comes before a longer one elsewhere.
    /// </summary>
    public static string? SendDetail(IReadOnlyList<(Target Field, string Text)> fields, Target? focus = null, int most = 60)
    {
        var full = fields.Where(f => f.Text.Trim().Length > 0 && !Secret(f.Field)).ToList();
        string? All(Func<string, bool> kind) => full.Where(f => kind(Name(f.Field.Label))).Select(f => Cited(f.Text, 60)).ToList() is { Count: > 0 } l ? string.Join(", ", l) : null;
        var to = (All(Words.To), All(Words.Copies)) switch { ({ } t, { } c) => $"To {t}, copy to {c}", ({ } t, null) => $"To {t}", (null, { } c) => $"Copy to {c}", _ => null };
        var body = full.Where(f => focus is not null && Same(f.Field, focus)).Concat(full.Where(f => Body(f.Field)).OrderByDescending(f => f.Text.Length)).Select(f => Cited(f.Text, most)).FirstOrDefault();
        return (to, body) switch { (not null, not null) => $"{to}: “{body}”", (not null, null) => to, (null, not null) => $"“{body}”", _ => null };
    }

    /// <summary>The same control in the same place. One that moved may belong to something else now.</summary>
    public static bool Same(Target? a, Target? b) => a is null || b is null ? a is null && b is null
        : a.Role == b.Role && a.Label == b.Label && Math.Abs(a.Rect.X - b.Rect.X) <= 3 && Math.Abs(a.Rect.Y - b.Rect.Y) <= 3;

    /// <summary><paramref name="focus"/> is the field that has the keyboard, when known.</summary>
    public static Verdict Check(Step step, Target? target, Target? focus, string bundle, Around? around = null)
    {
        switch (step)
        {
            case Step.Click: return target is null ? new Verdict.Deny("That control is gone.") : CheckClick(target, bundle, around);
            case Step.Type t:
            {
                if ((target ?? focus) is not { } field) return new Verdict.Deny("I can't see where that would be typed.");
                if (Secret(field)) return new Verdict.Deny(NoPassword);
                // Pieces typed one after another count as one text.
                if (Dangerous(t.Text) || Dangerous(around?.Typed + t.Text)) return new Verdict.Deny("That text is a dangerous shell command.");
                if (RunsCode(bundle, field))
                {
                    if (Core.Text.Count(t.Text) > 300) return new Verdict.Deny("That is too much text to check for this app.");
                    if (t.Text.EnumerateRunes().Any(Hidden)) return new Verdict.Deny("I only type one plain line at a time in this app.");
                    return new Verdict.Confirm($"Type this here? {t.Text}");
                }
                if (t.Text.Any(c => char.IsControl(c) && !Core.Text.IsNewline(c) && c != '\t')) return new Verdict.Deny("That text holds control characters, so I left it.");
                // A tab moves focus to the next control, so it counts like a line break.
                if (t.Text.Any(Core.Text.IsNewline) || t.Text.Contains('\t')) return new Verdict.Confirm($"Type several lines? Line breaks can send a message. “{Cited(string.Join("·", t.Text.Split('\n', '\t')), 160)}”");
                return new Verdict.Allow();
            }
            case Step.Key k:
            {
                var keys = k.Keys;
                var combo = string.Join("+", Keys.Modifiers.Where(keys.Contains).Concat(keys.Where(x => !Keys.Modifiers.Contains(x))));
                if (Shut.TryGetValue(combo, out var shut)) return new Verdict.Deny(shut);
                if (Doors.TryGetValue(combo, out var door)) return new Verdict.Confirm(door);
                var code = RunsCode(bundle, focus);
                var types = keys[^1] is "space" or "delete" or "forwarddelete" || keys[^1].Length == 1;
                if (focus is not null && Secret(focus) && ((types && keys.All(x => x == keys[^1] || x == "shift")) || combo is "ctrl+v" or "ctrl+shift+v" or "ctrl+x")) return new Verdict.Deny(NoPassword);
                // The control that has the keyboard is what Return and Space press.
                var on = focus is { IsField: false } ? focus.Label.Trim().Length > 0 ? $" on “{Cited(focus.Label, 120)}”" : $" on a {Cited(focus.Role, 20)} with no name" : "";
                if (combo == "ctrl+r") return !code && around is { Filled: false } ? new Verdict.Allow() : new Verdict.Confirm("Reload this? What is typed here can be lost.");
                if (combo == "ctrl+c" && Terminals.IsMatch(bundle)) return new Verdict.Confirm("Press ctrl+c? In a terminal it stops what is running.");
                if (combo == "ctrl+v")
                    return !code && focus?.IsField == true ? new Verdict.Allow() : new Verdict.Confirm("Paste here? It can run or send something.");
                if (SafeCombos.Contains(combo) || keys.All(SafeKeys.Contains)) return new Verdict.Allow();
                if (combo == "return")
                {
                    // The role comes from the search subrole. Labels are app text and never decide.
                    if (!code && focus?.Role == "search") return new Verdict.Allow();
                    return new Verdict.Confirm($"Press Return{on}? It can send or submit.");
                }
                // Outside a text field a single key can be an app shortcut.
                if (keys.Count == 1 && types && combo != "forwarddelete" && !code && focus?.IsField == true) return new Verdict.Allow();
                return new Verdict.Confirm($"Press {combo}{(combo == "space" ? on : "")}?");
            }
            case Step.Open o: return CheckOpen(o.Name, "", null, "");
            case Step.Web w: return CheckWeb(w.Site, w.Query, "");
            case Step.Scroll or Step.Look or Step.Read or Step.Note or Step.Hard or Step.Say or Step.Done: return new Verdict.Allow();
            default: return new Verdict.Deny("I don't know that step.");
        }
    }

    internal const string NoPassword = "I never type into password fields.";

    /// <summary>What a text typed in pieces has become: "form", then Backspace, then "at c:".</summary>
    public static string Joined(string typed, string text)
    {
        var all = text == "\b" ? typed.Length > 0 ? typed[..^1] : "" : typed + text;
        return all.Length > 2000 ? all[^2000..] : all;
    }

    /// <summary>Return would run a dangerous line that is already there.</summary>
    public static bool RunsDanger(IReadOnlyList<(Target Field, string Text)> fields, Target? focus, string bundle) => RunsCode(bundle, focus) && fields.Any(f => Dangerous(f.Text));
}
