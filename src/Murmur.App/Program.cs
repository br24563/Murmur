using System.Runtime.InteropServices;
using System.Windows;
using static Murmur.App.Native;

namespace Murmur.App;

internal static class Program
{
    private const string Name = "Local\\Murmur.OnlyOne", ShowName = "Local\\Murmur.ShowSettings";
    private static Controller? running;

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) AppLog.Error("crash", x); running?.RemoveTray(); };
        TaskScheduler.UnobservedTaskException += (_, e) => { AppLog.Error("task", e.Exception); e.SetObserved(); };
        var check = Array.IndexOf(args, "--check");

        using var only = new Mutex(true, Name, out var first);
        if (!first)
        {
            // Murmur runs already. Started again, it opens the settings of the running one.
            AllowSetForegroundWindow(ASFW_ANY);
            if (EventWaitHandle.TryOpenExisting(ShowName, out var show)) using (show) show.Set();
            return 0;
        }
        AppLog.Info("start", $"Murmur {typeof(Program).Assembly.GetName().Version} on {Environment.OSVersion.VersionString}, {RuntimeInformation.ProcessArchitecture}");
        ClaudeSession.Diagnostics = text => AppLog.Info("claude", text);
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            AppLog.Error("ui", e.Exception);
            e.Handled = true;
            running?.Tell("Something went wrong. Try again.", true);
        };
        if (check >= 0)
        {
            // For the tests on GitHub: does the real thing with a scripted AI, writes what happened, and ends.
            app.Startup += async (_, _) => app.Shutdown(await SelfCheck.Run(check + 1 < args.Length ? args[check + 1] : "."));
            return app.Run();
        }
        if (Array.IndexOf(args, "--check-devices") is >= 0 and var devices)
        {
            app.Startup += async (_, _) => app.Shutdown(await DeviceCheck.Run(devices + 1 < args.Length ? args[devices + 1] : "."));
            return app.Run();
        }
        var main = running = new Controller(app.Dispatcher);
        app.Startup += (_, _) => main.Start();
        app.Exit += (_, _) => main.Dispose();
        new Thread(() => { while (signal.WaitOne()) app.Dispatcher.BeginInvoke(main.OpenSettings); }) { IsBackground = true }.Start();
        return app.Run();
    }
}
