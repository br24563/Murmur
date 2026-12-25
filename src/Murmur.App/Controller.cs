// The talk key handling follows OsmoDive's Program.cs (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using static Murmur.App.Native;

namespace Murmur.App;

/// <summary>Ties it together on the UI thread: the talk key, listening, one request at a time, questions, and stopping.</summary>
internal sealed class Controller(Dispatcher ui) : IDisposable
{
    public Settings Settings { get; } = Settings.Load();
    /// <summary>Started by Windows: no window opens by itself.</summary>
    public bool Quiet { get; init; }
    public WinHands Hands { get; } = new();
    private readonly Speech speech = new();
    private Runner? runner;
    private Overlay? bar;
    private AskBox? box;
    private SettingsWindow? window;
    private Tray? tray;
    private Hooks? hooks;
    private HwndSource? messages;
    private List<string>? apps;
    /// <summary>Why no request can run now, such as a missing key.</summary>
    private string? problem = "Murmur is still starting. Try again in a moment.";

    // What the bar shows.
    public event Action? Changed;
    public bool Visible { get; private set; }
    public bool Listening { get; private set; }
    public bool Running { get; private set; }
    public bool Bad { get; private set; }
    public string Status { get; private set; } = "";
    public string? Question { get; private set; }
    public nint LastApp => Hands.LastApp;

    /// <summary>Replaced, never changed, because the tray reads it from its own thread.</summary>
    public IReadOnlyDictionary<Choice, Setup> Setups { get => setups; }
    private volatile Dictionary<Choice, Setup> setups = [];
    public bool HasKey { get; private set; } = KeyStore.Read() is not null;
    public string? HooksProblem => hooks?.Problem;
    public List<MicDevice> Microphones() => speech.Devices();

    // One request.
    private CancellationTokenSource? cancel;
    private Task work = Task.CompletedTask;
    private TaskCompletionSource<bool>? answer;
    private DispatcherTimer? hide, talkTimer;
    private bool talkShown, micOn;
    /// <summary>The words are being read, which can take a second or two.</summary>
    private bool reading;
    private long grace;
    /// <summary>What the hook thread stops by itself, whatever the UI thread is doing.</summary>
    private readonly Brake brake = new();
    /// <summary>Goes up with each new thing the owner does, so late news from an old request is dropped.</summary>
    private int turn;

    // ---- starting --------------------------------------------------------------------------------------------------

    public void Start()
    {
        Screen.EnableAppAccessibility();
        // The tray comes first: whatever fails after it, the owner can still open settings or quit.
        Try("start tray", () => tray = new Tray(this, ui));
        Try("start bar", () => { bar = new Overlay(); bar.Answered += Reply; Changed += () => { if (Visible) bar.Show(new(Status, Question is not null, Listening, Bad, Running, LastApp)); else bar.Away(Running); }; });
        Try("start typed box", () =>
        {
            box = new AskBox();
            box.Sent += (text, app) => { box.Hide(); if (app != 0) Raise(app); Handle(text); };
        });
        Try("start hooks", () =>
        {
            hooks = new Hooks(ui, Settings.TalkKey) { Brake = brake };
            hooks.Talk += (down, alone) => { if (down) TalkDown(); else _ = TalkUp(alone); };
            // With another key it will not become a request, so it stops listening now.
            hooks.TalkJoined += DropTalk;
            hooks.Touched += Touched;
            hooks.Front += hwnd => Hands.LastApp = hwnd;
            hooks.Health += why => { window?.Refresh(); if (why is null) return; if (Quiet) Tell(why, true); else OpenSettings(); };
            if (Front.Current() is { } f) Hands.LastApp = f.Hwnd;
        });
        Try("start messages", () =>
        {
            // A hidden window hears about the lock screen and sleep: nobody watches the screen then, so everything stops.
            messages = new HwndSource(new HwndSourceParameters("Murmur messages") { Width = 0, Height = 0, WindowStyle = 0, ExtendedWindowStyle = (int)WS_EX_TOOLWINDOW });
            messages.AddHook(OnMessage);
            WTSRegisterSessionNotification(messages.Handle, NOTIFY_FOR_THIS_SESSION);
        });
        speech.DeviceId = Settings.Microphone;
        speech.Lost += why => ui.BeginInvoke(() => { if (micOn) { DropTalk(); Tell(why, true); } });
        _ = Begin();
        if (!SpeechSetup.Ready && !Quiet) ui.BeginInvoke(OpenSettings, DispatcherPriority.ApplicationIdle);
    }

    private static void Try(string part, Action start) { try { start(); } catch (Exception e) { AppLog.Error(part, e); } }

    private async Task Begin()
    {
        try { Hands.Apps = await Apps.LoadAsync(); apps = Hands.Apps.Names.ToList(); }
        catch (Exception e) { AppLog.Error("apps", e); apps = []; }
        LoadAI();
        await Refresh();
        if (!Quiet && Setups.TryGetValue(Settings.AI, out var s) && s != Setup.Ready) OpenSettings();
    }

    private nint OnMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg is WM_DISPLAYCHANGE or WM_SETTINGCHANGE or WM_SYSCOLORCHANGE or WM_THEMECHANGED) Native.Stir();
        if ((msg == WM_WTSSESSION_CHANGE && (int)wParam is WTS_SESSION_LOCK or WTS_CONSOLE_DISCONNECT or WTS_REMOTE_DISCONNECT) || (msg == WM_POWERBROADCAST && (int)wParam == PBT_APMSUSPEND)) Stop();
        // Back again: Windows may have dropped the hooks meanwhile, and a key held before was let go unseen.
        if ((msg == WM_WTSSESSION_CHANGE && (int)wParam is WTS_SESSION_UNLOCK or WTS_CONSOLE_CONNECT or WTS_REMOTE_CONNECT) || (msg == WM_POWERBROADCAST && (int)wParam == PBT_APMRESUMEAUTOMATIC)) hooks?.Renew();
        return 0;
    }

    // ---- the AI ----------------------------------------------------------------------------------------------------

    private void LoadAI()
    {
        if (apps is null) return;
        try
        {
            var (fast, strong) = Settings.AI.Brains(Path.Combine(Folders.Local, "brain"), apps, Settings.AI == Choice.Gemini ? KeyStore.Read() : null);
            if (runner is null) runner = new Runner(Hands, fast, strong); else runner.Use(fast, strong);
            problem = null;
            fast.Warm();
        }
        catch (BrainError e) { problem = e.Message; }
    }

    public void Pick(Choice ai)
    {
        if (ai == Settings.AI) return;
        Stop();
        Settings.AI = ai; Settings.Save();
        LoadAI();
        window?.Refresh();
        if (Setups.TryGetValue(ai, out var s) && s != Setup.Ready) OpenSettings();
    }

    /// <summary>Asks each AI's program whether it is signed in. Uses none of a plan.</summary>
    public async Task Refresh()
    {
        HasKey = KeyStore.Read() is not null;
        foreach (var c in Enum.GetValues<Choice>()) { var state = await c.Check(HasKey); setups = new(setups) { [c] = state }; }
        window?.Refresh();
    }

    /// <summary>Checks the key with Google, saves it when it works, and gives what to tell the owner.</summary>
    public async Task<(bool Ok, string Line)> SaveKey(string text)
    {
        if (GeminiSession.Key(text) is not { } key) return (false, "That does not look like a Google API key.");
        if (await GeminiSession.Problem(key) is { } wrong) return (false, wrong);
        try { KeyStore.Save(key); } catch (Halt e) { return (false, e.Message); }
        if (Settings.AI == Choice.Gemini) { Stop(); LoadAI(); }
        await Refresh();
        return (true, "The key works and is saved in Windows Credential Manager.");
    }

    public void RemoveKey() { KeyStore.Remove(); if (Settings.AI == Choice.Gemini) { Stop(); LoadAI(); } _ = Refresh(); }

    public void SetTalkKey(string id) { Settings.TalkKey = id; Settings.Save(); hooks?.SetKey(id); window?.Refresh(); }
    public void SetMicrophone(string? id) { Settings.Microphone = id; Settings.Save(); speech.DeviceId = id; }

    // ---- the owner's hands -----------------------------------------------------------------------------------------

    /// <summary>A key, click or firm mouse move. While a question is open that is expected, and only Escape answers it, with No.</summary>
    private void Touched(bool escape)
    {
        if (Question is not null) { if (escape) Reply(false); return; }
        if ((Running || reading) && Environment.TickCount64 > grace) { Stop(); Tell("Stopped", false); }
    }

    private void TalkDown()
    {
        DropTalk();
        // Recording starts now so no word is lost. Nothing shows yet: this may be right Ctrl+C.
        micOn = SpeechSetup.Ready && speech.Start();
        talkTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(Desktop.TalkShowMs), DispatcherPriority.Input, (_, _) => ShowTalk(), ui);
        talkTimer.Start();
    }

    /// <summary>The key was held alone long enough: this is talk. It stops whatever was running, so "stop" always works.</summary>
    private void ShowTalk()
    {
        talkTimer?.Stop(); talkTimer = null;
        Stop(keepMicrophone: true);
        // What exactly is wrong can be long, and may hold a link. Settings has the room.
        if (!SpeechSetup.Ready) { Tell(SpeechSetup.Installing is not null ? "Speech is still being set up. Settings shows how far it is." : "Speech is not set up yet. Settings shows what to do.", true); OpenSettings(); return; }
        if (!micOn) { Tell(speech.Devices().Count == 0 ? "No microphone found. Connect one, or turn it on in Windows Settings, and try again." : "Windows did not open the microphone. In Windows Settings, Privacy & security, Microphone, let desktop apps use it.", true); return; }
        if (problem is not null) { DropTalk(); Tell(problem, true); return; }
        talkShown = Listening = true;
        Set("Listening");
    }

    private void DropTalk()
    {
        talkTimer?.Stop(); talkTimer = null;
        if (micOn) speech.Stop();
        micOn = talkShown = false;
        if (Listening) { Listening = false; Visible = false; Changed?.Invoke(); }
    }

    private async Task TalkUp(bool alone)
    {
        // A tap, or right Ctrl with another key, is not talk.
        if (!talkShown || !alone || !speech.Recording) { DropTalk(); return; }
        talkShown = micOn = Listening = false;
        var mine = ++turn;
        reading = true; grace = Environment.TickCount64 + 700;
        var stop = cancel = new CancellationTokenSource(); brake.On(stop, grace);
        Set("One moment");
        try
        {
            if (await speech.Finish() is not { } got) { if (mine == turn) Hide(); return; }
            var words = got.Why is null ? await speech.Transcribe(got.Audio, CancellationToken.None) : "";
            // Stopped, or a new request began, while the words were being read.
            if (mine != turn) return;
            if (stop.IsCancellationRequested) { Hide(); return; }
            if (words.Length == 0) Tell(got.Why ?? "I did not catch that. Try again.", true); else Handle(words);
        }
        catch (Exception e)
        {
            AppLog.Error("transcribe", e);
            if (mine == turn) Tell(e is Halt ? e.Message : "I could not turn that into text. Try again, or right-click Murmur by the clock and choose Type a request.", true);
        }
        finally { if (mine == turn) { reading = false; brake.Off(); } }
    }

    // ---- one request -----------------------------------------------------------------------------------------------

    public void Handle(string words)
    {
        Stop();
        if (runner is null || problem is not null) { Tell(problem ?? "Choose an AI in Settings.", true); return; }
        cancel = new CancellationTokenSource();
        work = Go(runner, words, ++turn, work, cancel);
    }

    private async Task Go(Runner run, string words, int mine, Task before, CancellationTokenSource stop)
    {
        var token = stop.Token;
        Running = true; grace = Environment.TickCount64 + 700; brake.On(stop, grace);
        Set(words);
        // The request before this one must have let go first. How it ended does not matter here.
        await before.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (mine != turn) return;
        if (hooks is not null) hooks.Watching = true;
        run.Show = line => { if (mine == turn && Question is null) Set(line); };
        run.Ask = (question, t) => Ask(question, mine, t);
        Ending end;
        try { end = await run.Run(words, token); }
        catch (Exception e) { AppLog.Error("request", e); end = new(Ending.Kind.Failed, "That did not work. Try again."); }
        if (mine != turn) return;
        Finished();
        if (end.How == Ending.Kind.Stopped) Hide(); else Tell(end.Text ?? "Done", end.How == Ending.Kind.Failed);
    }

    private void Finished() { Running = false; brake.Off(); if (hooks is not null) hooks.Watching = false; }

    private async Task<bool> Ask(string question, int mine, CancellationToken token)
    {
        if (mine != turn || token.IsCancellationRequested) return false;
        var waiter = answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (hooks is not null) hooks.Watching = false;
        brake.Asks(waiter); Question = question; Set(question);
        System.Media.SystemSounds.Asterisk.Play();
        using var stopped = token.Register(() => waiter.TrySetResult(false));
        // Nobody there: the answer is No.
        if (await Task.WhenAny(waiter.Task, Task.Delay(TimeSpan.FromMinutes(1), CancellationToken.None)) != waiter.Task && mine == turn) Reply(false);
        return await waiter.Task;
    }

    /// <summary>The Yes and No buttons. Nothing else can say Yes.</summary>
    private void Reply(bool yes)
    {
        if (answer is not { } waiter) return;
        answer = null; Question = null;
        grace = Environment.TickCount64 + 800; brake.Answered(grace);
        if (Running && hooks is not null) hooks.Watching = true;
        Set(yes ? "Going on" : "Okay");
        waiter.TrySetResult(yes);
    }

    public void Stop() => Stop(false);

    /// <summary>Ends the request and any open question at once.</summary>
    private void Stop(bool keepMicrophone)
    {
        turn++; reading = false;
        // Whoever listens for the stop may fail, and everything below must still happen.
        try { cancel?.Cancel(); } catch (AggregateException e) { AppLog.Error("stop", e); }
        cancel = null;
        var open = answer; answer = null; Question = null;
        open?.TrySetResult(false);
        if (!keepMicrophone) DropTalk();
        Finished();
        Hide();
    }

    // ---- the bar ---------------------------------------------------------------------------------------------------

    private void Set(string text, bool bad = false) { hide?.Stop(); Status = text; Bad = bad; Visible = true; Changed?.Invoke(); }
    private void Hide() { hide?.Stop(); Visible = false; Changed?.Invoke(); }

    public void Tell(string text, bool bad)
    {
        Set(text, bad);
        hide = new DispatcherTimer(TimeSpan.FromSeconds(text.Length < 10 ? 1.5 : Math.Min(11, 3 + text.Length / 18.0)), DispatcherPriority.Normal, (_, _) => Hide(), ui);
        hide.Start();
    }

    public void OpenSettings()
    {
        if (window is null) { window = new SettingsWindow(this); window.Closed += (_, _) => window = null; }
        window.Bring();
    }

    public void OpenBox()
    {
        var front = GetForegroundWindow();
        box?.Open(front != 0 && Pid(front) != Environment.ProcessId && !Front.IsShell(front) ? front : LastApp);
    }

    // ---- for the self-check ----
    internal void UseForCheck(IBrain ai) { runner = new Runner(Hands, ai, ai); problem = null; }
    internal PointD? YesAt => Question is null || bar is not { Answerable: true } ? null : bar.YesAt;

    public void RemoveTray() { tray?.Dispose(); tray = null; }

    public void Dispose()
    {
        // Each part on its own: the microphone, the AI's program and the screen reader setting must not stay behind because another part failed.
        Try("stop", Stop);
        Try("stop setup", SpeechSetup.Cancel);
        Try("stop screen reader", Screen.RestoreAppAccessibility);
        Try("stop AI", () => runner?.Use(new NoBrain(), new NoBrain()));
        Try("stop hooks", () => hooks?.Dispose());
        Try("stop speech", speech.Dispose);
        Try("stop hands", Hands.Dispose);
        Try("stop messages", () => { if (messages is not null) { WTSUnRegisterSessionNotification(messages.Handle); messages.Dispose(); } });
        Try("stop tray", RemoveTray);
    }

    /// <summary>Takes the place of the AIs at the end, which stops their programs.</summary>
    private sealed class NoBrain : IBrain
    {
        public async IAsyncEnumerable<string> Lines(string turn, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default) { await Task.CompletedTask; yield break; }
        public void Warm() { }
        public void Stop() { }
    }
}
