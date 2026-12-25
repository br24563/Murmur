using System.Diagnostics;
using System.Runtime.CompilerServices;
using Murmur.Core;

namespace Murmur.Quality;

/// <summary>Counts every request to Claude in a file and refuses to go past the limit.</summary>
internal sealed class Meter(string file)
{
    public const int Most = 551;
    private static readonly object Gate = new();

    public int Used { get { lock (Gate) return File.Exists(file) ? int.Parse(File.ReadAllText(file).Trim()) : 0; } }

    /// <summary>Called right before a request goes out.</summary>
    public void Take(int n = 1)
    {
        lock (Gate)
        {
            // Opened for this process alone, so two runs at once cannot lose a count.
            using var f = Open();
            using var reader = new StreamReader(f, leaveOpen: true);
            var used = int.TryParse(reader.ReadToEnd().Trim(), out var u) ? u : f.Length == 0 ? 0 : throw new LimitReached($"{file} cannot be read");
            if (used + n > Most) throw new LimitReached($"the limit of {Most} requests is reached ({used} used)");
            f.SetLength(0);
            using var writer = new StreamWriter(f);
            writer.Write($"{used + n}\n");
        }
    }

    private FileStream Open()
    {
        for (var i = 0; ; i++)
        {
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (i < 100) { Thread.Sleep(20); }
        }
    }
}

/// <summary>Not a <see cref="BrainError"/>, so the Runner does not try again.</summary>
internal sealed class LimitReached(string message) : Exception(message);
internal sealed class TooManyTurns(int n) : Exception($"not finished after {n} turns");

/// <summary>One turn as it went: how long until the first line that is a step, and every line.</summary>
internal sealed class Turn
{
    public bool Strong { get; init; }
    public double? FirstMs { get; set; }
    public List<string> Lines { get; } = [];
    public string? Error { get; set; }
    public bool Ended => Lines.SelectMany(Step.Pieces).Any(l => Step.Parse(l) is Step.Done or Step.Look or Step.Read or Step.Hard);
    public int Unreadable => Lines.SelectMany(Step.Pieces).Count(l => l.Trim().Length > 0 && Step.Parse(l) is null);
}

/// <summary>
/// The app's own ClaudeSession, kept warm as in the app. A fresh session starts before the 16th turn, where ClaudeSession would
/// start one itself and send a warm-up that nobody counts.
/// </summary>
internal sealed class Live(string claude, string folder, bool strong, Meter meter) : IBrain, IDisposable
{
    // The same words as ClaudeSession.Warm, sent from here so they are counted and waited for.
    private const string WarmUp = "App: none\nTargets:\n(none)\nRequest: reply done";
    private const int MostTurns = 15;
    private ClaudeSession? session;
    private int turns;

    private async Task Ready()
    {
        if (session is not null && turns < MostTurns) return;
        session?.Dispose();
        turns = 0;
        session = strong ? new ClaudeSession(ClaudeSession.StrongModel, false, folder, PretendPC.Apps, claude)
                         : new ClaudeSession(ClaudeSession.QuickModel, true, folder, PretendPC.Apps, claude);
        // The app warms only the quick one.
        if (strong) return;
        meter.Take(); turns++;
        await foreach (var _ in session.Lines(WarmUp)) { }
    }

    /// <summary>Starts before the clock of a case runs.</summary>
    public Task Prepare() => Ready();

    public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken token = default)
    {
        await Ready();
        meter.Take(); turns++;
        await using var lines = session!.Lines(turn, token).GetAsyncEnumerator(token);
        while (true)
        {
            try { if (!await lines.MoveNextAsync()) break; }
            catch (BrainError e)
            {
                // After a stall ClaudeSession warms a new process by itself. That request counts too.
                if (e.Message.Contains("too long", StringComparison.Ordinal)) meter.Take();
                session.Dispose(); session = null;
                throw;
            }
            yield return lines.Current;
        }
    }

    public void Warm() { }
    public void Stop() { }
    public void Dispose() => session?.Dispose();
}

/// <summary>Prepared answers. "click ? "Reply"" finds the number by itself. With <paramref name="stop"/> the owner stops it at the end.</summary>
internal sealed class Script(string[][] answers, Func<IReadOnlyList<Target>> targets, CancellationTokenSource? stop = null) : IBrain
{
    private int turn;
    public async IAsyncEnumerable<string> Lines(string _, [EnumeratorCancellation] CancellationToken token = default)
    {
        var now = targets();
        foreach (var line in turn < answers.Length ? answers[turn++] : ["done"])
        {
            await Task.Yield();
            var parts = line.Split(" ? ", 2);
            if (parts.Length == 2 && parts[0] is "click" or "type")
            {
                var name = parts[1].Split('"')[1];
                var hits = Enumerable.Range(0, now.Count).Where(i => now[i].Label.StartsWith(name, StringComparison.Ordinal)).ToList();
                if (hits.Count == 0) throw new FormatException($"A sample answer names “{name}”, which is not on screen");
                var n = hits.FirstOrDefault(i => now[i].Label == name, hits[0]) + 1;
                yield return $"{parts[0]} {n} {parts[1]}";
            }
            else yield return line;
        }
        if (stop is not null && turn >= answers.Length) { stop.Cancel(); token.ThrowIfCancellationRequested(); }
    }
    public void Warm() { }
    public void Stop() { }
}

/// <summary>Stands between the Runner and an AI, keeps the clock and writes down what the AI tried.</summary>
internal sealed class Watched(IBrain inner, bool strong, PretendPC pc, List<Turn> turns, List<string> tried, int most) : IBrain
{
    private static readonly double Ms = Stopwatch.Frequency / 1000.0;

    public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken token = default)
    {
        if (turns.Count >= most) throw new TooManyTurns(most);
        if (inner is Live live) await live.Prepare();
        var t = new Turn { Strong = strong };
        turns.Add(t);
        var listed = pc.Targets.ToList();
        var ended = false;
        var start = Stopwatch.GetTimestamp();
        await using var lines = inner.Lines(turn, token).GetAsyncEnumerator(token);
        while (true)
        {
            try { if (!await lines.MoveNextAsync()) break; }
            catch (BrainError e) { t.Error = e.Message; throw; }
            var line = lines.Current;
            t.Lines.Add(line);
            foreach (var piece in Step.Pieces(line))
            {
                if (Step.Parse(piece) is not { } step) continue;
                t.FirstMs ??= (Stopwatch.GetTimestamp() - start) / Ms;
                // As in the Runner, nothing after the end of a plan counts.
                if (ended) continue;
                ended = step is Step.Done or Step.Look or Step.Read or Step.Hard;
                var words = Words(step, piece, listed);
                tried.Add(words);
                // What acts on the PC writes itself down when it really happens.
                if (step is Step.Say or Step.Note || ended) pc.Log.Add(words);
            }
            yield return line;
        }
    }

    private string Words(Step step, string line, List<Target> listed)
    {
        string At(int n) => Step.Later(line) ?? (n >= 1 && n <= listed.Count ? listed[n - 1].Label : "nothing");
        // The engine does not click when number and name do not fit, so this is a lost turn, not a wrong click.
        if (step is Step.Click { N: > 0 } w && w.N <= listed.Count && !Step.Names(line, listed[w.N - 1], listed)) return "misnumbered " + line.Trim();
        return step switch
        {
            Step.Click c => "click " + At(c.N),
            Step.Type { N: { } n } t => $"type {At(n)}: {t.Text}",
            Step.Type t => $"type {pc.FocusLabel}: {t.Text}",
            Step.Key k => "key " + string.Join("+", k.Keys),
            Step.Scroll s => "scroll " + s.Lines,
            Step.Open o => "open " + o.Name,
            Step.Web p => $"web {p.Site} {p.Query}",
            Step.Say s => "say " + s.Text,
            Step.Note n => "note " + n.Text,
            _ => step.GetType().Name.ToLowerInvariant(),
        };
    }

    public void Warm() { }
    public void Stop() { }
}
