using System.Diagnostics;
using System.IO;
using System.Windows.Threading;

namespace Murmur.App;

/// <summary>Throwaway: finds out where the screen change stops.</summary>
internal static class Hunt
{
    public static readonly string Mode = Environment.GetEnvironmentVariable("HUNT_MODE") ?? "";
    private static readonly int Cycles = int.TryParse(Environment.GetEnvironmentVariable("HUNT_CYCLES"), out var n) ? n : 1;
    private static readonly string FilePath = Environment.GetEnvironmentVariable("HUNT_FILE") ?? "hunt.txt";
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly object Gate = new();
    private static volatile bool changing;
    public static void Line(string s) { if (s.StartsWith("before")) changing = true; if (s.StartsWith("waited back")) changing = false; last = Clock.ElapsedMilliseconds; lock (Gate) File.AppendAllText(FilePath, $"{Clock.ElapsedMilliseconds,7} t{Environment.CurrentManagedThreadId} {s}\n"); }

    private static bool Has(string part) => Mode.Contains(part);
    private static long last;
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)] private static extern nint SendMessageTimeoutW(nint h, uint m, nint w, nint l, uint flags, uint ms, out nint result);
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessageW(nint h, uint m, nint w, nint l);
    public static nint Bar;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint h);
    private static readonly Queue<string> Ring = new();
    public static void Saw(string how, int msg) { lock (Ring) { Ring.Enqueue($"{Clock.ElapsedMilliseconds}{how}{msg:x}"); if (Ring.Count > 40) Ring.Dequeue(); } }

    /// <summary>Says when the check has written nothing for a long time, then asks whether messages still arrive. With "beat" it also posts to the UI thread.</summary>
    public static void Watch(Dispatcher ui)
    {
        new Thread(() =>
        {
            var said = false;
            while (true)
            {
                if (Has("beat")) ui.BeginInvoke(DispatcherPriority.Send, () => { });
                Thread.Sleep(500);
                if (said || !changing || Clock.ElapsedMilliseconds - Interlocked.Read(ref last) < 4000) continue;
                said = true;
                object? F(string n) => typeof(Dispatcher).GetField(n, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(ui);
                Line($"posted type {F("_postedProcessingType")}, disabled {F("_disableProcessingCount")}, waiting work {F("_hooks") is not null}, frames {F("_frameDepth")}, hung {IsHungAppWindow(Bar)}");
                lock (Ring) Line("last messages: " + string.Join(" ", Ring));
                var sent = SendMessageTimeoutW(Bar, 0x8001, 0, 0, 2, 2000, out _); Line($"sent message arrives: {sent}");
                var posted = PostMessageW(Bar, 0x8002, 0, 0); Thread.Sleep(1000); Line($"posted {posted}");
                var op = ui.BeginInvoke(DispatcherPriority.Send, () => Line("dispatcher work ran")); Thread.Sleep(1000); Line($"STALL dispatcher work: {op.Status}");
            }
        }) { IsBackground = true }.Start();
    }

    /// <summary>Who listens to Windows' events through .NET, and on which thread each is told.</summary>
    public static void Listeners(string when)
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public;
        var type = typeof(Microsoft.Win32.SystemEvents); var names = type.GetFields(any).Where(f => f.Name.StartsWith("s_on")).ToDictionary(f => f.GetValue(null)!, f => f.Name);
        if (type.GetField("s_handlers", any)?.GetValue(null) is not System.Collections.IDictionary all) { Line($"listeners {when}: none"); return; }
        foreach (System.Collections.DictionaryEntry e in all)
            foreach (var i in (System.Collections.IEnumerable)e.Value!)
            {
                var d = (Delegate)i.GetType().GetField("_delegate", any)!.GetValue(i)!;
                Line($"listeners {when}: {names.GetValueOrDefault(e.Key)} {d.Method.DeclaringType?.Name}.{d.Method.Name} on {i.GetType().GetField("_syncContext", any)?.GetValue(i)?.GetType().Name}");
            }
    }

    private static Tray? tray;
    public static async Task<int> Run(string folder)
    {
        Watch(Dispatcher.CurrentDispatcher);
        System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage += (ref System.Windows.Interop.MSG m, ref bool _) => Saw("p", m.message);
        Line($"start {Mode}, {Cycles} cycles");
        if (Has("screen")) Line($"screens {System.Windows.Forms.Screen.AllScreens.Length}");
        if (Has("tray"))
        {
            tray = new Tray(new Controller(Dispatcher.CurrentDispatcher)); await Task.Delay(300); Listeners("tray made");
            var icon = (System.Windows.Forms.NotifyIcon)typeof(Tray).GetField("icon", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(tray)!;
            if (Has("opened")) { icon.ContextMenuStrip!.Show(300, 300); await Task.Delay(500); icon.ContextMenuStrip.Close(); await Task.Delay(300); Listeners("menu opened"); }
        }
        if (Has("event-ui")) Microsoft.Win32.SystemEvents.DisplaySettingsChanging += (_, _) => { };
        if (Has("event-none")) await Task.Run(() => Microsoft.Win32.SystemEvents.DisplaySettingsChanging += (_, _) => { });
        await DeviceCheck.Some(Mode);
        var bad = Has("full") ? await DeviceCheck.Run(folder) : await DeviceCheck.Changes(Cycles, !Has("nobar"));
        changing = false; Line("DONE");
        return bad;
    }
}
