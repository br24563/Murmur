using System.Diagnostics;

namespace Murmur.Core;

/// <summary>How a request ended. <paramref name="Text"/> is what the AI said last, or why it failed.</summary>
public sealed record Ending(Ending.Kind How, string? Text = null)
{
    public enum Kind { Done, Stopped, Failed }
}

/// <summary>Carries out one request at a time: look at the screen, ask the AI for steps, check each one, do it, look again.</summary>
public sealed class Runner(IHands hands, IBrain fast, IBrain strong, Func<double>? clock = null)
{
    public const int MostRounds = 40;
    public const double MostSeconds = 600;

    /// <summary>Shows a short line while it works.</summary>
    public Action<string> Show { get; set; } = _ => { };
    /// <summary>Asks the owner. Nothing risky happens unless this gives true.</summary>
    public Func<string, CancellationToken, Task<bool>> Ask { get; set; } = (_, _) => Task.FromResult(false);
    /// <summary>The last requests and how they ended, for "no, the other one". Memory only.</summary>
    public IReadOnlyList<string> Talk => talk;

    private readonly Func<double> clock = clock ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    private readonly Router router = new();
    private readonly List<string> talk = [];
    private IBrain fast = fast, strong = strong;
    private int number;

    /// <summary>Changes the AI for the next request.</summary>
    public void Use(IBrain newFast, IBrain newStrong) { fast.Stop(); strong.Stop(); (fast, strong) = (newFast, newStrong); }

    private sealed class Job(string request, CancellationToken token)
    {
        public string Request { get; } = request;
        public CancellationToken Token { get; } = token;
        public readonly List<string> History = [], Searched = [];
        public string? Said;
        public bool Retyped, Doubted;
    }

    /// <summary>Cancel the token to stop. That also ends an open question.</summary>
    public async Task<Ending> Run(string request, CancellationToken token = default)
    {
        var job = new Job(request, token);
        Ending ending;
        try
        {
            await CarryOut(job);
            ending = new(Ending.Kind.Done, job.Said);
        }
        catch (OperationCanceledException) { ending = new(Ending.Kind.Stopped); }
        catch (Exception e) when (e is Miss or Halt or BrainError)
        {
            ending = token.IsCancellationRequested ? new(Ending.Kind.Stopped) : new(Ending.Kind.Failed, e.Message);
        }
        Remember(job, ending);
        return ending;
    }

    private void Remember(Job job, Ending ending)
    {
        if (Router.Clean(job.Request).Equals("stop", StringComparison.OrdinalIgnoreCase)) return;
        var how = ending.How switch { Ending.Kind.Done => "done", Ending.Kind.Stopped => "the owner stopped it", _ => "failed: " + Prompt.Quote(ending.Text ?? "", 100) };
        var did = string.Join("; ", job.History.TakeLast(6).Select(h => Prompt.Cut(h, 90)));
        talk.Add($"#{++number} Owner: {Text.Prefix(job.Request, 200)}{(did.Length > 0 ? " | You: " + did : "")}{(job.Said is { } s ? " | You said: " + Prompt.Quote(s, 160) : "")} ({how})");
        if (talk.Count > 6) talk.RemoveAt(0);
    }

    // ---- one request -----------------------------------------------------------------------------------------------

    private async Task CarryOut(Job job)
    {
        job.Token.ThrowIfCancellationRequested();
        try
        {
            switch (router.Match(job.Request, clock()))
            {
                case Local.Stop: throw new OperationCanceledException();
                case Local.Steps local:
                    foreach (var step in local.Items)
                        // Opening needs no control list. Everything else works on the app that is in front now.
                        if (await Perform(job, step, step is Step.Open or Step.Web ? null : await hands.Look(job.Token)) is { } did) job.History.Add(did);
                    return;
                case Local.ClickLabel click:
                    var sight = await hands.Look(job.Token);
                    if (Router.Find(click.Label, sight.Targets) is { } i && await Perform(job, new Step.Click(i + 1), sight) is { } done) { job.History.Add(done); return; }
                    break;
            }
        }
        catch (Miss miss) { job.History.Add("failed, try another way: " + miss.Message); }
        await Plan(job);
    }

    private async Task Plan(Job job)
    {
        Show("Thinking");
        var sight = await hands.Look(job.Token);
        var history = job.History;
        List<string> text = [], before = [];
        IReadOnlyList<Target> listed = [];
        int repeats = 0, slips = 0;
        var wordsOnly = false;
        string? lastMiss = null;
        var brain = fast;
        var began = clock();
        for (var round = 1; round <= MostRounds; round++)
        {
            if (clock() - began > MostSeconds) throw new Halt("That took over 10 minutes, so I stopped.");
            var turn = Prompt.Turn(sight.App, sight.Targets, job.Request, Prompt.Recent(history), text, talk);
            List<string> written = [];
            bool started = false, ended = false, again = false, reading = false, harder = false, moved = false;
            Target? selected = null;
            try
            {
                await foreach (var raw in Step.Pieces(brain.Lines(turn, job.Token)))
                {
                    job.Token.ThrowIfCancellationRequested();
                    var line = raw.Trim();
                    // The rest of an answer is read but never run once the plan has ended.
                    if (again || ended || line.Length == 0 || line.StartsWith("```", StringComparison.Ordinal)) continue;
                    written.Add(line);
                    if (Step.Parse(line) is not { } step)
                    {
                        // Words before the first step are ignored. After it, an unreadable line stops this plan.
                        if (!started) continue;
                        if (++slips > 3) throw new Halt("I got a plan I could not read, so I stopped.");
                        history.Add("stopped: a line was not a step"); again = true;
                        continue;
                    }
                    started = true;
                    var place = sight;
                    if (Step.Later(line) is { } name)
                    {
                        // A control the plan expects after the screen changed is found by its name.
                        if (await ByName(name, step is Step.Type, sight, moved, job.Token) is not { } found)
                        {
                            history.Add($"no single control named {Prompt.Quote(name, 40)} is on screen now, so look and use its number"); again = true;
                            continue;
                        }
                        place = found.Sight;
                        step = step is Step.Type t ? new Step.Type(found.Index + 1, t.Text) : new Step.Click(found.Index + 1);
                    }
                    else if (step is Step.Click c)
                    {
                        if (c.N < 1 || c.N > sight.Targets.Count) { history.Add($"failed: there is no control {c.N} on the list"); again = true; continue; }
                        if (!Step.Names(line, sight.Targets[c.N - 1], sight.Targets)) { history.Add($"stopped: control {c.N} did not have the name you gave"); again = true; continue; }
                    }
                    switch (step)
                    {
                        case Step.Done:
                            // A click on a row may only select it, so "open" is not done until the screen shows it.
                            if (selected is { } row && Step.Opens(job.Request))
                            {
                                var now = await hands.Settle(job.Token);
                                if (now.App == sight.App && !Step.Reacted(row, sight.Targets, now.Targets))
                                {
                                    if (job.Doubted) throw new Halt($"I clicked “{Text.Prefix(row.Label, 40)}”, but nothing opened.");
                                    job.Doubted = again = true;
                                    history.Add($"the click on row {Prompt.Quote(row.Label, 40)} changed nothing: it may only be selected. If it is open already, write done. Else open it another way, such as key return");
                                    break;
                                }
                            }
                            ended = true;
                            break;
                        case Step.Look: again = true; break;
                        case Step.Read: again = reading = true; break;
                        case Step.Hard: again = harder = true; break;
                        case Step.Note n: history.Add("note: " + Prompt.Quote(n.Text, 600)); break;
                        case Step.Say s: job.Said = s.Text; Show(s.Text); break;
                        default:
                            moved = true;
                            selected = step is Step.Click k && place.Targets[k.N - 1].Role == "row" ? place.Targets[k.N - 1] : null;
                            try
                            {
                                if (await Perform(job, step, step is Step.Open or Step.Web ? null : place) is { } did) history.Add(did); else again = true;
                                if (round > 3) Show($"Step {history.Count}: {Text.Prefix(job.Request, 60)}");
                            }
                            catch (Miss miss) { lastMiss = miss.Message; history.Add("failed, try another way: " + miss.Message); again = true; }
                            break;
                    }
                }
            }
            catch (BrainError)
            {
                // What was done is in the history, so a new turn can go on from here.
                if (++slips > 2) throw;
                again = started = true;
            }
            job.Token.ThrowIfCancellationRequested();
            if (!started)
            {
                // A fast model sometimes answers in a sentence. It gets one more turn.
                if (written.Count == 0 || wordsOnly) throw new Halt("I got a plan I could not read, so I stopped.");
                wordsOnly = again = true;
                history.Add("stopped: the reply had words but no step. Write only step lines; give an answer as say \"...\" then done");
            }
            if (ended) return;
            if (!again && ++slips > 3) throw new Halt("The plan broke off part way, so I stopped. Check the screen.");
            if (harder)
            {
                if (brain == strong) throw new Halt("That one is too hard for now.");
                brain = strong; Show("Thinking harder");
            }
            // The same plan on the same screen again means it is stuck.
            repeats = written.Count > 0 && written.SequenceEqual(before) && sight.Targets.SequenceEqual(listed) ? repeats + 1 : 0;
            before = written; listed = sight.Targets;
            if (repeats >= 2)
            {
                if (brain == strong) throw new Halt(lastMiss ?? "I was not getting any further, so I stopped.");
                brain = strong; repeats = 0; Show("Trying another way");
                history.Add("stuck: the same steps changed nothing, so find another way");
            }
            sight = moved ? await hands.Settle(job.Token) : await hands.Look(job.Token);
            if (reading) foreach (var line in await hands.Words(job.Token)) if (!text.Contains(line)) text.Add(line);
        }
        throw new Halt(lastMiss ?? "I ran out of tries, so I stopped.");
    }

    /// <summary>
    /// Waits up to about a second and a half for one clear match. A control that was already there before the last step counts only
    /// once the screen has changed, so the old window's Send is never taken for the new one's.
    /// </summary>
    private async Task<(Sight Sight, int Index)?> ByName(string name, bool typing, Sight old, bool moved, CancellationToken token)
    {
        var had = Step.Matches(name, old.Targets, typing).Count > 0;
        for (var n = 0; n < 10; n++)
        {
            if (n > 0) await hands.Pause(150, token);
            var now = await hands.Look(token);
            if (Step.Matches(name, now.Targets, typing) is not [var i]) continue;
            var harmless = Safety.Check(new Step.Click(i + 1), now.Targets[i], null, now.Exe) is Verdict.Allow;
            if (!moved || Step.Fresh(had, !now.Same(old), typing, n > 1, harmless)) return (now, i);
        }
        return null;
    }

    // ---- one step --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every step that acts goes through here, and through <see cref="Gate"/> right before it runs.
    /// Gives what was done, or null when the control was no longer there and nothing was done.
    /// </summary>
    private async Task<string?> Perform(Job job, Step step, Sight? sight)
    {
        var token = job.Token;
        token.ThrowIfCancellationRequested();
        switch (step)
        {
            case Step.Open o:
                var app = hands.Find(o.Name) ?? throw new Miss($"I can't find an app called {o.Name}.");
                await Gate(Safety.CheckOpen(app.Name, app.Exe, app.Exact ? o.Name : null, job.Request), token);
                await hands.Open(app, token);
                return "opened " + Prompt.Quote(app.Name, 40);
            case Step.Web w:
                var page = Sites.Url(w.Site, w.Query) ?? throw new Miss("I can't open that site.");
                if (w.Site.Contains('.') && Safety.SaidAddress(w.Site, job.Request) is null) throw new Miss("I only open addresses the owner says. Use web google with their words.");
                await Gate(Safety.CheckWeb(w.Site, w.Query, job.Request), token);
                await hands.OpenPage(page, token);
                if (w.Query.Length > 0) job.Searched.Add(w.Query);
                return w.Query.Length == 0 ? "opened " + w.Site : $"searched {w.Site} for {Prompt.Quote(w.Query, 60)}";
        }
        if (sight is null) throw new Miss("No app is in front.");
        switch (step)
        {
            case Step.Click c:
                var target = At(c.N, sight);
                return await Click(c.N - 1, sight, token) ? $"clicked {target.Role} {Prompt.Quote(target.Label, 50)}" : null;
            case Step.Type t:
            {
                if (t.N is { } n)
                {
                    var field = At(n, sight);
                    if (field.Role == "password") throw new Halt("I never type into password fields.");
                    if (await hands.Focus(token) != field)
                    {
                        if (!await Click(n - 1, sight, token)) return null;
                        for (var k = 0; k < 25 && (await hands.Focus(token))?.Role != field.Role; k++) await hands.Pause(15, token);
                    }
                }
                var focus = await hands.Focus(token);
                if (focus is null || !(focus.IsField || focus.Role == "password")) throw new Miss("Click into a text field first.");
                if (!job.Retyped && Step.Retypes(t.Text, focus, job.Searched))
                {
                    job.Retyped = true;
                    return $"skipped typing {Prompt.Quote(t.Text, 40)}: it is already searched. The results may still be loading, so click the result by its name";
                }
                if (await Gate(Safety.Check(step, null, focus, sight.Exe), token)) await Unchanged(focus, sight, token);
                Front(sight, token);
                await hands.Type(t.Text, sight, job.History.LastOrDefault()?.StartsWith("typed", StringComparison.Ordinal) != true, token);
                return $"typed {Text.Count(t.Text)} characters";
            }
            case Step.Key k:
            {
                var focus = await hands.Focus(token);
                // Return in a message field can send it, so the question shows what goes where.
                var sending = k.Keys[^1] == "return" && focus is not null && Safety.Body(focus);
                var detail = sending ? Safety.SendDetail(await hands.Fields(token)) : null;
                if (await Gate(With(Safety.Check(step, null, focus, sight.Exe), detail), token))
                {
                    await Unchanged(focus, sight, token);
                    if (sending && Safety.SendDetail(await hands.Fields(token)) != detail) throw new Miss("The message changed while I was asking.");
                }
                Front(sight, token);
                await hands.Press(k.Keys, token);
                return "pressed " + string.Join("+", k.Keys);
            }
            case Step.Scroll s:
                Front(sight, token);
                return await hands.Scroll(s.Lines, sight, token) ? $"scrolled {s.Lines}" : $"scrolled {s.Lines}, but the page did not move: that is its end";
        }
        return null;
    }

    private static Target At(int n, Sight sight) => n >= 1 && n <= sight.Targets.Count ? sight.Targets[n - 1] : throw new Miss("That control is not on the list.");

    private async Task<bool> Click(int i, Sight sight, CancellationToken token)
    {
        var target = sight.Targets[i];
        var sends = Safety.Sends(target.Label);
        var detail = sends ? Safety.SendDetail(await hands.Fields(token)) : null;
        if (await Gate(With(Safety.Check(new Step.Click(i + 1), target, null, sight.Exe), detail), token)
            && sends && Safety.SendDetail(await hands.Fields(token)) != detail) throw new Miss("The message changed while I was asking.");
        Front(sight, token);
        // The hands read the control again and click only if it still has this name.
        return await hands.Click(i, sight, token);
    }

    private static Verdict With(Verdict verdict, string? detail) => detail is not null && verdict is Verdict.Confirm c ? new Verdict.Confirm(c.Text + " " + detail) : verdict;

    /// <summary>True when the owner was asked and said yes.</summary>
    private async Task<bool> Gate(Verdict verdict, CancellationToken token)
    {
        switch (verdict)
        {
            case Verdict.Allow: token.ThrowIfCancellationRequested(); return false;
            case Verdict.Confirm c:
                var yes = await Ask(c.Text, token);
                token.ThrowIfCancellationRequested();
                return yes ? true : throw new Halt("Okay, I left that.");
            case Verdict.Deny d: throw new Halt(d.Text);
            default: throw new Halt("I could not check that step, so I stopped.");
        }
    }

    private void Front(Sight sight, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!hands.IsFront(sight)) throw new Miss("The app in front changed.");
    }

    /// <summary>After a question: the keyboard must still be where it was.</summary>
    private async Task Unchanged(Target? focus, Sight sight, CancellationToken token)
    {
        Front(sight, token);
        var now = await hands.Focus(token);
        if (now?.Role != focus?.Role || now?.Label != focus?.Label) throw new Miss("The text field changed while I was asking.");
    }
}
