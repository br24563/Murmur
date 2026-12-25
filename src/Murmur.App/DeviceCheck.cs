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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadKeyboardLayoutW(string id, uint flags);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern nint ActivateKeyboardLayout(nint layout, uint flags);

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
        void Note(string line) { log.Add(line); File.WriteAllLines(Path.Combine(folder, "devices.txt"), log); }
        void Check(string what, bool ok, string detail) { if (!ok) failed++; Note($"{(ok ? "PASS" : "FAIL")}  {what}: {detail}"); }
        async Task Part(string name, Func<Task> run) { try { await run(); } catch (Exception e) { Check(name, false, e.ToString()); } }
        Note($"{Environment.OSVersion.VersionString}, {RuntimeInformation.ProcessArchitecture}, {System.Windows.Forms.Screen.AllScreens.Length} screen(s)");

        await Part("sizes", () =>
        {
            int S<T>() where T : struct => Marshal.SizeOf<T>();
            var sizes = $"{S<INPUT>()} {S<MSG>()} {S<KBDLLHOOKSTRUCT>()} {S<MSLLHOOKSTRUCT>()} {S<MONITORINFO>()} {S<LASTINPUTINFO>()}";
            Check("Windows structures have the right size", sizes == "40 48 24 32 40 8", sizes);
            return Task.CompletedTask;
        });
        await Part("talk key", () => TalkKey(Check));
        await Part("microphone", () => Microphone(Check));
        await Part("the bar", () => Bar(Check, Note));
        await Part("speech files", () => SpeechFiles(Check));
        await Part("two copies", () => TwoCopies(Check));
        foreach (var k in new ushort[] { 0x7C, 0xA3, 0xA5, 0xA2 }) Key(k, true);
        if (File.Exists(AppLog.FilePath)) { Note("---- log"); foreach (var l in File.ReadLines(AppLog.FilePath).Where(l => l.Length > 0 && char.IsDigit(l[0])).TakeLast(40)) Note(l.Length > 300 ? l[..300] : l); }
        Note($"{failed} failed");
        return failed;
    }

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
        touched = 0; Key(0x7B, false); Key(0x7B, true); await Task.Delay(300);
        check("other keys still stop a request after that", touched == 1, $"{touched} touches");
        Key(0x7C, true); await Task.Delay(100);

        // Right Alt on the German layout: Windows itself sends a left Ctrl before each right Alt, repeats too. A second hook writes down what comes.
        var front = new Window { Width = 300, Height = 200, Title = "Keys" }; front.Show(); front.Activate();
        var before = GetKeyboardLayout(0); var german = LoadKeyboardLayoutW("00000407", 1);
        var raw = new List<string>();
        HookProc spy = (code, w, l) => { var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(l); if (k.dwExtraInfo != Input.Tag) raw.Add($"{k.vkCode:x}/{k.scanCode:x}"); return CallNextHookEx(0, code, w, l); };
        hooks.SetKey("rightalt"); await Task.Delay(300); seen.Clear();
        var hook = SetWindowsHookExW(WH_KEYBOARD_LL, spy, GetModuleHandleW(null), 0);
        // By scan code alone, as a keyboard does: then Windows asks the layout what the key means.
        void Scan(bool up) => SendInput(1, [new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = 0x38, dwFlags = 0x8 | KEYEVENTF_EXTENDEDKEY | (up ? KEYEVENTF_KEYUP : 0) } } }], Marshal.SizeOf<INPUT>());
        Scan(false); await Task.Delay(400); for (var n = 0; n < 10; n++) { Scan(false); await Task.Delay(40); }
        Scan(true); await Task.Delay(500);
        UnhookWindowsHookEx(hook); GC.KeepAlive(spy);
        check("Windows sends its own left Ctrl with right Alt", raw.Contains("a2/21d"), $"layout {german:x}, keys {string.Join(" ", raw.Distinct())}");
        check("right Alt works on layouts with AltGr", Seen() == "down up", Seen());
        ActivateKeyboardLayout(before, 0); front.Close();
        check("right Alt is up afterwards", (GetAsyncKeyState(0xA5) & 0x8000) == 0 && (GetAsyncKeyState(0xA2) & 0x8000) == 0, $"right Alt {GetAsyncKeyState(0xA5):x}, left Ctrl {GetAsyncKeyState(0xA2):x}");

        hooks.SetKey("rightctrl"); await Task.Delay(200); seen.Clear();
        Key(0xA3, false, 0x1D, true); await Task.Delay(300); Key(0x43, false); Key(0x43, true); await Task.Delay(100); Key(0xA3, true, 0x1D, true); await Task.Delay(300);
        check("right Ctrl with another key is a shortcut", Seen() == "down joined dropped", Seen());
        // As after sleep or the lock screen: what was held no longer counts, and the hooks work again.
        seen.Clear(); Key(0xA3, false, 0x1D, true); await Task.Delay(200); hooks.Renew(); await Task.Delay(300); Key(0xA3, true, 0x1D, true); await Task.Delay(200);
        check("coming back from sleep or the lock screen lets go", Seen() == "down dropped", Seen());
        seen.Clear(); Key(0xA3, false, 0x1D, true); await Task.Delay(300); Key(0xA3, true, 0x1D, true); await Task.Delay(200);
        check("and the talk key works again", Seen() == "down up", Seen());
        check("both hooks work", hooks.Problem is null, hooks.Problem ?? "yes");
    }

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
        if (other.Height == 0 || Environment.GetEnvironmentVariable("MURMUR_CHECK_SCREEN") != "1") note("NOT TESTED  a screen that changes size: not asked for, or it has only one size");
        else
        {
            other.Fields = 0x80000 | 0x100000;
            var changed = ChangeDisplaySettingsW(ref other, 0); await Task.Delay(1500);
            var work = WorkArea(0); var at = Rect(new System.Windows.Interop.WindowInteropHelper(bar).Handle);
            check("the bar follows when the screen changes", changed == 0 && at.Bottom == work.Bottom && at.Right - at.Left == work.Right - work.Left, $"changed to {other.Width}x{other.Height} ({changed}), work area ends at {work.Bottom}, bar at {at.Bottom}");
            DisplayBack(0, 0); await Task.Delay(1500);
        }

        var me = GetCurrentProcess(); var (gdi, user) = (GetGuiResources(me, 0), GetGuiResources(me, 1));
        for (var n = 0; n < 60; n++) { bar.Show(new("Step " + n, Asking: n % 2 == 0)); await Task.Delay(5); bar.Away(false); }
        await Task.Delay(300);
        var (gdiNow, userNow) = (GetGuiResources(me, 0), GetGuiResources(me, 1));
        check("showing the bar sixty times leaks nothing", gdiNow <= gdi + 10 && userNow <= user + 10, $"GDI {gdi} then {gdiNow}, USER {user} then {userNow}");
        bar.Close();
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

    private static async Task SpeechFiles(Action<string, bool, string> check)
    {
        // Never on a PC that has speech set up.
        if (Directory.Exists(SpeechSetup.ModelsFolder)) return;
        try
        {
            var m = SpeechModels.Parakeet;
            Directory.CreateDirectory(Path.GetDirectoryName(SpeechSetup.PathOf(m, "x"))!);
            foreach (var f in m.Files) File.WriteAllBytes(SpeechSetup.PathOf(m, f), new byte[100_000]);
            File.WriteAllText(SpeechSetup.PathOf(m, SpeechModels.Marker), m.Sha256);
            var ready = SpeechSetup.Ready; using var speech = new Speech(); string said;
            try { said = "\"" + await speech.Transcribe(new float[16000], CancellationToken.None) + "\""; } catch (Exception e) { said = $"{e.GetType().Name}: {e.Message}"; }
            check("a damaged speech model is noticed", ready && !SpeechSetup.Ready && said.StartsWith("Halt"), $"ready before {ready}, after {SpeechSetup.Ready}, {said}");
        }
        finally { Directory.Delete(SpeechSetup.ModelsFolder, true); }
    }
}
