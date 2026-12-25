using System.Runtime.InteropServices;
using System.Windows;
using static Murmur.App.Native;

namespace Murmur.App;

internal static class Program
{
    private static Controller? running;

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) AppLog.Error("crash", x); running?.RemoveTray(); };
        TaskScheduler.UnobservedTaskException += (_, e) => { AppLog.Error("task", e.Exception); e.SetObserved(); };
        var check = Array.IndexOf(args, "--check");

        var quiet = Array.IndexOf(args, Startup.Quiet) >= 0;

        using var only = OnlyOne.Become("Murmur", quiet);
        if (only is null) return 0;
        AppLog.Info("start", $"Murmur {typeof(Program).Assembly.GetName().Version} on {Environment.OSVersion.VersionString}, {RuntimeInformation.ProcessArchitecture}");
        ClaudeSession.Diagnostics = text => AppLog.Info("claude", text);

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
        Startup.Mine.Follow();
        var main = running = new Controller(app.Dispatcher) { Quiet = quiet };
        app.Startup += (_, _) => main.Start();
        app.Exit += (_, _) => { only.Quitting(); main.Dispose(); };
        only.Listen(() => app.Dispatcher.BeginInvoke(main.OpenSettings));
        return app.Run();
    }
}

/// <summary>Murmur runs once. Started again, it opens the settings of the running one, or waits for one that is just quitting.</summary>
internal sealed class OnlyOne : IDisposable
{
    private readonly Mutex mine;
    private readonly EventWaitHandle knock;
    private volatile bool quitting;
    private Thread? listener;

    private OnlyOne(Mutex mine, EventWaitHandle knock) { this.mine = mine; this.knock = knock; }

    /// <summary>Null when another one runs. Call it and <see cref="Dispose"/> on the same thread.</summary>
    /// <param name="quiet">Started by Windows: the running one does not open its settings.</param>
    public static OnlyOne? Become(string name, bool quiet = false)
    {
        string only = $"Local\\{name}.OnlyOne", settings = $"Local\\{name}.ShowSettings";
        try
        {
            var mutex = new Mutex(false, only);
            for (var n = 0; n < 50; n++)
            {
                bool first;
                try { first = mutex.WaitOne(200); } catch (AbandonedMutexException) { first = true; }   // the one before crashed
                if (first) return new(mutex, new EventWaitHandle(false, EventResetMode.AutoReset, settings));
                AllowSetForegroundWindow(ASFW_ANY);
                // No event: it is just starting or quitting. Look again.
                if (EventWaitHandle.TryOpenExisting(settings, out var show)) { using (show) if (!quiet) show.Set(); break; }
            }
            mutex.Dispose();
        }
        // One that runs as administrator does not let this one near.
        catch (UnauthorizedAccessException e) { AppLog.Error("only one", e); }
        return null;
    }

    public void Listen(Action asked)
    {
        listener = new Thread(() => { while (knock.WaitOne() && !quitting) asked(); }) { IsBackground = true };
        listener.Start();
    }

    /// <summary>From here on a new Murmur waits for this one to end, so starting it right after Quit works.</summary>
    public void Quitting()
    {
        if (quitting) return;
        quitting = true;
        knock.Set(); listener?.Join(1000); knock.Dispose();
    }

    public void Dispose() { Quitting(); mine.ReleaseMutex(); mine.Dispose(); }
}
