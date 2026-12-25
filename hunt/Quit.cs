using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
namespace Murmur.App;

/// <summary>Throwaway: quitting from the tray menu, and a tray thread that fails.</summary>
internal static class Whole
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Instance;
    private static void Line(string s) => File.AppendAllText(Environment.GetEnvironmentVariable("HUNT_FILE")!, s + "\n");
    private static object? Field(object o, string n) => o.GetType().GetField(n, Any)?.GetValue(o);
    public static void Start(Dispatcher ui, Controller app) => _ = Task.Run(async () => { try { await Go(ui, app); } catch (Exception e) { Line("ERROR " + e); } });
    private static bool Answers(Dispatcher ui) { using var done = new ManualResetEventSlim(); ui.BeginInvoke(done.Set); return done.Wait(3000); }
    private static async Task Go(Dispatcher ui, Controller app)
    {
        for (var n = 0; n < 100 && app.TheTray is null; n++) await Task.Delay(50);
        var tray = app.TheTray!; var count = await tray.WithMenu(m => m.Items.Count);
        var thread = (Thread)Field(tray, "thread")!; var own = (SynchronizationContext)Field(tray, "own")!;
        Line($"UP menu {count} items, answers {Answers(ui)}");
        switch (Environment.GetEnvironmentVariable("HUNT_BY"))
        {
            case "quit":
                Application.Current.Dispatcher.Invoke(() => Application.Current.Exit += (_, _) => { });
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Line($"EXIT tray thread ended {!thread.IsAlive}, icon there {Field(Field(tray, "icon")!, "_added") ?? "cannot tell"}");
                Line($"BEFORE icon registered: {Field(Field(tray, "icon")!, "_added") ?? "cannot tell"}"); Line("QUIT");
                await tray.WithMenu(m => { m.Items.Cast<Forms.ToolStripItem>().Single(i => i.Text == "Quit Murmur").PerformClick(); return true; });
                return;
            case "crash":
                own.Post(_ => throw new InvalidOperationException("on purpose"), null); await Task.Delay(500);
                Line($"ERRORED app answers {Answers(ui)}, menu {await tray.WithMenu(m => m.Items.Count)} items");
                own.Post(_ => Forms.Application.ExitThread(), null); await Task.Delay(700);
                Line($"DEAD tray thread {!thread.IsAlive}, app answers {Answers(ui)}");
                Line("QUIT"); _ = ui.BeginInvoke(Application.Current.Shutdown);
                return;
        }
    }
}
