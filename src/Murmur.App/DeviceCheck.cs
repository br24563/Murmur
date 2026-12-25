using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using static Murmur.App.Native;

namespace Murmur.App;

/// <summary>
/// Murmur.exe --check-devices folder: the talk key, the microphone, the bar and speech setup on a real Windows, without an AI.
/// Takes about a minute and presses keys. GitHub's machine has no microphone and one screen at 100%, so what needs more is not covered.
/// </summary>
internal static class DeviceCheck
{
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string? device, int mode, ref DEVMODE settings);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsW(ref DEVMODE settings, uint flags);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsW")] private static extern int DisplayBack(nint none, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public ushort Spec, Driver, Size, Extra; public uint Fields; public int X, Y; public uint Orientation, Fixed;
        public short Color, Duplex, YResolution, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public ushort LogPixels; public uint Bits, Width, Height, Flags, Frequency, a, b, c, d, e, f, g, h;
    }

    /// <summary>A key as the owner's keyboard would send it: without Murmur's mark.</summary>
    private static void Key(ushort vk, bool up, ushort scan = 0, bool extended = false)
    {
        var i = new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (extended ? KEYEVENTF_EXTENDEDKEY : 0) } } };
        SendInput(1, [i], Marshal.SizeOf<INPUT>());
    }

    private static async Task<bool> Until(Func<bool> done, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { if (done()) return true; await Task.Delay(20); } return done(); }

    public static async Task<int> Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var log = new List<string>(); var failed = 0;
        void Note(string line) { lock (log) { log.Add(line); File.WriteAllLines(Path.Combine(folder, "devices.txt"), log); } }
        void Check(string what, bool ok, string detail) { if (!ok) failed++; Note($"{(ok ? "PASS" : "FAIL")}  {what}: {detail}"); }
        async Task Part(string name, Func<Task> run) { try { await run(); } catch (Exception e) { Check(name, false, e.ToString()); } }
        Note($"{Environment.OSVersion.VersionString}, {RuntimeInformation.ProcessArchitecture}, {GetSystemMetrics(SM_CMONITORS)} screen(s)");

        var asleep = 0; using var over = new CancellationTokenSource(); Guard(over.Token, line => { asleep++; Note(line); });
        await Part("sizes", () =>
        {
            int S<T>() where T : struct => Marshal.SizeOf<T>();
            var sizes = $"{S<INPUT>()} {S<MSG>()} {S<KBDLLHOOKSTRUCT>()} {S<MSLLHOOKSTRUCT>()} {S<MONITORINFO>()} {S<LASTINPUTINFO>()}";
            Check("Windows structures have the right size", sizes == "40 48 24 32 40 8", sizes);
            return Task.CompletedTask;
        });
        await Part("talk key", () => TalkKey(Check));
        await Part("mouse", () => Mouse(Check, Note));
        await Part("microphone", () => Microphone(Check));
        await Part("the bar", () => Bar(Check, Note));
        await Part("the Yes button", () => Yes(Check, Note));
        await Part("a control that is gone", () => Gone(Check));
        await Part("first use", () => FirstUseCheck.Run(Check, Note, folder));
        await Part("speech files", () => SpeechFiles(Check));
        await Part("two copies", () => TwoCopies(Check));
        await Part("screen changes", () => ScreenChanges(Check, Note));
        over.Cancel(); Check("the app answered all the time", asleep == 0, $"asleep {asleep} times");
        foreach (var k in new ushort[] { 0x7C, 0xA3, 0xA5, 0xA2 }) Key(k, true);
        if (File.Exists(AppLog.FilePath)) { Note("---- log"); foreach (var l in File.ReadLines(AppLog.FilePath).Where(l => l.Length > 0 && char.IsDigit(l[0])).TakeLast(40)) Note(l.Length > 300 ? l[..300] : l); }
        Note($"{failed} failed");
        return failed;
    }

    /// <summary>Says so when the UI thread sleeps although work waits for it, and wakes it, so that the check ends and shows where it was.</summary>
    private static void Guard(CancellationToken over, Action<string> say)
    {
        var (ui, id) = (System.Windows.Threading.Dispatcher.CurrentDispatcher, GetCurrentThreadId());
        new Thread(() =>
        {
            while (!over.IsCancellationRequested)
            {
                using var answered = new ManualResetEventSlim(); var beat = ui.BeginInvoke(answered.Set);
                if (!answered.Wait(10_000) && !over.IsCancellationRequested)
                {
                    PostThreadMessageW(id, 0, 0, 0);
                    say($"ASLEEP  the app did not answer for 10 s after the line above; {(answered.Wait(5000) ? "an empty message woke it" : "an empty message did not wake it")}");
                    beat.Wait();
                }
                Thread.Sleep(500);
            }
        }) { IsBackground = true }.Start();
    }

    /// <summary>
    /// A smaller screen, or null for the usual one. Never from the UI thread: for an owner Windows changes the screen from outside too.
    /// </summary>
    private static Task<int> Resize(DEVMODE? to) => Task.Run(() => { if (to is not { } mode) return DisplayBack(0, 0); return ChangeDisplaySettingsW(ref mode, 0); });

    /// <summary>F15. Ctrl+C would end the program that runs the check, when its console is in front.</summary>
    private const ushort Harmless = 0x7E;

    private static async Task TalkKey(Action<string, bool, string> check)
    {
        var seen = new List<string>(); var touched = 0;
        using var hooks = new Hooks(System.Windows.Threading.Dispatcher.CurrentDispatcher, "f13");
        hooks.Talk += (down, alone) => seen.Add(down ? "down" : alone ? "up" : "dropped");
        hooks.TalkJoined += () => seen.Add("joined");
        hooks.Touched += _ => touched++;
        string Seen() => string.Join(" ", seen);
        async Task Hold(ushort vk, int ms) { Key(vk, false); await Task.Delay(500); for (var t = 500; t < ms; t += 40) { Key(vk, false); await Task.Delay(40); } }
        await Task.Delay(500);

        await Hold(0x7C, 800); Key(0x7C, true); await Task.Delay(200);
        check("holding and letting go", Seen() == "down up", Seen());

        seen.Clear(); await Hold(0x7C, 1000);
        var clock = Stopwatch.StartNew(); var ended = await Until(() => seen.Count > 1, 6000);
        check("a lost release of a hidden key ends the talk", ended && Seen() == "down up", $"{Seen()}, {clock.ElapsedMilliseconds} ms after the last repeat");
        touched = 0; Key(Harmless, false); Key(Harmless, true); await Task.Delay(300);
        check("other keys still stop a request after that", touched == 1, $"{touched} touches");
        Key(0x7C, true); await Task.Delay(100);

        // The keys that Windows sends for right Alt on a layout with AltGr: a left Ctrl before each one, repeats too.
        hooks.SetKey("rightalt"); await Task.Delay(200); seen.Clear();
        void AltGr(bool up) { Key(0xA2, up, 0x1D); Key(0xA5, up, 0x38, true); }
        AltGr(false); await Task.Delay(400); for (var n = 0; n < 10; n++) { AltGr(false); await Task.Delay(40); }
        AltGr(true); await Task.Delay(500);
        check("right Alt works on layouts with AltGr", Seen() == "down up", Seen());
        check("right Alt is up afterwards", (GetAsyncKeyState(0xA5) & 0x8000) == 0 && (GetAsyncKeyState(0xA2) & 0x8000) == 0, $"right Alt {GetAsyncKeyState(0xA5):x}, left Ctrl {GetAsyncKeyState(0xA2):x}");

        hooks.SetKey("rightctrl"); await Task.Delay(200); seen.Clear();
        Key(0xA3, false, 0x1D, true); await Task.Delay(300); Key(Harmless, false); Key(Harmless, true); await Task.Delay(100); Key(0xA3, true, 0x1D, true); await Task.Delay(300);
        check("right Ctrl with another key is a shortcut", Seen() == "down joined dropped", Seen());
        // As after sleep or the lock screen: what was held no longer counts, and the hooks work again.
        seen.Clear(); Key(0xA3, false, 0x1D, true); await Task.Delay(200); hooks.Renew(); await Task.Delay(300); Key(0xA3, true, 0x1D, true); await Task.Delay(200);
        check("coming back from sleep or the lock screen lets go", Seen() == "down dropped", Seen());
        seen.Clear(); Key(0xA3, false, 0x1D, true); await Task.Delay(300); Key(0xA3, true, 0x1D, true); await Task.Delay(200);
        check("and the talk key works again", Seen() == "down up", Seen());
        check("both hooks work", hooks.Problem is null, hooks.Problem ?? "yes");
    }

    private static async Task Mouse(Action<string, bool, string> check, Action<string> note)
    {
        var pressed = new List<string>();
        var window = new Window { Width = 300, Height = 200, Left = 100, Top = 100, Topmost = true, Background = System.Windows.Media.Brushes.White, Title = "Mouse" };
        window.PreviewMouseDown += (_, e) => pressed.Add(e.ChangedButton.ToString());
        window.Show(); window.Activate();
        // Another program's window may lie on top. Find a place where a click reaches this one.
        RECT r = default; PointD at = default; var covers = new List<string>(); var me = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        foreach (var (left, top) in new[] { (100, 100), (600, 100), (20, 450), (650, 450), (350, 280) })
        {
            window.Left = left; window.Top = top; await Task.Delay(300);
            r = Rect(me); at = new PointD((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            var there = GetAncestor(WindowFromPoint(new POINT { X = (int)at.X, Y = (int)at.Y }), GA_ROOT);
            if (there == me) { covers.Clear(); break; }
            covers.Add($"{ClassName(there)} of {Path.GetFileName(ExePath(Pid(there)))} at {left},{top}");
        }
        try
        {
            Input.Click(at); await Task.Delay(300);
            var was = SwapMouseButton(true); await Task.Delay(100);
            Input.Click(at); await Task.Delay(300);
            if (covers.Count > 0) note("NOT TESTED  a click with swapped mouse buttons: covered by " + string.Join(", ", covers));
            else check("a click is a click, also with swapped mouse buttons", !was && string.Join(" ", pressed) == "Left Left", string.Join(" ", pressed));
        }
        finally { SwapMouseButton(false); }

        // Stopped while the owner holds Ctrl: the wheel must neither wait nor turn.
        using var stop = new CancellationTokenSource(200); var clock = Stopwatch.StartNew(); var how = "it went on";
        Key(0xA2, false, 0x1D); await Task.Delay(50);
        var letGo = Task.Run(async () => { await Task.Delay(2500); Key(0xA2, true, 0x1D); });
        try { await Input.Scroll(12, new RectD(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), stop.Token); } catch (OperationCanceledException) { how = "stopped"; }
        var ms = clock.ElapsedMilliseconds; await letGo;
        check("a scroll stops while Ctrl is held", how == "stopped" && ms < 1500, $"{how} after {ms} ms");
        window.Close();
    }
    [DllImport("user32.dll")] private static extern bool SwapMouseButton(bool swap);

    private static async Task Microphone(Action<string, bool, string> check)
    {
        using var mic = new Mic();
        var devices = mic.Devices();
        await Task.Run(() => { for (var n = 0; n < 5; n++) { mic.Begin(); mic.Abort(); } });
        await Task.Delay(500); GC.Collect(); GC.WaitForPendingFinalizers();
        using var me = Process.GetCurrentProcess(); var before = me.HandleCount; var clock = Stopwatch.StartNew(); var opened = 0;
        for (var n = 0; n < 40; n++) { if (mic.Begin()) opened++; mic.Abort(); }
        var took = clock.ElapsedMilliseconds; await Task.Delay(1000); GC.Collect(); GC.WaitForPendingFinalizers(); me.Refresh();
        check("forty takes leave nothing open", me.HandleCount - before < 40, $"{devices.Count} microphones, opened {opened} of 40, {took} ms, handles {before} then {me.HandleCount}");
        check("a take that did not start ends as nothing", opened > 0 || await mic.End() is null, "no microphone");
    }

    private static async Task Bar(Action<string, bool, string> check, Action<string> note)
    {
        var bar = new Overlay();
        void Whole(string what, string words, RECT work, uint dpi)
        {
            bar.Away(false);
            bar.Show(new(words, Asking: true), (work, dpi));
            var p = bar.Parts;
            var free = new TextBlock { Text = words, FontSize = 15, FontFamily = Look.Font, TextWrapping = TextWrapping.Wrap }; free.Measure(new Size(p.Text.Width, double.PositiveInfinity));
            bool In(Rect a, Rect b) => b.Left >= a.Left - 1 && b.Top >= a.Top - 1 && b.Right <= a.Right + 1 && b.Bottom <= a.Bottom + 1;
            string R(Rect r) => $"{r.Left:0},{r.Top:0} {r.Width:0}x{r.Height:0}";
            check(what, In(p.Window, p.Pill) && In(p.Pill, p.Yes) && In(p.Pill, p.No) && (p.Pill.Height >= free.DesiredSize.Height || bar.Scrolls),
                $"window {R(p.Window)}, pill {R(p.Pill)}, Yes {R(p.Yes)}, No {R(p.No)}, the text needs {free.DesiredSize.Height:0}, scrolls {bar.Scrolls}");
        }
        var normal = WorkArea(0);
        var words = "Send this message to Anna Lee? Hello Anna, I am running a little late for the meeting this morning, please start without me.";
        Whole("a question with its buttons fits", words, normal, 96);
        // As narrow as a 1280 pixel screen at 200%, which leaves 640 units.
        Whole("it fits a small screen at high scaling", words, new RECT { Left = normal.Left, Top = normal.Top, Right = normal.Left + 640, Bottom = normal.Top + 380 }, 96);
        Whole("a long command shows to its end", "Type this here? " + string.Concat(Enumerable.Repeat("echo one harmless looking part of a command && ", 16)) + "the end", normal, 96);
        Whole("a very long one can be scrolled", "Type this here? " + string.Concat(Enumerable.Repeat("echo one harmless looking part of a command && ", 120)) + "the end", normal, 96);

        bar.Away(false); bar.Show(new("Working", Running: true)); await Task.Delay(300);
        var mode = new DEVMODE { Size = (ushort)Marshal.SizeOf<DEVMODE>() }; var modes = new List<DEVMODE>();
        for (var n = 0; EnumDisplaySettingsW(null, n, ref mode); n++) modes.Add(mode);
        var now = new DEVMODE { Size = mode.Size }; EnumDisplaySettingsW(null, -1, ref now);
        var other = modes.Where(m => m.Height != now.Height && m.Height >= 600 && m.Bits == now.Bits).OrderBy(m => m.Height).FirstOrDefault();
        note($"screen {now.Width}x{now.Height}, other sizes: {string.Join(" ", modes.Select(m => $"{m.Width}x{m.Height}").Distinct())}");
        if (other.Height == 0) note("NOT TESTED  a screen that changes size: this one has only one");
        else
        {
            other.Fields = 0x80000 | 0x100000;
            var changed = await Resize(other); await Task.Delay(1500);
            var work = WorkArea(0); var at = Rect(new System.Windows.Interop.WindowInteropHelper(bar).Handle);
            check("the bar follows when the screen changes", changed == 0 && at.Bottom == work.Bottom && at.Right - at.Left == work.Right - work.Left, $"changed to {other.Width}x{other.Height} ({changed}), work area ends at {work.Bottom}, bar at {at.Bottom}");
            await Resize(null); await Task.Delay(1500);
        }

        var me = GetCurrentProcess(); var (gdi, user) = (GetGuiResources(me, 0), GetGuiResources(me, 1));
        for (var n = 0; n < 60; n++) { bar.Show(new("Step " + n, Asking: n % 2 == 0)); await Task.Delay(5); bar.Away(false); }
        await Task.Delay(300);
        var (gdiNow, userNow) = (GetGuiResources(me, 0), GetGuiResources(me, 1));
        check("showing the bar sixty times leaks nothing", gdiNow <= gdi + 10 && userNow <= user + 10, $"GDI {gdi} then {gdiNow}, USER {user} then {userNow}");
        bar.Close();
    }
    /// <summary>
    /// The tray and its menu have a thread of their own. While they listened to .NET's system events on the UI thread, a screen change could
    /// leave that thread asleep with work in its queue.
    /// </summary>
    private static async Task TrayMenu(Controller app, Action<string, bool, string> check)
    {
        if (app.TheTray is not { } tray) { check("the tray icon is there", false, "no tray"); return; }
        Task<string> First() => tray.WithMenu(m => m.Items[0].Text ?? "");
        async Task<bool> Click(string item, Func<bool> worked)
        {
            await tray.WithMenu(m => { m.Items.Cast<System.Windows.Forms.ToolStripItem>().Single(i => i.Text == item).PerformClick(); return true; });
            return await Until(worked, 3000);
        }
        T? Open<T>() where T : Window => Application.Current.Windows.OfType<T>().FirstOrDefault(w => w.IsVisible);

        var settings = Path.Combine(Folders.Local, "settings.json"); var kept = File.Exists(settings) ? File.ReadAllBytes(settings) : null; var key = app.Settings.TalkKey;
        var before = await First(); app.SetTalkKey("f13"); var after = await First(); app.SetTalkKey(key);
        if (kept is null) File.Delete(settings); else File.WriteAllBytes(settings, kept);
        check("the tray menu shows the talk key of now", before.Contains(Desktop.Talk(key).Name) && after.Contains(Desktop.Talk("f13").Name) && before != after, $"\"{before}\", then \"{after}\"");

        var (window, box) = (await Click("Settings", () => Open<SettingsWindow>() is not null), await Click("Type a request", () => Open<AskBox>() is not null));
        Open<SettingsWindow>()?.Close(); Open<AskBox>()?.Hide();
        check("the tray menu opens the settings and the request box", window && box, $"settings {window}, box {box}");

        var listeners = Listeners(); var here = listeners.Where(l => l.EndsWith(nameof(System.Windows.Threading.DispatcherSynchronizationContext))).ToList();
        check("nothing on the UI thread listens to .NET's system events", listeners.Count > 0 && here.Count == 0, $"{listeners.Count} listen, here: {(here.Count == 0 ? "none" : string.Join(", ", here))}");
    }

    /// <summary>Who listens to .NET's system events, and how each is called. .NET has no public way to ask.</summary>
    private static List<string> Listeners()
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;
        object? Of(object o, string name) => o.GetType().GetField(name, any)?.GetValue(o);
        var found = new List<string>();
        if (typeof(Microsoft.Win32.SystemEvents).GetField("s_handlers", any)?.GetValue(null) is System.Collections.IDictionary all)
            foreach (System.Collections.DictionaryEntry kind in all)
                foreach (var one in (System.Collections.IEnumerable)kind.Value!)
                    found.Add($"{(Of(one, "_delegate") as Delegate)?.Method.DeclaringType?.Name} on {Of(one, "_syncContext")?.GetType().Name}");
        return found;
    }

    /// <summary>The whole app, with its tray icon and the bar up: does it go on when the screen changes?</summary>
    private static async Task ScreenChanges(Action<string, bool, string> check, Action<string> note)
    {
        var (ui, id) = (System.Windows.Threading.Dispatcher.CurrentDispatcher, GetCurrentThreadId());
        var app = new Controller(ui) { Quiet = true }; app.Start(); await Task.Delay(2000);
        await TrayMenu(app, check);
        const int changes = 12; var (asleep, refused) = (0, 0);
        try
        {
            for (var n = 0; n < changes; n++)
            {
                app.Tell("The screen changes now, and this stays readable.", false);
                if (await Resize(n % 2 == 0 ? new DEVMODE { Size = (ushort)Marshal.SizeOf<DEVMODE>(), Fields = 0x80000 | 0x100000, Width = 800, Height = 600 } : null) != 0) refused++;
                var answers = Task.Run(() =>
                {
                    Thread.Sleep(600);
                    using var done = new ManualResetEventSlim(); ui.BeginInvoke(done.Set);
                    if (done.Wait(4000)) return true;
                    PostThreadMessageW(id, 0, 0, 0); return false;
                });
                if (!await answers) asleep++;
            }
        }
        finally { await Resize(null); app.Dispose(); }
        if (refused == changes) note("NOT TESTED  the app while the screen changes: Windows refused every change");
        else check("the whole app goes on when the screen changes", asleep == 0, $"asleep after {asleep} of {changes - refused} changes");
    }

    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();

    private static async Task TwoCopies(Action<string, bool, string> check)
    {
        const string name = "Murmur.Check"; var asked = 0;
        // Each stands for a program of its own, so each needs its own thread.
        var quit = new ManualResetEventSlim(); var up = new ManualResetEventSlim(); var firstRuns = false;
        var first = new Thread(() =>
        {
            using var one = OnlyOne.Become(name); firstRuns = one is not null; one?.Listen(() => Interlocked.Increment(ref asked)); up.Set();
            quit.Wait(); one?.Quitting(); Thread.Sleep(1500);   // quitting takes a moment
        }) { IsBackground = true };
        first.Start(); up.Wait(5000);
        async Task<(bool Runs, long Ms)> Another() { var c = Stopwatch.StartNew(); var runs = false; var t = new Thread(() => { using var o = OnlyOne.Become(name); runs = o is not null; }) { IsBackground = true }; t.Start(); await Until(() => !t.IsAlive, 12_000); return (runs, c.ElapsedMilliseconds); }
        var second = await Another(); await Until(() => asked > 0, 1000);
        check("a second Murmur only opens the settings of the first", firstRuns && !second.Runs && asked == 1, $"first runs {firstRuns}, second runs {second.Runs} after {second.Ms} ms, settings asked {asked} times");
        quit.Set(); await Task.Delay(300);
        var third = await Another();
        check("one started right after Quit runs", third.Runs, $"runs {third.Runs} after {third.Ms} ms");
    }

    private static async Task Yes(Action<string, bool, string> check, Action<string> note)
    {
        var answers = new List<bool>(); var bar = new Overlay(); bar.Answered += answers.Add;
        bar.Show(new("Press Return?", Asking: true)); await Task.Delay(100);
        Point Middle(Rect r) => ((System.Windows.Media.Visual)bar.Content).PointToScreen(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));
        var (yes, no) = (Middle(bar.Parts.Yes), Middle(bar.Parts.No));
        if (Pid(GetAncestor(WindowFromPoint(new POINT { X = (int)yes.X, Y = (int)yes.Y }), GA_ROOT)) != Environment.ProcessId) { note("NOT TESTED  the Yes button: something covers the bar"); bar.Close(); return; }
        async Task<string> After(int ms, Point at, int count = 1)
        {
            bar.Away(false); await Task.Delay(100); answers.Clear(); bar.Show(new("Press Return?", Asking: true));
            await Task.Delay(ms); Input.Click(new PointD(at.X, at.Y), count); await Task.Delay(700);
            return string.Join(" ", answers);
        }
        var (soon, twice, later, stop) = (await After(100, yes), await After(100, yes, 2), await After(650, yes), await After(60, no));
        check("Yes counts only after half a second, No at once", soon == "" && twice == "" && later == "True" && stop == "False", $"Yes at once: \"{soon}\", twice: \"{twice}\", later: \"{later}\", No at once: \"{stop}\"");
        bar.Close();
    }

    /// <summary>What was in focus can be gone when it is compared, as in File Explorer after Return opens a folder.</summary>
    private static async Task Gone(Action<string, bool, string> check)
    {
        using var automation = new FlaUI.UIA3.UIA3Automation();
        var (stays, goes) = (new TextBox { Text = "stays" }, new TextBox { Text = "goes" }); var panel = new StackPanel { Children = { stays, goes } };
        var window = new Window { Width = 300, Height = 200, Title = "Gone", Content = panel }; window.Show(); await Task.Delay(300);
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var fields = await Task.Run(() => automation.FromHandle(hwnd).FindAllChildren(c => c.ByControlType(FlaUI.Core.Definitions.ControlType.Edit)));
        if (fields.Length != 2) { check("a control that is gone", false, $"{fields.Length} fields"); window.Close(); return; }
        var (itself, other) = await Task.Run(() => (Screen.Same(fields[1], fields[1]), Screen.Same(fields[0], fields[1])));
        panel.Children.Remove(goes); goes = null; await Task.Delay(100); GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(300);
        var raw = await Task.Run(() => { try { return fields[0].Equals(fields[1]).ToString(); } catch (Exception e) { return $"{e.GetType().Name} {e.HResult:x}"; } });
        var same = await Task.Run(() => Screen.Same(fields[0], fields[1]));
        check("comparing with a control that is gone does not fail", itself == true && other == false && same != true, $"itself {itself}, another {other}, a gone one {(same is null ? "cannot tell" : same.ToString())}, Windows itself says {raw}");
        window.Close();
    }

    private static async Task SpeechFiles(Action<string, bool, string> check)
    {
        // Never on a PC that has speech set up.
        if (Directory.Exists(SpeechSetup.ModelsFolder)) return;
        try
        {
            var m = SpeechModels.Parakeet;
            Directory.CreateDirectory(Path.GetDirectoryName(SpeechSetup.PathOf(m, "x"))!);
            foreach (var f in m.Earlier[0].Files) File.WriteAllBytes(SpeechSetup.PathOf(m, f), new byte[100_000]);
            File.WriteAllText(SpeechSetup.PathOf(m, SpeechModels.Marker), m.Earlier[0].Mark);
            var ready = SpeechSetup.Ready; using var speech = new Speech(); string said;
            try { said = "\"" + await speech.Transcribe(new float[16000], CancellationToken.None) + "\""; } catch (Exception e) { said = $"{e.GetType().Name}: {e.Message}"; }
            check("a damaged speech model is noticed", ready && !SpeechSetup.Ready && said.StartsWith("Halt"), $"ready before {ready}, after {SpeechSetup.Ready}, {said}");
        }
        finally { Directory.Delete(SpeechSetup.ModelsFolder, true); }
    }
}
