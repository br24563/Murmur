using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;

namespace Murmur.App;

/// <summary>
/// Murmur.exe --check folder: runs the real engine, screen reading and input against real apps, with prepared AI answers.
/// Takes over the mouse and keyboard for a few minutes. These set it up, and are read only here:
/// MURMUR_CHECK_PART: notepad, windows, edge, chrome or speed, more than one with commas. All when not set.
/// MURMUR_CHECK_PAGE: tests/page/check.html, for the browsers. MURMUR_CHECK_SPEECH: a 16 kHz mono WAV file, then it also sets up speech and reads it.
/// </summary>
internal static partial class SelfCheck
{
    /// <summary>
    /// The prepared AI. Like a real one it knows only what it is told: {button Send} in an answer becomes the number and name of
    /// the last such control on the list, {field|textarea Notes} takes either kind.
    /// </summary>
    private sealed class Script(Func<string, string[]> answer) : IBrain
    {
        public Script(params string[][] answers) : this(new Queue<string[]>(answers)) { }
        private Script(Queue<string[]> left) : this(_ => left.Count > 0 ? left.Dequeue() : ["done"]) { }
        public readonly List<string> Turns = [];
        /// <summary>Controls an answer needed that were not on the list.</summary>
        public readonly List<string> Missing = [];
        /// <summary>How long it thinks before each answer.</summary>
        public int ThinkMs { get; init; }
        public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken token = default)
        {
            Turns.Add(turn);
            await Task.Delay(ThinkMs, token);
            foreach (var l in answer(turn)) { await Task.Yield(); yield return Regex.Replace(l, @"\{([a-z|]+) ([^}]*)\}", m => Number(turn, m.Groups[1].Value, m.Groups[2].Value)); }
        }
        private string Number(string turn, string role, string label)
        {
            if (Regex.Matches(turn, $@"(?m)^(\d+) (?:{role}) {Regex.Escape(label)}(?: \((?:on|off)\))?$").LastOrDefault() is { } m) return $"{m.Groups[1].Value} \"{label}\"";
            Missing.Add($"{role} {label}");
            return $"999 \"{label}\"";
        }
        public void Warm() { }
        public void Stop() { }
        /// <summary>The same script as the stronger AI, which takes over when the first is stuck.</summary>
        public IBrain Strong => new Second(this);
        private sealed class Second(Script first) : IBrain
        {
            public IAsyncEnumerable<string> Lines(string turn, CancellationToken token = default) => first.Lines(turn, token);
            public void Warm() { }
            public void Stop() { }
        }
    }

    /// <summary>One request: how it ended, what was asked, and what the AI heard.</summary>
    private sealed record Did(Ending End, Script AI, List<string> Questions)
    {
        public override string ToString() => $"{End.How}{(End.Text is { } t ? $" \"{t}\"" : "")}, asked {(Questions.Count == 0 ? "nothing" : string.Join(", ", Questions))}";
    }

    /// <summary>The bar shows in pictures only while this is on.</summary>
    public static bool Runs { get; private set; }

    // Input without Murmur's mark, so it counts as the owner's.
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nuint extra);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    private static readonly List<string> log = [];
    private static readonly Stopwatch clock = Stopwatch.StartNew();
    private static string folder = ".";
    private static int failed;
    private static WinHands hands = null!;

    private static void Note(string line) { log.Add(line); File.WriteAllLines(Path.Combine(folder, "check.txt"), log); }
    private static void Skip(string what, string why) => Note($"SKIP  {what}: {why}");
    private static long Took() { var ms = clock.ElapsedMilliseconds; clock.Restart(); return ms; }

    /// <summary>A failed check also prints what the AI was told, because the job log may be all there is to read.</summary>
    private static void Check(string what, bool ok, string detail, Did? did = null)
    {
        Note($"{(ok ? "PASS" : "FAIL")}  {what}: {detail.ReplaceLineEndings("⏎")}");
        if (ok) return;
        failed++;
        Picture("failed " + failed);
        if (did is null) return;
        if (did.AI.Missing.Count > 0) Note("      not on the list: " + string.Join(", ", did.AI.Missing));
        foreach (var turn in did.AI.Turns.TakeLast(2)) Note("      told: " + Native.Prefix(turn.ReplaceLineEndings(" | "), 3000));
    }

    private static void Picture(string name)
    {
        try
        {
            var b = System.Windows.Forms.SystemInformation.VirtualScreen;
            using var image = new System.Drawing.Bitmap(b.Width, b.Height);
            using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(b.Left, b.Top, 0, 0, image.Size);
            image.Save(Path.Combine(folder, name + ".png"));
        }
        catch (Exception e) { Note("no picture: " + e.Message); }
    }

    private static async Task<bool> Until(Func<bool> done, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { if (done()) return true; await Task.Delay(20); } return done(); }

    private static Task<Did> Do(string words, bool yes, params string[][] answers) => Do(words, yes, new Script(answers));
    private static async Task<Did> Do(string words, bool yes, Script ai, CancellationToken token = default)
    {
        var questions = new List<string>();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(40));
        var end = await new Runner(hands, ai, ai.Strong) { Ask = (q, _) => { questions.Add(q); return Task.FromResult(yes); } }.Run(words, limit.Token);
        return new(end, ai, questions);
    }

    public static async Task<int> Run(string to)
    {
        Runs = true;
        folder = to; Directory.CreateDirectory(folder);
        var parts = (Environment.GetEnvironmentVariable("MURMUR_CHECK_PART") is { Length: > 0 } p ? p : "notepad,windows,edge,chrome,speed").Split(',');
        try
        {
            using (hands = new WinHands { Apps = await Apps.LoadAsync() })
            {
                Check("apps are found", hands.Find("Notepad") is not null, $"{hands.Apps.Names.Count} apps, {Took()} ms");
                foreach (var part in parts)
                    try
                    {
                        switch (part)
                        {
                            case "notepad": await Notepad(); await TheApp(); break;
                            case "windows": await WindowsApps(); break;
                            case "speed": await Speed(); break;
                            case "edge": await Browser("Edge", "msedge.exe"); break;
                            case "chrome": await Browser("Chrome", "chrome.exe"); break;
                            default: Check("no surprises", false, $"there is no part {part}"); break;
                        }
                    }
                    catch (Exception e) { Check($"{part}: no surprises", false, e.ToString()); }
            }
        }
        catch (Exception e) { Check("no surprises", false, e.ToString()); }
        if (File.Exists(AppLog.FilePath)) File.Copy(AppLog.FilePath, Path.Combine(folder, "app.log"), true);
        Note($"{failed} failed");
        return failed;
    }

    private static async Task Notepad()
    {
        async Task<string> Typed() => string.Join("\n", (await hands.Fields(CancellationToken.None)).Select(f => f.Text));

        var opened = await Do("Open Notepad", false);
        Check("it opens Notepad without an AI", opened.End.How == Ending.Kind.Done && Front.Current()?.Exe.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase) == true, $"{opened.End}, in front {Front.Current()?.Exe}, {Took()} ms");

        var typed = await Do("write hello from Murmur", false, ["type \"hello from Murmur\"", "done"]);
        for (var n = 0; n < 50 && !(await Typed()).Contains("hello from Murmur"); n++) await Task.Delay(20);
        Check("it types", (await Typed()).Contains("hello from Murmur"), $"{typed.End}, field \"{await Typed()}\", {Took()} ms");
        Check("the AI is told what is on screen", typed.AI.Turns.FirstOrDefault()?.Contains("App: Notepad", StringComparison.OrdinalIgnoreCase) == true && typed.AI.Turns[0].Contains("textarea") , string.Join(" | ", (typed.AI.Turns.FirstOrDefault() ?? "").Split('\n').Take(12)));
        Picture("notepad");

        var read = await Do("what does it say here", false, ["read"], ["say \"It says hello.\"", "done"]);
        Check("it reads the window", read.AI.Turns.Count == 2 && read.End.Text == "It says hello.", $"{read.End}, text sent: {read.AI.Turns.LastOrDefault()?.Contains("Text on screen")}, {Took()} ms");

        var replaced = await Do("replace it", false, ["key ctrl+a", "type \"second text\"", "done"]);
        var now = await Typed();
        Check("keys and typing together", now.Contains("second text") && !now.Contains("hello"), $"{replaced.End}, field \"{now}\", {Took()} ms");

        var close = await Do("close it", false, ["key alt+f4", "done"]);
        Check("closing waits for a Yes, and No is respected", close.Questions.Count == 1 && close.End.How == Ending.Kind.Failed && Front.Current()?.Exe.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase) == true, $"{close}, {Took()} ms");

        var enter = await Do("send it", true, ["key return", "type \"third\"", "done"]);
        Check("a Yes goes through", enter.Questions.Count == 1 && (await Typed()).Contains("third"), $"{enter}, field \"{(await Typed()).ReplaceLineEndings("⏎")}\", {Took()} ms");

        using (var stop = new CancellationTokenSource())
        {
            var runner = new Runner(hands, new Script(["type \"" + new string('x', 3000) + "\"", "done"]), new Script());
            stop.CancelAfter(1200);
            var end = await runner.Run("type a lot", stop.Token);
            var counts = new List<int>();
            foreach (var wait in new[] { 0, 300, 700 }) { await Task.Delay(wait); counts.Add((await Typed()).Count(c => c == 'x')); }
            // Letters that Windows already had still arrive. Murmur types about 500 a second, so 60 is about a tenth of a second.
            Check("stopping stops typing", end.How == Ending.Kind.Stopped && counts[1] is > 0 and < 2000 && counts[1] == counts[2] && counts[2] - counts[0] <= 60, $"{end}, of 3000 letters: {string.Join(", ", counts)}, {Took()} ms");
        }
        var began = Stopwatch.StartNew();
        var speed = await Do("type some", false, ["key ctrl+a", "type \"" + new string('s', 400) + "\"", "done"]);
        while ((await Typed()).Length < 400 && began.ElapsedMilliseconds < 5000) await Task.Delay(20);
        Check("typing is quick", speed.End.How == Ending.Kind.Done && (await Typed()).Length == 400, $"{speed}, {400 / began.Elapsed.TotalSeconds:0} letters a second, all of it included");
        foreach (var p in Process.GetProcessesByName("notepad")) using (p) p.Kill();
        // Every letter in one long line makes Notepad break the whole line again, so it is much slower than Murmur types.
        var longLine = Path.Combine(Path.GetTempPath(), "murmur-check.txt");
        File.WriteAllText(longLine, new string('y', 30000));
        try
        {
            using (Process.Start("notepad.exe", longLine)) await Until(() => Front.Current()?.Title.Contains("murmur-check") == true, 5000);
            using var stop = new CancellationTokenSource();
            stop.CancelAfter(2500);
            var slow = await Do("type a lot", false, new Script(["type 1 \"" + new string('x', 3000) + "\"", "done"]), stop.Token);
            var counts = new List<int>();
            foreach (var wait in new[] { 0, 1000, 2000 }) { await Task.Delay(wait); counts.Add((await Typed()).Count(c => c == 'x')); }
            Check("stopping stops typing in a slow app", slow.End.How == Ending.Kind.Stopped && counts[2] is > 0 and < 2500 && counts[2] - counts[0] <= 60, $"{slow}, of 3000 letters: {string.Join(", ", counts)}, {Took()} ms");
        }
        finally { foreach (var p in Process.GetProcessesByName("notepad")) using (p) p.Kill(); File.Delete(longLine); }

        KeyStore.Save("AQ.murmur-check-only"); var kept = KeyStore.Read(); KeyStore.Remove();
        Check("the key store keeps and forgets", kept == "AQ.murmur-check-only" && KeyStore.Read() is null, "Windows Credential Manager");

        if (Environment.GetEnvironmentVariable("MURMUR_CHECK_SPEECH") is { Length: > 0 } wav)
        {
            using var speech = new Speech();
            Took();
            await SpeechSetup.StartInstall(null, CancellationToken.None);
            Check("speech sets itself up", SpeechSetup.Ready, $"{SpeechSetup.Error}, {Took()} ms");
            var audio = Audio(wav);
            var words = await speech.Transcribe(audio, CancellationToken.None);
            Check("speech becomes text", Router.Key(words).Contains("open notepad"), $"\"{words}\" from {audio.Length / 16000.0:0.0} s, {Took()} ms");
        }
    }

    /// <summary>The app itself: the bar, the Yes button, the talk key and stopping with the mouse.</summary>
    private static async Task TheApp()
    {
        await hands.Open(hands.Find("Notepad")!, CancellationToken.None);
        var app = new Controller(Application.Current.Dispatcher);
        app.Start(); await Task.Delay(6000);
        Picture("settings");
        foreach (Window w in Application.Current.Windows) if (w is SettingsWindow) { w.Close(); break; }

        app.UseForCheck(new Script(["type \"dear Anna\"", "key return", "type \"bye\"", "done"]));
        app.Handle("write to Anna");
        var asked = await Until(() => app.YesAt is not null, 8000); await Task.Delay(400); Picture("question");
        var text = app.Question;
        if (app.YesAt is { } at) { SetCursorPos((int)at.X, (int)at.Y); mouse_event(0x2, 0, 0, 0, 0); mouse_event(0x4, 0, 0, 0, 0); }
        var went = await Until(() => app.Status == "Done", 8000);
        var fields = string.Join("|", (await hands.Fields(CancellationToken.None)).Select(f => f.Text)).ReplaceLineEndings("⏎");
        Check("a click on Yes lets it go on", asked && went && fields.Contains("dear Anna⏎bye"), $"asked \"{text}\", then \"{app.Status}\", field \"{fields}\"");

        await EscapeBeatsYes(app);

        app.UseForCheck(new Script(["type \"" + new string('y', 3000) + "\"", "done"]));
        app.Handle("type a lot"); await Task.Delay(1800);
        var running = app.Running;
        for (var n = 0; n < 12; n++) { mouse_event(0x1, 25, 6, 0, 0); await Task.Delay(15); }
        var stopped = await Until(() => !app.Running, 1500);
        Check("a firm mouse move stops it", running && stopped, $"running {running}, stopped {stopped}, says \"{app.Status}\"");

        await WhileTheAppIsBusy(app);

        await Task.Delay(500);
        keybd_event(0xA3, 0, 1, 0); await Task.Delay(700);
        var (heard, said) = (app.Listening, app.Status);
        Picture("talking");
        keybd_event(0xA3, 0, 3, 0); await Task.Delay(1500);
        Check("the talk key works", heard || said.Contains("microphone") || said.Contains("Speech is not set up"), $"listening {heard}, said \"{said}\", after letting go \"{app.Status}\"");
        app.Dispose();
        foreach (var p in Process.GetProcessesByName("notepad")) using (p) p.Kill();
    }

    /// <summary>
    /// The UI thread is kept busy on purpose while a request types, as after a screen change or a slow window. The request must stand still
    /// too, and a key of the owner in that time must be the end: not one more letter or key, also not one that was ready to go.
    /// </summary>
    private static async Task WhileTheAppIsBusy(Controller app)
    {
        const int rounds = 12; var (tried, moved, late, going) = (0, 0, 0, 0); var chance = new Random(1);
        for (var n = 0; n < rounds; n++)
        {
            app.UseForCheck(new Script(["type \"" + new string('z', 3000) + "\"", "done"]));
            Input.FirstSent = 0; app.Handle("type a lot");
            if (!await Until(() => Input.FirstSent != 0, 8000)) { app.Stop(); await Task.Delay(300); continue; }
            await Task.Delay(800 + chance.Next(150));   // past the time in which a key does not count yet
            if (!app.Running) continue;
            tried++;
            // This blocks the UI thread, so all of it runs without it.
            Input.FirstSent = 0; Thread.Sleep(300);
            if (Input.FirstSent != 0) moved++;
            keybd_event(0x7E, 0, 0, 0); keybd_event(0x7E, 0, 2, 0); Thread.Sleep(200);
            Input.FirstSent = 0; Thread.Sleep(100);
            await Task.Delay(700);
            if (Input.FirstSent != 0) late++;
            if (app.Running) { going++; app.Stop(); }
            await Task.Delay(200);
        }
        Check("a request stands still while the app is busy", tried >= rounds / 2 && moved == 0, $"went on in {moved} of {tried} tries");
        Check("a key while the app is busy stops it before the next letter", tried >= rounds / 2 && late == 0 && going == 0, $"something still went out in {late} of {tried} tries, still running in {going}");
    }

    /// <summary>While the field is still short, so that all of it can be read.</summary>
    private static async Task EscapeBeatsYes(Controller app)
    {
        // Escape first, then a click on Yes, both while the app cannot hear them.
        app.UseForCheck(new Script(["type \"to Bob\"", "key return", "type \"sent anyway\"", "done"]));
        app.Handle("write to Bob"); var asked = await Until(() => app.YesAt is not null, 8000);
        if (app.YesAt is { } at)
        {
            Thread.Sleep(50); keybd_event(0x1B, 0, 0, 0); keybd_event(0x1B, 0, 2, 0); Thread.Sleep(150);
            SetCursorPos((int)at.X, (int)at.Y); mouse_event(0x2, 0, 0, 0, 0); mouse_event(0x4, 0, 0, 0, 0); Thread.Sleep(150);
        }
        await Until(() => !app.Running, 5000); await Task.Delay(300);
        var field = string.Join("|", (await hands.Fields(CancellationToken.None)).Select(f => f.Text)).ReplaceLineEndings("⏎");
        Check("Escape while the app is busy is No, also with a click on Yes after it", asked && !app.Running && app.Question is null && field.Contains("to Bob") && !field.Contains("sent anyway"), $"asked {asked}, then \"{app.Status}\", field ends \"{field[Math.Max(0, field.Length - 60)..]}\"");
    }
}
