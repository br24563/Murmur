using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Murmur.App;

/// <summary>One simple page: speech, the AI, the Gemini key, the talk key, the microphone and starting with Windows.</summary>
internal sealed class SettingsWindow : Window
{
    private readonly Controller app;
    private readonly Dictionary<Choice, (RadioButton Pick, TextBlock State, TextBox Help)> rows = [];
    private readonly TextBlock keyNote = Text(""), trouble = Text("", Look.Warn), startNote = Text("");
    private readonly CheckBox start = new() { Content = "Start Murmur when I sign in to Windows", Foreground = Look.Ink, Margin = new(0, 3, 0, 3) };
    // A text box, so a link in it can be copied.
    private readonly TextBox speechState = Copyable(new(0, 2, 0, 6));
    private readonly ProgressBar bar = new() { Height = 6, Maximum = 1, Margin = new(0, 8, 0, 0), Foreground = Look.Accent, Background = Look.Line, BorderThickness = new(0) };
    private readonly Button setUp = Press("Set up speech"), cancel = Press("Cancel"), save = Press("Check and save"), remove = Press("Remove key");
    private readonly PasswordBox key = new() { Padding = new(8, 6, 8, 6), Background = Look.Card, Foreground = Look.Ink, BorderBrush = Look.Line, CaretBrush = Look.Ink };
    private readonly System.Windows.Threading.DispatcherTimer again;

    public SettingsWindow(Controller app)
    {
        this.app = app;
        Title = "Murmur"; Width = 540; Height = 760; MinWidth = 420; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MaxHeight = SystemParameters.WorkArea.Height - 20; Height = Math.Min(Height, MaxHeight);
        Look.Dark(this);
        var page = new StackPanel { Margin = new(22) };
        page.Children.Add(trouble);

        page.Children.Add(Card("Speech", Text("Your voice is turned into text on this PC. Audio never leaves it.", Look.Soft), speechState, bar, Row(setUp, cancel)));
        setUp.Click += (_, _) => _ = Install();
        cancel.Click += (_, _) => SpeechSetup.Cancel();

        var ai = new StackPanel();
        foreach (var c in Enum.GetValues<Choice>())
        {
            var pick = new RadioButton { Content = c.ToString(), GroupName = "ai", Foreground = Look.Ink, FontWeight = FontWeights.SemiBold, FontSize = 14 };
            var state = Text("Checking", Look.Soft);
            // A text box, so the command can be selected and copied.
            var help = Copyable(new(20, 2, 0, 10));
            pick.Checked += (_, _) => app.Pick(c);
            var line = new DockPanel(); DockPanel.SetDock(state, Dock.Right); line.Children.Add(state); line.Children.Add(pick);
            ai.Children.Add(line); ai.Children.Add(help);
            rows[c] = (pick, state, help);
        }
        page.Children.Add(Card("AI", ai));

        var link = new Hyperlink(new Run("Get a key from Google")) { Foreground = Look.Accent };
        link.Click += (_, _) => Process.Start(new ProcessStartInfo(GeminiSession.KeyPage) { UseShellExecute = true });
        page.Children.Add(Card("Gemini key", Text("Kept in Windows Credential Manager and sent only to Google. Hard requests use Gemini 4 Neon, which needs billing turned on.", Look.Soft), key, Row(save, remove), new TextBlock(link) { Margin = new(0, 8, 0, 0) }, keyNote));
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false; Say(keyNote, "Checking", Look.Soft);
            var (ok, words) = await app.SaveKey(key.Password);
            if (ok) key.Clear();
            Say(keyNote, words, ok ? Look.Good : Look.Warn); save.IsEnabled = true;
        };
        remove.Click += (_, _) => { app.RemoveKey(); Say(keyNote, "Key removed.", Look.Soft); };

        var talk = Pick(Desktop.TalkKeys.Select(k => ((string?)k.Id, k.Name)), app.Settings.TalkKey, id => app.SetTalkKey(id!));
        var microphone = new ContentControl();
        page.Children.Add(Card("Hold to talk", Text("If nothing happens when you hold it, another app may use that key. Pick another one. Murmur stays by the clock when you close this window.", Look.Soft), talk));
        page.Children.Add(Card("Microphone", microphone));
        _ = Microphones(microphone);
        page.Children.Add(Card("Start with Windows", Text("It opens no window then and waits by the clock.", Look.Soft), start, startNote));
        start.Checked += (_, _) => StartWithWindows(true);
        start.Unchecked += (_, _) => StartWithWindows(false);
        page.Children.Add(Text("Your request, the names of buttons on screen, and window text when a request needs it go to the AI you chose. Sending, paying and deleting always wait for your Yes.", Look.Soft));
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        SpeechSetup.Changed += OnSpeech;
        // Signing in happens in another window, so look again while this one is open.
        again = new() { Interval = TimeSpan.FromSeconds(8) };
        again.Tick += async (_, _) => { if (IsActive) await app.Refresh(); };
        again.Start();
        Closed += (_, _) => { again.Stop(); SpeechSetup.Changed -= OnSpeech; };
        Refresh();
    }

    private void OnSpeech() => Dispatcher.BeginInvoke(Refresh);

    private async Task Install()
    {
        try { await SpeechSetup.StartInstall(null, CancellationToken.None); }
        catch (Exception e) when (e is OperationCanceledException or Halt) { }
        Refresh();
    }

    private async Task Microphones(ContentControl place)
    {
        var found = await Task.Run(app.Microphones);
        place.Content = Pick(found.Select(m => ((string?)m.Id, m.Name)).Prepend((null, "The one Windows uses")), app.Settings.Microphone, app.SetMicrophone);
    }

    private void StartWithWindows(bool on)
    {
        // The box also changes when it only shows how things are.
        if (on == (Startup.Mine.Now == Startup.State.On)) return;
        var wrong = Startup.Mine.Set(on);
        ShowStart();
        if (wrong is not null) Say(startNote, wrong, Look.Warn);
    }

    /// <summary>From Windows itself: its own Startup apps page may have changed it.</summary>
    private void ShowStart()
    {
        var now = Startup.Mine.Now;
        start.IsChecked = now == Startup.State.On;
        Say(startNote, now == Startup.State.OffInWindows ? "It was switched off on the Startup apps page of Windows. Tick the box to turn it on again." : "", Look.Soft);
    }

    public void Refresh()
    {
        ShowStart();
        Say(trouble, app.HooksProblem ?? "", Look.Warn);
        var now = SpeechSetup.Installing;
        var ready = SpeechSetup.Ready;
        speechState.Foreground = ready && now is null ? Look.Good : Look.Ink;
        speechState.Text = now is null ? ready ? $"Ready. Hold {Desktop.Talk(app.Settings.TalkKey).Name}, speak, and let go." : SpeechSetup.Error ?? $"Needs one download of {SpeechModels.Parakeet.SizeText}. It understands English." : now.Stage switch
        {
            SpeechStage.Downloading => now.Total == 0 ? "Starting the download" : $"Downloading, {now.Done / 1_000_000} of {now.Total / 1_000_000} MB",
            SpeechStage.Checking => "Checking the download", SpeechStage.Unpacking => "Unpacking", SpeechStage.Loading => "Loading", _ => "Almost done",
        };
        bar.Value = now?.Fraction ?? 0;
        bar.Visibility = cancel.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
        setUp.Visibility = ready || now is not null ? Visibility.Collapsed : Visibility.Visible;
        remove.Visibility = app.HasKey ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (c, row) in rows)
        {
            row.Pick.IsChecked = c == app.Settings.AI;
            var known = app.Setups.TryGetValue(c, out var s);
            Say(row.State, !known ? "Checking" : s == Setup.Ready ? "Ready" : s == Setup.SignedOut ? "Not signed in" : "Not set up", known && s == Setup.Ready ? Look.Good : Look.Soft);
            row.Help.Text = (known ? c.Help(s) : null) ?? c.Needs();
        }
    }

    public void Bring()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // ---- small parts -----------------------------------------------------------------------------------------------

    private static TextBlock Text(string s, Brush? color = null) => new() { Text = s, Foreground = color ?? Look.Ink, TextWrapping = TextWrapping.Wrap, Margin = new(0, 2, 0, 6) };
    private static TextBox Copyable(Thickness margin) => new() { IsReadOnly = true, BorderThickness = new(0), Background = Brushes.Transparent, Foreground = Look.Soft, TextWrapping = TextWrapping.Wrap, Margin = margin };
    private static void Say(TextBlock t, string s, Brush color) { t.Text = s; t.Foreground = color; t.Visibility = s.Length == 0 ? Visibility.Collapsed : Visibility.Visible; }
    private static Button Press(string s) => new() { Content = s, Margin = new(0, 8, 8, 0) };
    private static StackPanel Row(params UIElement[] parts) { var p = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in parts) p.Children.Add(x); return p; }

    private static Border Card(string title, params UIElement[] parts)
    {
        var p = new StackPanel();
        p.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Look.Ink, Margin = new(0, 0, 0, 6) });
        foreach (var x in parts) p.Children.Add(x);
        return new() { Background = Look.Card, BorderBrush = Look.Line, BorderThickness = new(1), CornerRadius = new(10), Padding = new(16, 12, 16, 12), Margin = new(0, 0, 0, 12), Child = p };
    }

    private static StackPanel Pick(IEnumerable<(string? Id, string Name)> choices, string? now, Action<string?> chosen)
    {
        // Radio buttons in a wrapped list: the standard drop-down is unreadable on a dark window.
        var p = new StackPanel(); var group = Guid.NewGuid().ToString();
        foreach (var (id, name) in choices)
        {
            var r = new RadioButton { Content = char.ToUpperInvariant(name[0]) + name[1..], GroupName = group, IsChecked = id == now, Foreground = Look.Ink, Margin = new(0, 3, 0, 3) };
            r.Checked += (_, _) => chosen(id);
            p.Children.Add(r);
        }
        return p;
    }
}
