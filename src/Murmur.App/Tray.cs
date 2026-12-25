using System.Windows;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Murmur.App;

/// <summary>
/// The icon by the clock: switch AI, type a request, settings, quit. It has a thread of its own: Windows Forms listens to .NET's
/// SystemEvents, which call the thread that listens and wait for it when a screen or a Windows setting changes. On the UI thread that
/// could leave the whole app asleep, with a request or a question open. Nothing here waits for the UI thread, and the other way round
/// only quitting does, for a moment.
/// </summary>
internal sealed class Tray : IDisposable
{
    private readonly Dispatcher ui;
    private readonly Thread thread;
    private readonly ManualResetEventSlim up = new();
    private Forms.NotifyIcon? icon;
    private volatile SynchronizationContext? own;

    public Tray(Controller app, Dispatcher ui)
    {
        this.ui = ui;
        thread = new Thread(() => Run(app)) { IsBackground = true, Name = "Tray" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Run(Controller app)
    {
        try
        {
            // Without this Windows Forms shows a window of its own about an error.
            Forms.Application.SetUnhandledExceptionMode(Forms.UnhandledExceptionMode.CatchException, true);
            Forms.Application.ThreadException += (_, e) => AppLog.Error("tray", e.Exception);
            var menu = new Forms.ContextMenuStrip();
            menu.Opening += (_, e) => { Fill(menu, app); e.Cancel = false; };
            Fill(menu, app);
            icon = new() { Text = "Murmur", Icon = Load(), ContextMenuStrip = menu, Visible = true };
            icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Tell(app.OpenSettings); };
            own = SynchronizationContext.Current;
            up.Set();
            Forms.Application.Run();
        }
        catch (Exception e) { AppLog.Error("tray", e); }
        finally { up.Set(); try { icon?.Dispose(); } catch (Exception e) { AppLog.Error("tray", e); } }
    }

    /// <summary>The UI thread does it when it can. Never waits for it.</summary>
    private void Tell(Action what, DispatcherPriority when = DispatcherPriority.Normal) => ui.BeginInvoke(what, when);

    private void Fill(Forms.ContextMenuStrip menu, Controller app)
    {
        var old = menu.Items.Cast<Forms.ToolStripItem>().ToList();
        menu.Items.Clear();
        foreach (var item in old) item.Dispose();
        menu.Items.Add(new Forms.ToolStripMenuItem($"Hold {Desktop.Talk(app.Settings.TalkKey).Name} and speak") { Enabled = false });
        menu.Items.Add(new Forms.ToolStripMenuItem("Any key, click or mouse move stops it") { Enabled = false });
        menu.Items.Add(new Forms.ToolStripSeparator());
        var setups = app.Setups;
        foreach (var c in Enum.GetValues<Choice>())
        {
            var ready = !setups.TryGetValue(c, out var s) || s == Setup.Ready;
            menu.Items.Add(new Forms.ToolStripMenuItem(ready ? c.ToString() : $"{c} (not set up)", null, (_, _) => Tell(() => app.Pick(c))) { Checked = c == app.Settings.AI });
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Type a request", null, (_, _) => Tell(app.OpenBox, DispatcherPriority.ApplicationIdle));
        menu.Items.Add("Settings", null, (_, _) => Tell(app.OpenSettings));
        menu.Items.Add("Quit Murmur", null, (_, _) => Tell(Application.Current.Shutdown));
    }

    private static Drawing.Icon Load()
    {
        using var stream = typeof(Tray).Assembly.GetManifestResourceStream("Murmur.ico");
        return stream is null ? Drawing.SystemIcons.Application : new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    internal bool Ready => own is not null;

    /// <summary>For the check: opens the menu as a right click does, and closes it again.</summary>
    internal void ShowMenu(int ms) => own?.Post(_ =>
    {
        var close = new Forms.Timer { Interval = ms };
        close.Tick += (_, _) => { close.Dispose(); icon?.ContextMenuStrip?.Close(); };
        icon?.ContextMenuStrip?.Show(300, 300); close.Start();
    }, null);

    /// <summary>For the check: is the tray's own thread alive and answering?</summary>
    internal async Task<bool> Answers(int ms)
    {
        if (own is not { } o) return false;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); o.Post(_ => done.TrySetResult(), null);
        return await Task.WhenAny(done.Task, Task.Delay(ms)) == done.Task;
    }

    /// <summary>Takes the icon away. Waits a moment for the tray's thread, so that no dead icon stays behind.</summary>
    public void Dispose()
    {
        up.Wait(1000);
        if (Thread.CurrentThread == thread) { icon?.Dispose(); return; }
        own?.Post(_ => { icon?.Dispose(); icon = null; Forms.Application.ExitThread(); }, null);
        thread.Join(1000);
    }
}
