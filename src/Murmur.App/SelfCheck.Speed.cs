using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;

namespace Murmur.App;

/// <summary>
/// The part of --check that keeps the time from letting go of the talk key to the first action, stage by stage. The numbers are printed, not judged:
/// they belong to the PC it runs on. The time the AI takes is pretended here (tools/quality measures it) and the microphone's comes from its constants.
/// </summary>
internal static partial class SelfCheck
{
    /// <summary>What tools/quality found for the first step of an ordinary request, so that what happens during it happens here too.</summary>
    private const int PretendThinkMs = 700;
    private const int SpeedRuns = 12;

    private static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    /// <summary>The real hands with a clock on every call.</summary>
    private sealed class Timed(IHands real) : IHands
    {
        public readonly List<(string What, long From, long To)> Calls = [];
        private async Task<T> Keep<T>(string what, Task<T> work, long from) { try { return await work; } finally { Calls.Add((what, from, Stopwatch.GetTimestamp())); } }
        private async Task Keep(string what, Task work, long from) { try { await work; } finally { Calls.Add((what, from, Stopwatch.GetTimestamp())); } }
        private static long Now => Stopwatch.GetTimestamp();
        public Task<Sight> Look(CancellationToken t) { var n = Now; return Keep("Look", real.Look(t), n); }
        public Task<Sight> Settle(CancellationToken t) { var n = Now; return Keep("Settle", real.Settle(t), n); }
        public Task<IReadOnlyList<string>> Words(CancellationToken t) { var n = Now; return Keep("Words", real.Words(t), n); }
        public Task<Target?> Focus(CancellationToken t) { var n = Now; return Keep("Focus", real.Focus(t), n); }
        public Task<IReadOnlyList<(Target Field, string Text)>> Fields(CancellationToken t) { var n = Now; return Keep("Fields", real.Fields(t), n); }
        public bool IsFront(Sight s) => real.IsFront(s);
        public Task<bool> Click(int i, Sight s, CancellationToken t) { var n = Now; return Keep("Click", real.Click(i, s, t), n); }
        public Task Type(string text, Sight s, bool fresh, CancellationToken t) { var n = Now; return Keep("Type", real.Type(text, s, fresh, t), n); }
        public Task Press(IReadOnlyList<string> keys, CancellationToken t) { var n = Now; return Keep("Press", real.Press(keys, t), n); }
        public Task<bool> Scroll(int lines, Sight s, CancellationToken t) { var n = Now; return Keep("Scroll", real.Scroll(lines, s, t), n); }
        public FoundApp? Find(string name) => real.Find(name);
        public Task Open(FoundApp app, CancellationToken t) { var n = Now; return Keep("Open", real.Open(app, t), n); }
        public Task OpenPage(Uri page, CancellationToken t) { var n = Now; return Keep("OpenPage", real.OpenPage(page, t), n); }
        public Task Pause(int ms, CancellationToken t) { var n = Now; return Keep("Pause", real.Pause(ms, t), n); }
    }

    /// <summary>A prepared AI with a clock: when it was asked and when its first step came.</summary>
    private sealed class Clocked(Script script) : IBrain
    {
        public long Asked, First;
        public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken token = default)
        {
            if (Asked == 0) Asked = Stopwatch.GetTimestamp();
            await foreach (var l in script.Lines(turn, token)) { if (First == 0) First = Stopwatch.GetTimestamp(); yield return l; }
        }
        public void Warm() { }
        public void Stop() { }
    }

    private static string Spread(IEnumerable<double> all)
    {
        var l = all.Order().ToList();
        return l.Count == 0 ? "none" : $"{l[l.Count / 2],5:0} ({l[0]:0} to {l[^1]:0})";
    }

    /// <summary>Runs one request several times and prints the middle time of each stage with the shortest and the longest.</summary>
    private static async Task Time(string name, string words, Func<int, string[]>? answer, Func<Task>? between = null)
    {
        var rows = new List<(double Router, double Look, double Think, double Checks, double Act, double All)>();
        var calls = new List<string>(); var bad = new List<string>();
        for (var n = 0; n < SpeedRuns + 1; n++)
        {
            var timed = new Timed(hands); var run = n;
            var ai = new Clocked(new Script(_ => answer?.Invoke(run) ?? ["done"]) { ThinkMs = PretendThinkMs });
            Input.FirstSent = 0;
            var began = Stopwatch.GetTimestamp();
            var ending = await new Runner(timed, ai, ai).Run(words);
            var match = Stopwatch.GetTimestamp(); _ = new Router().Match(words, 0); var router = Ms(match, Stopwatch.GetTimestamp());
            var act = timed.Calls.FirstOrDefault(c => c.What is "Click" or "Type" or "Press" or "Scroll" or "Open");
            if (ending.How != Ending.Kind.Done || act.What is null || (answer is null) != (ai.Asked == 0)) { bad.Add(ending.ToString()); continue; }
            // Pressing through Windows' accessibility interface sends no input. Then the action counts as done at its end.
            var sent = Input.FirstSent; if (sent == 0 || sent > act.To) sent = act.To;
            var look = timed.Calls.Where(c => c.What == "Look" && c.From < act.From).ToList();
            var looked = look.Sum(c => Ms(c.From, c.To));
            // The first run warms everything up.
            if (n > 0) rows.Add((router, looked, ai.Asked == 0 ? 0 : Ms(ai.Asked, ai.First), ai.Asked == 0 ? Ms(look[^1].To, act.From) : Ms(ai.First, act.From), Ms(act.From, sent), Ms(began, sent) - (ai.Asked == 0 ? 0 : Ms(ai.Asked, ai.First))));
            calls.Add(string.Join(" ", timed.Calls.Select(c => $"{c.What} {Ms(c.From, c.To):0}")));
            if (between is not null) await between(); else await Task.Delay(100);
        }
        Check($"speed: {name}", bad.Count == 0 && rows.Count > 0, bad.Count == 0 ? $"{rows.Count} runs, middle (shortest to longest) in ms, on {Environment.ProcessorCount} processors" : string.Join(" | ", bad));
        Note($"      local match {Spread(rows.Select(r => r.Router))} | first look {Spread(rows.Select(r => r.Look))} | checks before the step {Spread(rows.Select(r => r.Checks))} | the step until its first effect {Spread(rows.Select(r => r.Act))} | all but the AI {Spread(rows.Select(r => r.All))}");
        foreach (var c in calls.TakeLast(3)) Note("      calls: " + c);
    }

    private static float[] Audio(string wav)
    {
        var bytes = File.ReadAllBytes(wav);
        return Enumerable.Range(0, (bytes.Length - 44) / 2).Select(i => BitConverter.ToInt16(bytes, 44 + i * 2) / 32768f).ToArray();
    }

    private static async Task Speed()
    {
        await FirstLook();
        await ManyFolders();
        await OtherPlaces();
        Note($"      recording tail, from its constants: {Mic.ShortestTailMs} to {Mic.TailMs} ms, then the last buffer. There is no microphone here");
        if (Environment.GetEnvironmentVariable("MURMUR_CHECK_SPEECH") is { Length: > 0 } wav && SpeechSetup.Ready)
        {
            // The number of threads used before and now, twice each in turn, so that a slower moment of the PC hits both.
            var (all, now) = (AudioMath.Threads(Environment.ProcessorCount), Desktop.SpeechThreads(Environment.ProcessorCount, Native.Cores));
            Note($"      {Environment.ProcessorCount} processors, {Native.Cores} cores: {all} threads before, {now} now");
            foreach (var threads in new[] { all, now, all, now })
            {
                using var speech = new Speech { Threads = threads };
                foreach (var file in Directory.GetFiles(Path.GetDirectoryName(wav)!, "said*.wav").Order())
                {
                    var audio = Audio(file); var times = new List<double>(); var words = "";
                    for (var n = 0; n < 11; n++) { var c = Stopwatch.GetTimestamp(); words = await speech.Transcribe(audio, CancellationToken.None); if (n > 0) times.Add(Ms(c, Stopwatch.GetTimestamp())); }
                    Note($"      reading {audio.Length / 16000.0:0.0} s of speech with {threads} threads: {Spread(times)} ms, \"{Native.Prefix(words, 40)}\"");
                }
            }
        }
        else Skip("speed: speech", "no speech file or no model");

        var text = Path.Combine(Path.GetTempPath(), "murmur-speed.txt");
        File.WriteAllLines(text, Enumerable.Range(1, 5000).Select(n => $"Line {n} of a long text."));
        try
        {
            using (Process.Start("notepad.exe", text)) await Until(() => Front.Current()?.Title.Contains("murmur-speed") == true, 8000);
            await Time("a simple command without AI (scroll down, Notepad)", "scroll down", null);
            await Time("a request that types (Notepad)", "write hello", _ => ["type \"hello \"", "done"]);
        }
        finally { foreach (var p in Process.GetProcessesByName("notepad")) using (p) p.Kill(); File.Delete(text); }

        if (BrowserPath("msedge.exe") is not { } edge || Environment.GetEnvironmentVariable("MURMUR_CHECK_PAGE") is not { Length: > 0 } page) { Skip("speed: Edge", "no Edge or no page"); return; }
        using var server = new PageServer(page);
        var profile = Path.Combine(Path.GetTempPath(), "murmur-speed-" + Guid.NewGuid().ToString("N"));
        Process? first = null;
        try
        {
            Screen.EnableAppAccessibility();
            first = Process.Start(new ProcessStartInfo(edge, $"--user-data-dir=\"{profile}\" --no-first-run --no-default-browser-check --start-maximized http://localhost:{server.Port}/?show=form&run=1") { UseShellExecute = false });
            await Until(() => server.Value("1form", "ready") == "1" && Front.Current()?.Exe.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase) == true, 20000);
            await hands.Look(CancellationToken.None); await Task.Delay(1500);
            await Time("a simple command without AI (scroll down, Edge)", "scroll down", null);
            await Time("a request with one click (Edge)", "tick the gift wrap box", _ => ["click {checkbox Gift wrap}", "done"]);
            await Time("a request that types (Edge)", "put Oslo in the city", n => [$"type {{field {(n % 2 == 0 ? "City" : "Your name")}}} \"Oslo \"", "done"]);
        }
        finally
        {
            try { if (first is { HasExited: false }) { first.Kill(true); first.WaitForExit(5000); } } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { Note("closing Edge: " + e.Message); }
            try { Directory.Delete(profile, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>File Explorer shows its window before its files. The first look at a folder must have them, or a request starts with an empty list.</summary>
    private static async Task FirstLook()
    {
        var home = Path.Combine(Path.GetTempPath(), "Murmur first look");
        if (Directory.Exists(home)) { Skip("File Explorer: the first look", $"{home} is there already"); return; }
        var (small, big, empty) = (Path.Combine(home, "small"), Path.Combine(home, "big"), Path.Combine(home, "empty"));
        foreach (var f in new[] { small, big, empty }) Directory.CreateDirectory(f);
        foreach (var n in new[] { "apple", "banana", "cherry" }) File.WriteAllText(Path.Combine(small, n + ".txt"), n);
        for (var n = 0; n < 800; n++) File.WriteAllText(Path.Combine(big, $"file {n:000}.txt"), "");
        try
        {
            // Looks without a pause from the moment the window is there. Nothing may count as the whole page before the files are in it.
            using var eyes = await Task.Run(() => new Screen());
            var (seen, early) = (new List<string>(), 0);
            var places = new[] { small, big, empty, small, big, small, big, small, big, "shell:MyComputerFolder", "shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}", "shell:Downloads" };
            foreach (var place in places)
            {
                await hands.Open(new FoundApp("x", null, true, new AppEntry("x", "folder", place, null)), CancellationToken.None);
                var c = Stopwatch.GetTimestamp(); var steps = new List<string>(); var last = ""; var had = false; var mine = place.StartsWith(home);
                while (Ms(c, Stopwatch.GetTimestamp()) < (mine && place != empty ? 6000 : 2000) && !(had && mine))
                {
                    if (Front.Current() is not { } f || await Task.Run(() => eyes.Scan(f)) is not { } shot) continue;
                    var files = shot.Targets.Count(IsFile); had = files > 0;
                    if (mine && place != empty && Loaded(shot) && !had) early++;
                    var now = $"{(Loaded(shot) ? "whole" : "waits")} {shot.Targets.Count} controls, {files} files, rows {string.Join("/", shot.Targets.Where(t => t.Role is "listitem" or "row").Take(2).Select(t => Native.Prefix(t.Label, 14)))}";
                    if (now != last) steps.Add($"{Ms(c, Stopwatch.GetTimestamp()):0} ms: {now}");
                    last = now;
                }
                seen.Add($"{Path.GetFileName(place)} [{string.Join("; ", steps.Take(9))}]");
                await CloseFront();
            }
            Check("File Explorer: a window without its files does not count as loaded", early == 0, $"{early} looks did");
            foreach (var l in seen) Note("      " + l);

            var (without, times) = (0, new List<string>());
            foreach (var place in new[] { small, big, empty, small, big, small, big })
            {
                await hands.Open(new FoundApp("x", null, true, new AppEntry("x", "folder", place, null)), CancellationToken.None);
                var c = Stopwatch.GetTimestamp();
                var sight = await hands.Look(CancellationToken.None);
                var files = sight.Targets.Count(IsFile);
                if (place != empty && files == 0) without++;
                times.Add($"{Path.GetFileName(place)} {files} files in {Ms(c, Stopwatch.GetTimestamp()):0} ms");
                await CloseFront();
            }
            Check("File Explorer: the first look has the files", without == 0, $"{without} of 6 without; {string.Join(", ", times)}");
        }
        finally { try { Directory.Delete(home, true); } catch (IOException e) { Note("the first look folder stayed: " + e.Message); } }
    }

    /// <summary>
    /// Opens many folders the ways an owner does, and compares the first look with what the folder holds. Windows that opened before stay in between, so handles come back
    /// and File Explorer has old places to show. Prints every opening: the job log may be all there is to read.
    /// </summary>
    private static async Task ManyFolders()
    {
        var home = Path.Combine(Path.GetTempPath(), "Murmur many folders");
        if (Directory.Exists(home)) { Skip("File Explorer: many folders", $"{home} is there already"); return; }
        var (small, big, empty) = (Path.Combine(home, "small"), Path.Combine(home, "big"), Path.Combine(home, "empty"));
        foreach (var f in new[] { small, big, empty }) Directory.CreateDirectory(f);
        foreach (var n in new[] { "apple", "banana", "cherry" }) File.WriteAllText(Path.Combine(small, n + ".txt"), n);
        for (var n = 0; n < 3000; n++) File.WriteAllText(Path.Combine(big, $"file {n:0000}.txt"), "");
        static string Rows(Sight s) { var r = s.Targets.Where(t => t.Role is "listitem" or "row").Select(t => t.Label).ToList(); return $"{r.Count} rows {string.Join("/", r.Take(2).Select(l => Native.Prefix(l, 12)))}"; }
        bool Right(string place, Sight s)
        {
            var rows = s.Targets.Where(t => t.Role is "listitem" or "row").Select(t => t.Label).ToList();
            return place == empty ? rows.Count == 0 && s.Targets.Any(t => t.Role == "field") : rows.Count > 0 && rows.All(l => l.StartsWith("file ") == (place == big)) && (place == big || rows.Any(l => l.StartsWith("apple")));
        }
        var known = new HashSet<nint>(); var mine = new HashSet<nint>(); var (all, wrong, reused) = (0, 0, 0); var times = new List<double>(); var opens = new List<double>(); var again = new List<double>(); var lines = new List<string>();
        var ways = new[] { "closed", "closed", "beside", "owner", "closed", "beside", "owner" };
        var places = new[] { small, big, small, empty, big, "shell:Downloads", small, big, empty, "shell:MyComputerFolder" };
        var began = Stopwatch.StartNew();
        try
        {
            for (var n = 0; n < 48 && began.ElapsedMilliseconds < 90_000; n++)
            {
                // First plain ones, one window at a time, then with others left open.
                var (way, place) = (n < 12 ? "closed" : ways[n % ways.Length], n < 12 ? new[] { small, big, empty, small, big }[n % 5] : places[n % places.Length]);
                if (way == "closed" || mine.Count > 3) while (Front.Current() is { } f && mine.Remove(f.Hwnd)) await CloseFront();
                var before = Native.GetForegroundWindow();
                var there = OpenFolders(); using var watch = new Watch();
                // The owner's own double click does not wait for the window. He speaks once he sees it.
                if (way == "owner") { Apps.Shell(place); await Until(() => Front.Current() is { } f && !there.ContainsKey(f.Hwnd), 1500); }
                else await hands.Open(new FoundApp("x", null, true, new AppEntry("x", "folder", place, null)), CancellationToken.None);
                var took = watch.Ms; var opened = Native.GetForegroundWindow(); var title = Native.Title(opened);
                var c = Stopwatch.GetTimestamp();
                var sight = await hands.Look(CancellationToken.None);
                var ms = Ms(c, Stopwatch.GetTimestamp());
                var after = Native.GetForegroundWindow(); var old = !known.Add(after); mine.Add(after);
                var seen = watch.End();
                var line = $"{n} {way} (open {took:0} ms) {Path.GetFileName(place)}: {ms:0} ms, {Rows(sight)}, window {opened:x}{(after == opened ? "" : $" then {after:x}")}{(opened == before ? " SAME AS BEFORE" : "")}{(old ? " known" : "")}{(there.ContainsKey(after) ? " WAS THERE" : "")}, title \"{title}\" then \"{Native.Title(after)}\", address {Address(after)}";
                var ok = true;
                // A folder the owner opened a second time stays behind the window in front. Then he sees that one, and so must the look.
                if (way == "owner" && there.ContainsKey(after)) place = home + "\\" + there[after];
                if (place.StartsWith(home) && Directory.Exists(place)) ok = Right(place, sight);
                else { await Task.Delay(700); var late = await hands.Look(CancellationToken.None); ok = Rows(late) == Rows(sight); if (!ok) line += $", LATER {Rows(late)}"; }
                all++; if (old) reused++; if (ok) times.Add(ms); else wrong++; if (way != "owner") (there.ContainsKey(after) ? again : opens).Add(took);
                if (!ok) line += $"\n         before {before:x} of {string.Join(", ", there.Select(p => $"{p.Key:x} {p.Value}"))}\n         in front: {seen}";
                if (!ok)
                {
                    var last = "";
                    for (var w = Stopwatch.StartNew(); w.ElapsedMilliseconds < 1200;)
                    {
                        var look = await hands.Look(CancellationToken.None); var text = $"{Rows(look)} \"{Native.Title(Native.GetForegroundWindow())}\"";
                        if (text != last) line += $"; +{w.ElapsedMilliseconds} {text}"; last = text;
                    }
                }
                if (!ok) line += $"\n         at the end {Native.GetForegroundWindow():x} in front of {string.Join(", ", OpenFolders().Select(p => $"{p.Key:x} {p.Value}"))}";
                lines.Add((ok ? "      " : "      WRONG ") + line);
            }
            Check("File Explorer: the first look shows the folder that was opened", wrong == 0 && all > 0, $"{wrong} of {all} wrong, {reused} in a window handle seen before, the look {Spread(times)} ms, opening {Spread(opens)} ms, opening one that was open {Spread(again)} ms, {began.ElapsedMilliseconds / 1000} s in all");
            foreach (var l in lines) Note(l);
            // A window that is minimized, and a folder in a tab that is not the one in front.
            while (Front.Current() is { } f && mine.Remove(f.Hwnd)) await CloseFront();
            foreach (var way in new[] { "minimized", "in another tab", "minimized", "in another tab" })
            {
                await hands.Open(new FoundApp("x", null, true, new AppEntry("x", "folder", small, null)), CancellationToken.None);
                await hands.Look(CancellationToken.None); mine.Add(Native.GetForegroundWindow());
                Input.Keys(way == "minimized" ? ["win", "down"] : ["ctrl", "t"], CancellationToken.None); await Task.Delay(1200);
                var was = $"{Native.Title(Native.GetForegroundWindow())}, {Address(mine.Last())}";
                var c = Stopwatch.GetTimestamp();
                await hands.Open(new FoundApp("x", null, true, new AppEntry("x", "folder", small, null)), CancellationToken.None);
                var took = Ms(c, Stopwatch.GetTimestamp()); var sight = await hands.Look(CancellationToken.None); mine.Add(Native.GetForegroundWindow());
                Check($"File Explorer: a folder that is {way}", Right(small, sight), $"from \"{was}\", open {took:0} ms, {Rows(sight)}, \"{Native.Title(Native.GetForegroundWindow())}\"");
                while (Front.Current() is { } f && mine.Remove(f.Hwnd)) await CloseFront();
            }
        }
        finally
        {
            while (Front.Current() is { } f && mine.Remove(f.Hwnd)) await CloseFront();
            try { Directory.Delete(home, true); } catch (IOException e) { Note("the many folders stayed: " + e.Message); }
        }
    }

    /// <summary>Every visible File Explorer window with its title, the top one first.</summary>
    private static Dictionary<nint, string> OpenFolders()
    {
        var all = new Dictionary<nint, string>();
        Native.EnumWindows((h, _) => { if (Native.ClassName(h) == "CabinetWClass" && Native.IsWindowVisible(h)) all[h] = Native.Title(h).Replace(" - File Explorer", "") + (Native.Cloaked(h) ? " cloaked" : ""); return true; }, 0);
        return all;
    }

    /// <summary>Writes down each change of the window in front.</summary>
    private sealed class Watch : IDisposable
    {
        private readonly Stopwatch clock = Stopwatch.StartNew(); private readonly List<string> seen = []; private volatile bool over; private readonly Thread thread;
        public double Ms => clock.Elapsed.TotalMilliseconds;
        public Watch() { thread = new(() => { var last = ""; while (!over) { var h = Native.GetForegroundWindow(); var now = $"{h:x} {Native.ClassName(h)} {Native.Title(h)}"; if (now != last) seen.Add($"{clock.ElapsedMilliseconds} {now}"); last = now; Thread.Sleep(5); } }) { IsBackground = true }; thread.Start(); }
        public string End() { over = true; thread.Join(); return string.Join("; ", seen); }
        public void Dispose() => over = true;
    }

    /// <summary>What File Explorer itself says is open in this window, one for each tab.</summary>
    private static string Address(nint window)
    {
        var all = new List<string>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        for (var n = (int)shell.Windows().Count - 1; n >= 0; n--)
            try { dynamic w = shell.Windows().Item(n); if ((nint)(long)w.HWND == window) all.Add(((string)w.LocationURL).Split('/')[^1] + "|" + (string)w.LocationName); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { all.Add(e.GetType().Name); }
        return all.Count == 0 ? "none" : string.Join(" + ", all);
    }

    /// <summary>Whether Settings and a browser, which show new pages in the window they have, start with the old page too. Printed, not judged.</summary>
    private static async Task OtherPlaces()
    {
        static string Few(Sight s) => $"{s.Targets.Count} controls, {string.Join("/", s.Targets.Where(t => t.Role is not ("window button" or "menu" or "treeitem" or "tab")).Select(t => Native.Prefix(t.Label, 16)).TakeLast(5))}";
        async Task Compare(string what, Func<Task> open)
        {
            await open();
            var c = Stopwatch.GetTimestamp();
            var first = await hands.Look(CancellationToken.None); var ms = Ms(c, Stopwatch.GetTimestamp());
            await Task.Delay(1500);
            var late = await hands.Look(CancellationToken.None);
            Note($"      {what}: {(Few(first) == Few(late) ? "the same as later" : "OTHER THAN LATER")}, {ms:0} ms, \"{Native.Title(Native.GetForegroundWindow())}\" first {Few(first)}; later {Few(late)}");
        }
        foreach (var page in new[] { "display", "about", "sound", "display", "about", "sound" })
            await Compare("Settings " + page, async () => { Apps.Shell("ms-settings:" + page); await Until(() => Front.Current()?.Exe.Equals("SystemSettings.exe", StringComparison.OrdinalIgnoreCase) == true, 4000); });
        foreach (var p in Process.GetProcessesByName("SystemSettings")) using (p) p.Kill();
        if (BrowserPath("msedge.exe") is null || Environment.GetEnvironmentVariable("MURMUR_CHECK_PAGE") is not { Length: > 0 } file) return;
        using var server = new PageServer(file);
        var profile = Path.Combine(Path.GetTempPath(), "murmur-pages-" + Guid.NewGuid().ToString("N"));
        using var edge = Process.Start(new ProcessStartInfo(BrowserPath("msedge.exe")!, $"--user-data-dir=\"{profile}\" --no-first-run --no-default-browser-check --start-maximized http://localhost:{server.Port}/?show=notice&run=9") { UseShellExecute = false })!;
        await Task.Delay(5000); await hands.Look(CancellationToken.None);
        foreach (var show in new[] { "form", "far", "login", "form", "far", "login" })
            await Compare("web page " + show, async () =>
            {
                // As WinHands.OpenPage, but in this profile: the real one starts with questions.
                var (was, title) = (Native.GetForegroundWindow(), Native.Title(Native.GetForegroundWindow())); var c = Stopwatch.StartNew(); var (window, text, since) = (was, title, 0L);
                using (Process.Start(new ProcessStartInfo(BrowserPath("msedge.exe")!, $"--user-data-dir=\"{profile}\" http://localhost:{server.Port}/?show={show}&run=9") { UseShellExecute = false }))
                    while (c.ElapsedMilliseconds < 3000)
                    {
                        await Task.Delay(50); var now = Native.GetForegroundWindow(); var called = Native.Title(now);
                        if (now != window || called != text) { (window, text, since) = (now, called, c.ElapsedMilliseconds); continue; }
                        if (now != 0 && (now != was || called != title) && c.ElapsedMilliseconds >= 500 && c.ElapsedMilliseconds - since >= 250) return;
                    }
            });
        try { edge.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        await Task.Delay(500);
    }

    private static bool Loaded(Shot shot) => shot.HasPage;
    private static bool IsFile(Target t) => t.Role is "listitem" or "row" && System.Text.RegularExpressions.Regex.IsMatch(t.Label, "^(file [0-9]|apple|banana|cherry)");

    /// <summary>Closes the File Explorer window in front, which the check has just opened.</summary>
    private static async Task CloseFront()
    {
        if (Front.Current() is not { } f || !f.Exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || Native.ClassName(f.Hwnd) != "CabinetWClass") return;
        await Task.Delay(300);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        for (var n = (int)shell.Windows().Count - 1; n >= 0; n--)
            try { dynamic w = shell.Windows().Item(n); if ((nint)(long)w.HWND == f.Hwnd) w.Quit(); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        await Until(() => Front.Current()?.Hwnd != f.Hwnd, 2000);
    }
}
