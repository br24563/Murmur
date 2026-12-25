using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Murmur.App;

/// <summary>
/// The part of --check-devices that is a new owner's first ten minutes: nothing set up, no AI and no microphone, as on GitHub's machine.
/// It opens the real windows, prints what they say, and checks that each message fits the bar.
/// </summary>
internal static class FirstUseCheck
{
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    private const byte RightCtrl = 0xA3;
    /// <summary>About three lines of the bar.</summary>
    private const int Short = 190;

    private static async Task<bool> Until(Func<bool> done, int ms) { for (var t = 0; t < ms; t += 50) { if (done()) return true; await Task.Delay(50); } return done(); }

    /// <summary>What a person can read in a window, top to bottom.</summary>
    private static List<string> Read(DependencyObject at)
    {
        var said = new List<string>();
        for (var n = 0; n < VisualTreeHelper.GetChildrenCount(at); n++)
        {
            var x = VisualTreeHelper.GetChild(at, n);
            if (x is UIElement { Visibility: not Visibility.Visible }) continue;
            if (x is TextBox { Text.Length: > 0 } b) said.Add(b.Text);
            else if (x is TextBlock t) { if (new System.Windows.Documents.TextRange(t.ContentStart, t.ContentEnd).Text is { Length: > 0 } s) said.Add(s); }
            else said.AddRange(Read(x));
        }
        return said;
    }

    public static async Task Run(Action<string, bool, string> check, Action<string> note, string folder)
    {
        if (Directory.Exists(SpeechSetup.ModelsFolder) || File.Exists(Path.Combine(Folders.Local, "settings.json"))) { note("NOT TESTED  first use: Murmur is set up on this PC"); return; }
        var app = new Controller(Application.Current.Dispatcher);
        SettingsWindow? Window() => Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault();
        async Task<string> Says(string when)
        {
            await Task.Delay(300);
            if (Window() is not { } w) return "";
            w.UpdateLayout();
            var said = string.Join(" | ", Read(w)); note($"      settings, {when}: {said}");
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32); picture.Render(w);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            using var file = File.Create(Path.Combine(folder, $"settings {when}.png")); png.Save(file);
            return said;
        }
        void Bar(string when, params string[] needs)
        {
            var s = app.Status;
            check($"the bar, {when}", app.Visible && s.Length is > 0 and <= Short && needs.All(n => s.Contains(n)), $"\"{s}\" ({s.Length} letters)");
        }
        async Task Hold() { keybd_event(RightCtrl, 0, 1, 0); await Until(() => app.Visible, 5000); await Task.Delay(100); keybd_event(RightCtrl, 0, 3, 0); }
        async Task Quiet() { app.Stop(); await Task.Delay(300); }
        try
        {
            app.Start();
            check("settings open at the first start", await Until(() => Window() is not null, 15_000), "");
            await Until(() => app.Setups.Count == 3, 30_000);
            var first = await Says("first start");
            check("settings say what speech and each AI need", first.Contains("Set up speech") && first.Contains(SpeechModels.Parakeet.SizeText) && first.Contains("claude auth login") && first.Contains("codex login"), app.Setups.Count + " AIs looked for");

            await Hold(); Bar("talk key before speech is set up", "Settings"); await Quiet();
            foreach (var (ai, need) in new[] { (Choice.Claude, "Claude Code"), (Choice.ChatGPT, "Codex"), (Choice.Gemini, "key") })
            {
                app.Pick(ai); await Quiet();
                if (app.Setups[ai] == Setup.Ready) { note($"NOT TESTED  a missing {ai}: it is set up here"); continue; }
                app.Handle("press the first button and tell me what happened"); await Until(() => !app.Running && app.Visible, 20_000);
                Bar($"a request with {ai} missing", need, "Settings"); await Quiet();
            }
            app.Pick(Choice.Claude);
            var bad = await app.SaveKey("hello"); check("a wrong key", !bad.Ok && bad.Line.Length <= Short, bad.Line);

            SpeechSetup.Pretend(new(SpeechStage.Downloading, 0)); await Says("download begins");
            SpeechSetup.Pretend(new(SpeechStage.Downloading, 0.4, 193_000_000, 482_000_000)); var half = await Says("download runs");
            check("a running download shows how far it is and can be stopped", half.Contains("193 of 482 MB") && half.Contains("Cancel") && !half.Contains("Set up speech"), "");
            await Hold(); Bar("talk key while speech is being set up", "still"); await Quiet();
            foreach (var stage in new[] { SpeechStage.Checking, SpeechStage.Unpacking, SpeechStage.Loading }) { SpeechSetup.Pretend(new(stage, 0.5)); await Says(stage.ToString().ToLowerInvariant()); }
            foreach (var why in new[] { SpeechSetup.StoppedText, SpeechSetup.RuntimeMessage, SpeechModels.Replaced, SpeechInstall.Why(new IOException("full", unchecked((int)0x80070070))), SpeechInstall.Why(new System.Net.Http.HttpRequestException()) })
            {
                SpeechSetup.Pretend(null, why); await Task.Delay(200);
                var said = Read(Window()!); check("settings show why speech is not set up, and the button to try again", said.Contains(why) && said.Contains("Set up speech"), why);
            }
            SpeechSetup.Pretend(null);

            // The real thing: at most a moment of it, then Cancel.
            var install = SpeechSetup.StartInstall(null, CancellationToken.None);
            await Until(() => install.IsCompleted || SpeechSetup.Installing is { Done: > 5_000_000 }, 30_000);
            if (!install.IsCompleted) { await Says("real download"); SpeechSetup.Cancel(); }
            try { await install.WaitAsync(TimeSpan.FromSeconds(10)); } catch (Exception e) when (e is Halt or OperationCanceledException or TimeoutException) { note($"      the real download ended with {e.GetType().Name}"); }
            var ended = await Says("real download ended"); check("a download that ended says why, and can be tried again", SpeechSetup.Error is { Length: > 0 } e2 && ended.Contains(e2) && ended.Contains("Set up speech"), SpeechSetup.Error ?? "nothing");

            // Files that only look installed, so the microphone is what is missing next.
            Directory.CreateDirectory(Path.GetDirectoryName(SpeechSetup.PathOf(SpeechModels.Parakeet, "x"))!);
            foreach (var f in SpeechModels.Parakeet.Files) File.WriteAllBytes(SpeechSetup.PathOf(SpeechModels.Parakeet, f), new byte[1000]);
            File.WriteAllText(SpeechSetup.PathOf(SpeechModels.Parakeet, SpeechModels.Marker), SpeechModels.Parakeet.Sha256);
            SpeechSetup.Pretend(null);
            var ready = await Says("speech ready"); check("settings say how to begin", ready.Contains("Hold right Ctrl, speak, and let go."), "");
            if (app.Microphones().Count > 0) note("NOT TESTED  no microphone: this PC has one");
            else { await Hold(); Bar("talk key without a microphone", "microphone", "Connect"); await Quiet(); }
        }
        finally
        {
            keybd_event(RightCtrl, 0, 3, 0);
            foreach (var w in Application.Current.Windows.OfType<SettingsWindow>().ToList()) w.Close();
            app.Dispose(); SpeechSetup.Pretend(null);
            if (Directory.Exists(SpeechSetup.ModelsFolder)) Directory.Delete(SpeechSetup.ModelsFolder, true);
            File.Delete(Path.Combine(Folders.Local, "settings.json"));
        }
    }
}
