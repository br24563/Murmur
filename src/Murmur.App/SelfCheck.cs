using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;

namespace Murmur.App;

/// <summary>
/// Murmur.exe --check folder: runs the real engine, screen reading and input against real Notepad, with prepared AI answers.
/// Takes over the keyboard for about half a minute. With MURMUR_CHECK_SPEECH set to a 16 kHz mono WAV file it also sets up speech and reads it.
/// </summary>
internal static class SelfCheck
{
    private sealed class Script(params string[][] answers) : IBrain
    {
        private readonly Queue<string[]> left = new(answers);
        public readonly List<string> Turns = [];
        public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken token = default)
        {
            Turns.Add(turn);
            foreach (var l in left.Count > 0 ? left.Dequeue() : ["done"]) { await Task.Yield(); yield return l; }
        }
        public void Warm() { }
        public void Stop() { }
    }

    /// <summary>The bar shows in pictures only while this is on.</summary>
    public static bool Runs { get; private set; }

    // Input without Murmur's mark, so it counts as the owner's.
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nuint extra);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    public static async Task<int> Run(string folder)
    {
        Runs = true;
        Directory.CreateDirectory(folder);
        var log = new List<string>(); var failed = 0;
        void Check(string what, bool ok, string detail) { if (!ok) failed++; log.Add($"{(ok ? "PASS" : "FAIL")}  {what}: {detail}"); File.WriteAllLines(Path.Combine(folder, "check.txt"), log); }
        void Shot(string name)
        {
            try
            {
                var b = System.Windows.Forms.SystemInformation.VirtualScreen;
                using var image = new System.Drawing.Bitmap(b.Width, b.Height);
                using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(b.Left, b.Top, 0, 0, image.Size);
                image.Save(Path.Combine(folder, name + ".png"));
            }
            catch (Exception e) { log.Add("no picture: " + e.Message); }
        }
        var clock = Stopwatch.StartNew();
        long Took() { var ms = clock.ElapsedMilliseconds; clock.Restart(); return ms; }
        try
        {
            using var hands = new WinHands { Apps = await Apps.LoadAsync() };
            Check("apps are found", hands.Find("Notepad") is not null, $"{hands.Apps.Names.Count} apps, {Took()} ms");
            var questions = new List<string>();
            async Task<(Ending End, Script AI)> Do(string words, bool yes, params string[][] answers)
            {
                var ai = new Script(answers); questions.Clear();
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                var end = await new Runner(hands, ai, ai) { Ask = (q, _) => { questions.Add(q); return Task.FromResult(yes); } }.Run(words, limit.Token);
                return (end, ai);
            }
            async Task<string> Typed() => string.Join("\n", (await hands.Fields(CancellationToken.None)).Select(f => f.Text));

            var opened = await Do("Open Notepad", false);
            Check("it opens Notepad without an AI", opened.End.How == Ending.Kind.Done && Front.Current()?.Exe.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase) == true, $"{opened.End}, in front {Front.Current()?.Exe}, {Took()} ms");

            var typed = await Do("write hello from Murmur", false, ["type \"hello from Murmur\"", "done"]);
            Check("it types", (await Typed()).Contains("hello from Murmur"), $"{typed.End}, field \"{await Typed()}\", {Took()} ms");
            Check("the AI is told what is on screen", typed.AI.Turns.FirstOrDefault()?.Contains("App: Notepad", StringComparison.OrdinalIgnoreCase) == true && typed.AI.Turns[0].Contains("textarea") , string.Join(" | ", (typed.AI.Turns.FirstOrDefault() ?? "").Split('\n').Take(12)));
            Shot("notepad");

            var read = await Do("what does it say here", false, ["read"], ["say \"It says hello.\"", "done"]);
            Check("it reads the window", read.AI.Turns.Count == 2 && read.End.Text == "It says hello.", $"{read.End}, text sent: {read.AI.Turns.LastOrDefault()?.Contains("Text on screen")}, {Took()} ms");

            var replaced = await Do("replace it", false, ["key ctrl+a", "type \"second text\"", "done"]);
            var now = await Typed();
            Check("keys and typing together", now.Contains("second text") && !now.Contains("hello"), $"{replaced.End}, field \"{now}\", {Took()} ms");

            var close = await Do("close it", false, ["key alt+f4", "done"]);
            Check("closing waits for a Yes, and No is respected", questions.Count == 1 && close.End.How == Ending.Kind.Failed && Front.Current()?.Exe.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase) == true, $"{close.End}, asked {string.Join(", ", questions)}, {Took()} ms");

            var enter = await Do("send it", true, ["key return", "type \"third\"", "done"]);
            Check("a Yes goes through", questions.Count == 1 && (await Typed()).Contains("third"), $"{enter.End}, asked {string.Join(", ", questions)}, field \"{(await Typed()).ReplaceLineEndings("⏎")}\", {Took()} ms");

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
            foreach (var p in Process.GetProcessesByName("notepad")) using (p) p.Kill();

            KeyStore.Save("AQ.murmur-check-only"); var kept = KeyStore.Read(); KeyStore.Remove();
            Check("the key store keeps and forgets", kept == "AQ.murmur-check-only" && KeyStore.Read() is null, "Windows Credential Manager");

            if (Environment.GetEnvironmentVariable("MURMUR_CHECK_SPEECH") is { Length: > 0 } wav)
            {
                using var speech = new Speech();
                Took();
                await SpeechSetup.StartInstall(null, CancellationToken.None);
                Check("speech sets itself up", SpeechSetup.Ready, $"{SpeechSetup.Error}, {Took()} ms");
                var bytes = File.ReadAllBytes(wav);
                var audio = Enumerable.Range(0, (bytes.Length - 44) / 2).Select(i => BitConverter.ToInt16(bytes, 44 + i * 2) / 32768f).ToArray();
                var words = await speech.Transcribe(audio, CancellationToken.None);
                Check("speech becomes text", Router.Key(words).Contains("open notepad"), $"\"{words}\" from {audio.Length / 16000.0:0.0} s, {Took()} ms");
            }
        }
        catch (Exception e) { Check("no surprises", false, e.ToString()); }

        // The app itself: the bar, the Yes button, the talk key and stopping with the mouse.
        try
        {
            using var hands = new WinHands { Apps = await Apps.LoadAsync() };
            await hands.Open(hands.Find("Notepad")!, CancellationToken.None);
            var app = new Controller(Application.Current.Dispatcher);
            app.Start(); await Task.Delay(6000);
            Shot("settings");
            foreach (Window w in Application.Current.Windows) if (w is SettingsWindow) { w.Close(); break; }
            async Task<bool> Until(Func<bool> done, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { if (done()) return true; await Task.Delay(20); } return done(); }

            app.UseForCheck(new Script(["type \"dear Anna\"", "key return", "type \"bye\"", "done"]));
            app.Handle("write to Anna");
            var asked = await Until(() => app.YesAt is not null, 8000); await Task.Delay(400); Shot("question");
            var text = app.Question;
            if (app.YesAt is { } at) { SetCursorPos((int)at.X, (int)at.Y); mouse_event(0x2, 0, 0, 0, 0); mouse_event(0x4, 0, 0, 0, 0); }
            var went = await Until(() => app.Status == "Done", 8000);
            var fields = string.Join("|", (await hands.Fields(CancellationToken.None)).Select(f => f.Text)).ReplaceLineEndings("⏎");
            Check("a click on Yes lets it go on", asked && went && fields.Contains("dear Anna⏎bye"), $"asked \"{text}\", then \"{app.Status}\", field \"{fields}\"");

            app.UseForCheck(new Script(["type \"" + new string('y', 3000) + "\"", "done"]));
            app.Handle("type a lot"); await Task.Delay(1800);
            var running = app.Running;
            for (var n = 0; n < 12; n++) { mouse_event(0x1, 25, 6, 0, 0); await Task.Delay(15); }
            var stopped = await Until(() => !app.Running, 1500);
            Check("a firm mouse move stops it", running && stopped, $"running {running}, stopped {stopped}, says \"{app.Status}\"");

            await Task.Delay(500);
            keybd_event(0xA3, 0, 1, 0); await Task.Delay(700);
            var (heard, said) = (app.Listening, app.Status);
            Shot("talking");
            keybd_event(0xA3, 0, 3, 0); await Task.Delay(1500);
            Check("the talk key works", heard || said.Contains("microphone") || said.Contains("Speech is not set up"), $"listening {heard}, said \"{said}\", after letting go \"{app.Status}\"");
            app.Dispose();
        }
        catch (Exception e) { Check("the app itself", false, e.ToString()); }
        foreach (var p in Process.GetProcessesByName("notepad")) using (p) p.Kill();
        if (File.Exists(AppLog.FilePath)) File.Copy(AppLog.FilePath, Path.Combine(folder, "app.log"), true);
        log.Add($"{failed} failed"); File.WriteAllLines(Path.Combine(folder, "check.txt"), log);
        return failed;
    }
}
