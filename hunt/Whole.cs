using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
namespace Murmur.App;

/// <summary>Throwaway: changes the screen under the whole running Murmur and sees whether its threads go on.</summary>
internal static class Whole
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public ushort Spec, Driver, Size, Extra; public uint Fields; public int X, Y; public uint Orientation, Fixed;
        public short Color, Duplex, YResolution, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public ushort LogPixels; public uint Bits, Width, Height, Flags, Frequency, a, b, c, d, e, f, g, h;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsW(ref DEVMODE settings, uint flags);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsW")] private static extern int DisplayBack(nint none, uint flags);
    private static readonly string Out = Environment.GetEnvironmentVariable("HUNT_FILE") ?? "whole.txt";
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static void Line(string s) => File.AppendAllText(Out, $"{Clock.ElapsedMilliseconds,6} {s}\n");
    private static object? Field(object o, string n) => o.GetType().GetField(n, Any)?.GetValue(o);

    public static void Start(Dispatcher ui, Controller app)
    {
        var id = Native.GetCurrentThreadId();
        new Thread(() => { try { Go(ui, app, id); } catch (Exception e) { Line("ERROR " + e); } Environment.Exit(0); }) { IsBackground = true }.Start();
    }

    private static readonly string By = Environment.GetEnvironmentVariable("HUNT_BY") ?? "thread";
    [DllImport("user32.dll")] private static extern bool SetSysColors(int count, int[] which, uint[] colours);
    [DllImport("user32.dll")] private static extern uint GetSysColor(int which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessageTimeoutW(nint h, uint m, nint w, string? l, uint flags, uint ms, out nint result);
    [StructLayout(LayoutKind.Sequential)] private struct TIME { public ushort a, b, c, d, e, f, g, h; }
    [DllImport("kernel32.dll")] private static extern void GetSystemTime(out TIME t);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetSystemTime(ref TIME t);
    /// <summary>One thing an owner causes, done by this other process. 0 when Windows took it.</summary>
    public static int Event(string what)
    {
        nint all = 0xFFFF;
        bool Say(uint m, nint w, string? l) => SendMessageTimeoutW(all, m, w, l, 2, 5000, out _) != 0;
        switch (what)
        {
            case "colour": return SetSysColors(1, [1], [GetSysColor(1)]) ? 0 : 1;
            case "theme": return Say(0x1A, 0, "ImmersiveColorSet") & Say(0x31A, 0, null) ? 0 : 1;
            case "time": GetSystemTime(out var t); return SetSystemTime(ref t) ? 0 : 1;
            case "power": return Say(0x218, 0x12, null) & Say(0x218, 0x7, null) ? 0 : 1;   // only told so, not a real sleep
            default: return Change(what == "small");
        }
    }

    public static int Change(bool small)
    {
        var other = new DEVMODE { Size = (ushort)Marshal.SizeOf<DEVMODE>(), Fields = 0x80000 | 0x100000, Width = 800, Height = 600 };
        return small ? ChangeDisplaySettingsW(ref other, 0) : DisplayBack(0, 0);
    }

    private static bool Runs(Action<Action> post) { using var done = new ManualResetEventSlim(); post(done.Set); return done.Wait(4000); }

    private static void Go(Dispatcher ui, Controller app, uint id)
    {
        for (var n = 0; n < 60 && app.Setups.Count < 3; n++) Thread.Sleep(100);
        Thread.Sleep(500);
        var tray = Field(app, "tray")!;
        if (Environment.GetEnvironmentVariable("HUNT_MENU") == "opened")
        {
            var show = tray.GetType().GetMethod("ShowMenu", Any);
            if (show is not null) show.Invoke(tray, [400]);
            else ui.BeginInvoke(async () => { var m = ((System.Windows.Forms.NotifyIcon)Field(tray, "icon")!).ContextMenuStrip!; m.Show(300, 300); await Task.Delay(400); m.Close(); });
            Thread.Sleep(900);
        }
        var type = typeof(Microsoft.Win32.SystemEvents); var names = type.GetFields(Any).Where(f => f.Name.StartsWith("s_on")).ToDictionary(f => f.GetValue(null)!, f => f.Name);
        if (type.GetField("s_handlers", Any)?.GetValue(null) is IDictionary all)
            foreach (DictionaryEntry e in all) foreach (var i in (IEnumerable)e.Value!)
                Line($"LISTENS {names.GetValueOrDefault(e.Key)} {((Delegate)Field(i, "_delegate")!).Method.DeclaringType?.Name} on {Field(i, "_syncContext")?.GetType().Name}");
        var own = Field(tray, "own") as SynchronizationContext;
        ui.BeginInvoke(() => app.Tell("Working on it. This is only a check, and it takes a moment.", false)); Thread.Sleep(400);
        if (By == "events")
        {
            foreach (var what in new[] { "colour", "theme", "time", "power", "screen" })
            {
                var (took, stalls) = (0, 0);
                for (var n = 0; n < 30; n++)
                {
                    using (var p = Process.Start(Environment.ProcessPath!, ["--change", what != "screen" ? what : n % 2 == 0 ? "small" : "back"])!) { p.WaitForExit(); if (p.ExitCode == 0) took++; }
                    Thread.Sleep(400);
                    if (!Runs(a => ui.BeginInvoke(a))) { stalls++; Native.PostThreadMessageW(id, 0, 0, 0); Runs(a => ui.BeginInvoke(a)); }
                }
                Line($"EVENT {what} took {took} of 30, stalls {stalls}");
            }
            Line("DONE"); return;
        }
        for (var n = 0; n < 2; n++)
        {
            var small = n == 0; var got = -99;
            if (By == "ui") { using var made = new ManualResetEventSlim(); ui.BeginInvoke(() => { got = Change(small); made.Set(); }); made.Wait(5000); }
            else if (By == "process") { using var p = Process.Start(Environment.ProcessPath!, ["--change", small ? "small" : "back"])!; p.WaitForExit(); got = p.ExitCode; }
            else got = Change(small);
            Line($"CHANGE {got}"); Thread.Sleep(1500);
            if (!Runs(a => ui.BeginInvoke(a))) { Line("STALL ui"); Native.PostThreadMessageW(id, 0, 0, 0); Line(Runs(a => ui.BeginInvoke(a)) ? "woke by an empty message" : "DEAD ui"); }
            if (own is not null && !Runs(a => own.Post(_ => a(), null))) { Line("STALL tray"); Native.PostThreadMessageW((uint)(int)(Field(tray, "id") ?? 0), 0, 0, 0); }
        }
        Line("DONE");
    }
}
