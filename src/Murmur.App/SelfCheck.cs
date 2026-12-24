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

    public static async Task<int> Run(string folder)
    {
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
                var count = (await Typed()).Count(c => c == 'x');
                await Task.Delay(500);
                Check("stopping stops typing", end.How == Ending.Kind.Stopped && count is > 0 and < 3000 && (await Typed()).Count(c => c == 'x') == count, $"{end}, {count} of 3000 typed, {Took()} ms");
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

        // The windows draw without an error. They are shown for the pictures.
        try
        {
            var app = new Controller(Application.Current.Dispatcher);
            app.OpenSettings(); await Task.Delay(2500); Shot("settings");
            app.Dispose();
            Check("settings open", true, "see settings.png");
        }
        catch (Exception e) { Check("settings open", false, e.ToString()); }
        if (File.Exists(AppLog.FilePath)) File.Copy(AppLog.FilePath, Path.Combine(folder, "app.log"), true);
        log.Add($"{failed} failed"); File.WriteAllLines(Path.Combine(folder, "check.txt"), log);
        return failed;
    }
}
