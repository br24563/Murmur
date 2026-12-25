using System.Runtime.CompilerServices;

namespace Murmur.Core.Tests;

/// <summary>A pretend PC. It keeps a log of everything that would have happened.</summary>
internal sealed class PretendPC : IHands
{
    public string App = "Outlook", Exe = "olk.exe";
    public List<Target> Targets = [];
    public Target? Focused;
    public List<(Target, string)> Held = [];
    /// <summary>As on Windows, the first line is the window's title.</summary>
    public List<string> Screen = ["Inbox", "Welcome back"], Log = [];
    /// <summary>Two windows of one program differ only in this.</summary>
    public int Window = 1;
    public readonly List<int> Pauses = [];
    /// <summary>Runs each time the keyboard's place is read, with how often that was.</summary>
    public Action<int> OnFocus = _ => { };
    private readonly Dictionary<int, int> windows = [];
    private int focused;
    public Dictionary<string, FoundApp> Apps = [];
    public bool PageMoves = true;
    /// <summary>Runs after a step, to change the screen.</summary>
    public Action<string> After = _ => { };
    private int number;

    public Task<Sight> Look(CancellationToken t) { t.ThrowIfCancellationRequested(); windows[++number] = Window; return Task.FromResult(new Sight(number, App, Exe, Targets.ToList())); }
    public Task<Sight> Settle(CancellationToken t) => Look(t);
    public Task<IReadOnlyList<string>> Words(CancellationToken t) => Task.FromResult<IReadOnlyList<string>>(Screen.ToList());
    public Task<Target?> Focus(CancellationToken t) { OnFocus(++focused); return Task.FromResult(Focused); }
    public Task<IReadOnlyList<(Target Field, string Text)>> Fields(CancellationToken t) => Task.FromResult<IReadOnlyList<(Target, string)>>(Held.ToList());
    public bool IsFront(Sight s) => s.Exe == Exe && windows[s.Id] == Window;
    public Task<bool> Click(int i, Sight s, CancellationToken t)
    {
        if (!Targets.Contains(s.Targets[i])) return Task.FromResult(false);
        if (s.Targets[i].IsField || s.Targets[i].Role == "password") Focused = s.Targets[i];
        Did("click " + s.Targets[i].Label);
        return Task.FromResult(true);
    }
    public Task Type(string text, Sight s, bool fresh, CancellationToken t) => Did("type " + text);
    public Task Press(IReadOnlyList<string> keys, CancellationToken t) => Did("key " + string.Join("+", keys));
    public Task<bool> Scroll(int lines, Sight s, CancellationToken t) { Did("scroll " + lines); return Task.FromResult(PageMoves); }
    public FoundApp? Find(string name) => Apps.GetValueOrDefault(name.ToLowerInvariant());
    public Task Open(FoundApp a, CancellationToken t) { App = a.Name; Exe = a.Exe ?? "explorer.exe"; return Did("open " + a.Name); }
    public Task OpenPage(Uri page, CancellationToken t) => Did("page " + page.AbsoluteUri);
    public Task Pause(int ms, CancellationToken t) { t.ThrowIfCancellationRequested(); Pauses.Add(ms); if (late is { } l && (late = (l.Left - ms, l.Do)).Value.Left <= 0) { late = null; l.Do(); } return Task.CompletedTask; }
    /// <summary>Something that shows only after a while, as a browser reports a moved keyboard late.</summary>
    public void Later(int ms, Action act) => late = (ms, act);
    private (int Left, Action Do)? late;
    private Task Did(string s) { Log.Add(s); After(s); return Task.CompletedTask; }

    public void Install(string name, string exe) => Apps[name.ToLowerInvariant()] = new(name, exe, true);
}

/// <summary>An AI that gives prepared answers, one per turn.</summary>
internal sealed class ScriptedBrain(params string[][] answers) : IBrain
{
    private readonly Queue<string[]> left = new(answers);
    public readonly List<string> Turns = [];
    /// <summary>Breaks off after these turns' lines, as a lost connection does.</summary>
    public int[] Breaks = [];
    public async IAsyncEnumerable<string> Lines(string turn, [EnumeratorCancellation] CancellationToken token = default)
    {
        Turns.Add(turn);
        var n = Turns.Count;
        foreach (var l in left.Count > 0 ? left.Dequeue() : ["done"]) { await Task.Yield(); yield return l; }
        if (Breaks.Contains(n)) throw new BrainError("broke off");
    }
    public void Warm() { }
    public void Stop() { }
}

internal sealed class Bench
{
    public readonly PretendPC PC = new();
    public readonly ScriptedBrain Brain, Strong;
    public readonly Runner Runner;
    public readonly List<string> Questions = [];
    public readonly CancellationTokenSource Stop = new();
    public bool Answer;
    public Action Then = () => { };

    public Bench(ScriptedBrain brain, ScriptedBrain? strong = null)
    {
        Brain = brain; Strong = strong ?? new();
        Runner = new(PC, Brain, Strong) { Ask = (q, _) => { Questions.Add(q); Then(); return Task.FromResult(Answer); } };
    }
    public Bench(params string[][] answers) : this(new ScriptedBrain(answers)) { }
    public Task<Ending> Run(string words) => Runner.Run(words, Stop.Token);

    public static Target Button(string s) => new("button", s);
    public static Target Field(string s) => new("field", s);
    public static Ending Done(string? said = null) => new(Ending.Kind.Done, said);
    public static Ending Failed(string why) => new(Ending.Kind.Failed, why);
    public static readonly Ending Stopped = new(Ending.Kind.Stopped);
}
