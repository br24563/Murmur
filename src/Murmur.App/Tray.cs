using System.Windows;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Murmur.App;

/// <summary>The icon by the clock: switch AI, type a request, settings, quit.</summary>
internal sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon icon;

    public Tray(Controller app)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, e) => { Fill(menu, app); e.Cancel = false; };
        Fill(menu, app);
        icon = new() { Text = "Murmur", Icon = Load(), ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) app.OpenSettings(); };
    }

    private static void Fill(Forms.ContextMenuStrip menu, Controller app)
    {
        var old = menu.Items.Cast<Forms.ToolStripItem>().ToList();
        menu.Items.Clear();
        foreach (var item in old) item.Dispose();
        menu.Items.Add(new Forms.ToolStripMenuItem($"Hold {Desktop.Talk(app.Settings.TalkKey).Name} and speak") { Enabled = false });
        menu.Items.Add(new Forms.ToolStripMenuItem("Any key, click or mouse move stops it") { Enabled = false });
        menu.Items.Add(new Forms.ToolStripSeparator());
        foreach (var c in Enum.GetValues<Choice>())
        {
            var ready = !app.Setups.TryGetValue(c, out var s) || s == Setup.Ready;
            menu.Items.Add(new Forms.ToolStripMenuItem(ready ? c.ToString() : $"{c} (not set up)", null, (_, _) => app.Pick(c)) { Checked = c == app.Settings.AI });
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Type a request", null, (_, _) => Application.Current.Dispatcher.BeginInvoke(app.OpenBox, System.Windows.Threading.DispatcherPriority.ApplicationIdle));
        menu.Items.Add("Settings", null, (_, _) => app.OpenSettings());
        menu.Items.Add("Quit Murmur", null, (_, _) => Application.Current.Shutdown());
    }

    private static Drawing.Icon Load()
    {
        using var stream = typeof(Tray).Assembly.GetManifestResourceStream("Murmur.ico");
        return stream is null ? Drawing.SystemIcons.Application : new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    public void Dispose() { icon.Visible = false; icon.Dispose(); }
}
