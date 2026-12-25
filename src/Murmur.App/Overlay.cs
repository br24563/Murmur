// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using static Murmur.App.Native;

namespace Murmur.App;

internal static class Look
{
    public static readonly Brush Ink = Frozen(Color.FromRgb(0xF2, 0xF2, 0xF2));
    public static readonly Brush Soft = Frozen(Color.FromRgb(0xA8, 0xA8, 0xA8));
    public static readonly Brush Panel = Frozen(Color.FromArgb(0xEE, 0x16, 0x16, 0x18));
    public static readonly Brush Ground = Frozen(Color.FromRgb(0x16, 0x16, 0x18));
    public static readonly Brush Card = Frozen(Color.FromRgb(0x1F, 0x1F, 0x23));
    public static readonly Brush Line = Frozen(Color.FromRgb(0x2E, 0x2E, 0x34));
    public static readonly Brush Accent = Frozen(Color.FromRgb(0x7C, 0x9C, 0xFF));
    public static readonly Brush Good = Frozen(Color.FromRgb(0x6F, 0xCF, 0x97));
    public static readonly Brush Warn = Frozen(Color.FromRgb(0xF0, 0xB4, 0x6A));
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");

    private static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>
    /// Only the pill is left out of screenshots and screen recordings, so the AI and recordings never see it. Settings and the
    /// typed box stay visible, so the owner can share them when asking for help. A refusal (older Windows) changes nothing.
    /// </summary>
    public static void Protect(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd != 0 && !SelfCheck.Runs) _ = SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
    }

    private const string StylesXaml = """
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style TargetType="Button">
            <Setter Property="Foreground" Value="#F2F2F2"/>
            <Setter Property="Background" Value="#2A2A2E"/>
            <Setter Property="BorderBrush" Value="#3A3A40"/>
            <Setter Property="Padding" Value="14,6"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="Button">
                  <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="8" Padding="{TemplateBinding Padding}">
                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Background" Value="#38383E"/></Trigger>
                    <Trigger Property="IsPressed" Value="True"><Setter TargetName="b" Property="Background" Value="#44444A"/></Trigger>
                    <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="#7C9CFF"/></Trigger>
                    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.5"/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
        </ResourceDictionary>
        """;

    private static ResourceDictionary? styles;
    private static bool stylesFailed;

    /// <summary>The dark button and chip styles. A parse failure is logged once and leaves the default look.</summary>
    public static ResourceDictionary? Styles()
    {
        if (styles is not null || stylesFailed) return styles;
        try { styles = (ResourceDictionary)XamlReader.Parse(StylesXaml); }
        catch (Exception e) { stylesFailed = true; Log("styles", e); }
        return styles;
    }

    /// <summary>The pill's colours for a normal window: dark ground, light text, a dark title bar.</summary>
    public static void Dark(Window w)
    {
        w.Background = Ground;
        w.Foreground = Ink;
        w.FontFamily = Font;
        w.FontSize = 13;
        if (Styles() is { } s) w.Resources.MergedDictionaries.Add(s);
        w.SourceInitialized += (_, _) =>
        {
            try { DarkTitle(new WindowInteropHelper(w).Handle); } catch (Exception e) { Log("dark title", e); }
        };
    }
}

/// <summary>
/// The pill at the bottom centre: listening, thinking, the current step, the result. One fixed window spans the bottom of the
/// work area, so a new text never resizes or moves it; the pill sits centred inside. It never takes focus. It lets clicks
/// through, except on Yes and No while it asks (the clear part around the pill always lets clicks through).
/// </summary>
internal sealed class Overlay : Window
{
    private const double StripDip = 170;
    private readonly TextBlock text = new() { Foreground = Look.Ink, FontSize = 15, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, VerticalAlignment = VerticalAlignment.Center, FontFamily = Look.Font };
    private readonly Ellipse dot = new() { Width = 9, Height = 9, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private nint hwnd;
    private bool clickable;
    /// <summary>The monitor's work area and DPI while a request runs, so the pill does not jump between screens mid-job.</summary>
    private (RECT Work, uint Dpi)? locked;
    private (RECT Work, uint Dpi)? last;
    private BarView? shown;
    /// <summary>A question that just appeared may lie under a click meant for something else, so Yes does not count at first. No always does.</summary>
    private const int YesAfterMs = 500;
    private long askedAt;
    private bool early;
    private bool TooSoon => Environment.TickCount64 - askedAt < YesAfterMs;
    /// <summary>A question is up and Yes counts.</summary>
    internal bool Answerable => clickable && !TooSoon;

    public event Action<bool>? Answered;
    private readonly Button yes, no;
    private readonly Border pill;
    private readonly ScrollViewer scroll;
    /// <summary>The middle of the Yes button on the screen, for the self-check.</summary>
    internal Murmur.Core.PointD YesAt { get { var p = yes.PointToScreen(new Point(yes.ActualWidth / 2, yes.ActualHeight / 2)); return new(p.X, p.Y); } }

    public Overlay()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
        ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.Manual;
        Width = 10; Height = 10; Left = -32000; Top = -32000;
        Title = "Murmur";
        if (Look.Styles() is { } s) Resources.MergedDictionaries.Add(s);
        Button Make(string label, bool yes)
        {
            var b = new Button { Content = label, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(6, 0, 0, 0), Focusable = false };
            // A press that began too soon does not count either, however late it is let go.
            if (yes) b.PreviewMouseLeftButtonDown += (_, _) => early = TooSoon;
            b.Click += (_, _) => { if (yes && (early || TooSoon)) { early = false; return; } Answered?.Invoke(yes); };
            return b;
        }
        yes = Make("Yes", true);
        buttons.Children.Add(yes);
        no = Make("No", false);
        buttons.Children.Add(no);
        // The text gets the room that the buttons leave, so a long question or a narrow screen never pushes them out of sight.
        DockPanel.SetDock(dot, Dock.Left); DockPanel.SetDock(buttons, Dock.Right);
        scroll = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var row = new DockPanel { Children = { dot, buttons, scroll } };
        pill = new Border
        {
            Background = Look.Panel, CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 10, 18, 10), Child = row,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24), MaxWidth = 720,
        };
        Content = new Grid { Background = Brushes.Transparent, Children = { pill } };
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            Restyle(false);
            Look.Protect(this);
            HwndSource.FromHwnd(hwnd)?.AddHook(OnMessage);
        };
    }

    /// <summary>WPF resizes the window itself when it moves to a screen with another scale. Put it back afterwards.</summary>
    private nint OnMessage(nint h, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (Hunt.Fixed && (msg is WM_DISPLAYCHANGE or WM_SETTINGCHANGE or 0x15 or 0x31A)) Stir();
        Hunt.Saw("s", msg);
        if (msg is 0x8001 or 0x8002) Hunt.Line($"probe {msg:x}");
        if (msg == WM_DPICHANGED) Dispatcher.BeginInvoke(() => { if (last is { } a) Place(a, true); });
        // A screen came, went or changed, or the taskbar did: the place chosen before may be off the screen now.
        if (msg == WM_DISPLAYCHANGE || (msg == WM_SETTINGCHANGE && (int)wParam == SPI_SETWORKAREA)) { Hunt.Line($"message {msg:x}"); if (!Hunt.Mode.Contains("nohook")) Dispatcher.BeginInvoke(() => { Hunt.Line("place"); locked = null; if (IsVisible && shown is { } e) Show(e); Hunt.Line("placed"); }); }
        return 0;
    }

    private static void Stir()
    {
        var me = GetCurrentThreadId();
        _ = Task.Run(async () => { foreach (var ms in new[] { 50, 200, 750, 2000 }) { await Task.Delay(ms); PostThreadMessageW(me, 0, 0, 0); } });
    }

    /// <summary>Click-through unless it asks a question. Never activates, never shows in Alt+Tab.</summary>
    private void Restyle(bool click)
    {
        clickable = click;
        if (hwnd == 0) return;
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
        ex = click ? ex & ~WS_EX_TRANSPARENT : ex | WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)ex);
    }

    /// <summary>The text is longer than the screen allows, so it can be scrolled.</summary>
    internal bool Scrolls => scroll.ScrollableHeight > 0;
    /// <summary>Where the parts are inside the window, for the check.</summary>
    internal (Rect Window, Rect Pill, Rect Text, Rect Yes, Rect No) Parts
    {
        get
        {
            UpdateLayout();
            Rect At(FrameworkElement x) => x.TransformToAncestor((Visual)Content).TransformBounds(new Rect(x.RenderSize));
            return (new Rect(((FrameworkElement)Content).RenderSize), At(pill), At(text), At(yes), At(no));
        }
    }

    /// <summary>The screen of the app being worked on: the front app, else the last app, else the one under the pointer.</summary>
    private static (RECT Work, uint Dpi) AreaFor(nint app)
    {
        var target = GetForegroundWindow();
        if (target == 0 || Pid(target) == Environment.ProcessId || Front.IsShell(target)) target = app;
        nint mon;
        if (target != 0 && IsWindow(target)) mon = MonitorFromWindow(target, MONITOR_DEFAULTTONEAREST);
        else { GetCursorPos(out var p); mon = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST); }
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        var work = GetMonitorInfoW(mon, ref info) ? info.rcWork : new RECT { Right = 1280, Bottom = 800 };
        uint dpi = 96;
        try { if (GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, out var x, out _) == 0 && x > 0) dpi = x; } catch (Exception ex) { Log("dpi", ex); }
        return (work, dpi);
    }

    /// <summary>Across the bottom of the work area, above the taskbar. Physical pixels, so every monitor scale works.</summary>
    private void Place((RECT Work, uint Dpi) area, bool force = false)
    {
        if (hwnd == 0) return;
        last = area;
        var w = area.Work;
        // Higher only for a long text: the owner must see all of what a Yes allows. More than the screen holds can be scrolled.
        scroll.MaxHeight = Math.Max(20, Strip.Room(w.Top, w.Bottom, area.Dpi) - 60);
        pill.Measure(new Size((w.Right - w.Left) * 96.0 / area.Dpi, double.PositiveInfinity));
        ((UIElement)Content).InvalidateMeasure();   // that was only a question; the window lays it out for real
        var (x, y, width, height) = Strip.For(w.Left, w.Top, w.Right, w.Bottom, area.Dpi, Math.Max(StripDip, pill.DesiredSize.Height));
        var me = Rect(hwnd);
        if (!force && me.Left == x && me.Top == y && me.Right - me.Left == width && me.Bottom - me.Top == height)
        {
            // Same place: only make sure it is still above other top-most windows.
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            return;
        }
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
    }

    /// <param name="at">Only the check gives a place.</param>
    public void Show(BarView e, (RECT Work, uint Dpi)? at = null)
    {
        if (e.Asking && !e.Listening && (!clickable || shown?.Text != e.Text)) { askedAt = Environment.TickCount64; early = false; }
        shown = e;
        if (text.Text != e.Text) { text.Text = e.Text; scroll.ScrollToTop(); }
        dot.Fill = e.Listening ? Brushes.IndianRed : e.Bad ? Look.Warn : e.Running ? Look.Accent : Look.Good;
        var asking = e.Asking && !e.Listening;
        buttons.Visibility = asking ? Visibility.Visible : Visibility.Collapsed;
        if (hwnd == 0) new WindowInteropHelper(this).EnsureHandle();
        if (asking != clickable) Restyle(asking);
        (RECT, uint) area;
        if (e.Running && locked is { } l) area = l;
        else
        {
            area = at ?? AreaFor(e.App);
            locked = e.Running ? area : null;
        }
        Place(area);
        if (!IsVisible) Show();
    }

    public void Away(bool running)
    {
        Hide();
        Restyle(false);
        if (!running) locked = null;
    }
}

/// <summary>What the bar shows. <see cref="App"/> is the last app in front.</summary>
internal sealed record BarView(string Text, bool Asking = false, bool Listening = false, bool Bad = false, bool Running = false, nint App = 0);

/// <summary>The typed request box, from the tray. It hands the request back to the app that was in front.</summary>
internal sealed class AskBox : Window
{
    private readonly TextBox box = new() { FontSize = 16, Padding = new Thickness(8), BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Look.Ink, CaretBrush = Look.Ink, FontFamily = Look.Font };
    private readonly TextBlock hint = new() { Foreground = Look.Soft, FontSize = 12, Margin = new Thickness(8, 0, 8, 6), FontFamily = Look.Font };
    private nint target;

    /// <summary>The words and the app that was in front when the box opened.</summary>
    public event Action<string, nint>? Sent;

    public AskBox()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
        ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; Width = 620; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Title = "Type a request";
        hint.Text = "Type a request, then press Enter. Esc closes.";
        var stack = new StackPanel();
        stack.Children.Add(box); stack.Children.Add(hint);
        Content = new Border { Background = Look.Panel, CornerRadius = new CornerRadius(14), Padding = new Thickness(10), Child = stack };
        Deactivated += (_, _) => Hide();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            else if (e.Key == Key.Enter && box.Text.Trim().Length > 0)
            {
                var t = box.Text.Trim();
                box.Clear();
                e.Handled = true;
                Sent?.Invoke(t, target);
            }
        };
    }

    /// <summary>In the middle of the app's screen. The one it opened on last may be gone.</summary>
    private void Centre()
    {
        var (work, hwnd) = (WorkArea(target), new WindowInteropHelper(this).Handle);
        // Twice: moving to a screen with another scale changes the size.
        for (var n = 0; n < 2; n++)
        {
            var me = Rect(hwnd);
            SetWindowPos(hwnd, 0, (work.Left + work.Right - me.Right + me.Left) / 2, (work.Top + work.Bottom - me.Bottom + me.Top) / 2, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }

    /// <summary>Opens in front with the cursor in the box. <paramref name="app"/> is the app the request is for.</summary>
    public void Open(nint app)
    {
        target = app;
        Show();
        Centre();
        Activate();
        var me = new WindowInteropHelper(this).Handle;
        if (!IsActive && me != 0) Raise(me);
        box.Focus();
        Keyboard.Focus(box);
    }
}
