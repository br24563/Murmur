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
    public static void Line(string s) { lock (Gate) File.AppendAllText(FilePath, $"{Clock.ElapsedMilliseconds,7} t{Environment.CurrentManagedThreadId} {s}\n"); }

    /// <summary>Says when the UI thread has not answered for 6 seconds, and when it does again.</summary>
    public static void Watch(Dispatcher ui)
    {
        long beat = Clock.ElapsedMilliseconds; var stalled = false;
        new Thread(() =>
        {
            while (true)
            {
                ui.BeginInvoke(DispatcherPriority.Send, () => Interlocked.Exchange(ref beat, Clock.ElapsedMilliseconds));
                Thread.Sleep(500);
                var old = Clock.ElapsedMilliseconds - Interlocked.Read(ref beat);
                if (old > 6000 && !stalled) { stalled = true; Line($"STALL the UI thread has not answered for {old} ms"); }
                if (old < 2000 && stalled) { stalled = false; Line("RECOVERED"); }
            }
        }) { IsBackground = true }.Start();
    }

    public static async Task<int> Run(string folder)
    {
        Watch(Dispatcher.CurrentDispatcher);
        Line($"start {Mode}, {Cycles} cycles");
        var bad = Mode == "full" ? await DeviceCheck.Run(folder) : await DeviceCheck.Changes(Cycles, Mode != "nobar");
        Line("DONE");
        return bad;
    }
}
