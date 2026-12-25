using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
namespace Murmur.App;

/// <summary>Throwaway: how often does a change made by another thread put the UI thread to sleep?</summary>
internal static class Rare
{
    public static Func<bool, int> Resize = _ => -1;
    public static async Task<int> Run(string mode, int seconds)
    {
        var (ui, id) = (Dispatcher.CurrentDispatcher, Native.GetCurrentThreadId());
        void Line(string s) => File.AppendAllText("rare.txt", s + "\n");
        if (mode == "listen") _ = System.Windows.Forms.Screen.AllScreens.Length;
        IDisposable? tray = null;
        if (mode == "ownthread")
        {
            var up = new ManualResetEventSlim();
            new Thread(() =>
            {
                var menu = new System.Windows.Forms.ContextMenuStrip(); menu.Items.Add("x"); _ = System.Windows.Forms.Screen.AllScreens.Length;
                var icon = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, ContextMenuStrip = menu, Visible = true };
                up.Set(); System.Windows.Forms.Application.Run(); GC.KeepAlive(icon);
            }) { IsBackground = true }.Start();
            up.Wait(5000);
        }
        if (mode == "tray") tray = new Tray(new Controller(ui));
        var bar = new Overlay(); bar.Show(new("Working", Running: true)); await Task.Delay(300);
        var (changes, asleep, refused) = (0, 0, 0);
        await Task.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if (Resize(changes % 2 == 0) != 0) refused++;
                changes++; Thread.Sleep(350);
                using var done = new ManualResetEventSlim(); ui.BeginInvoke(done.Set);
                if (!done.Wait(4000)) { asleep++; Line($"asleep at change {changes}"); Native.PostThreadMessageW(id, 0, 0, 0); done.Wait(5000); }
            }
            Resize(false);
        });
        tray?.Dispose(); bar.Close();
        Line($"SUM changes {changes} asleep {asleep} refused {refused}");
        return 0;
    }
}
