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
    /// <summary>What was typed lately and into which app, so a command cannot be typed in harmless pieces.</summary>
    private (string Exe, string Text) typed = ("", "");
    private double? lastYes;

    /// <summary>Changes the AI for the next request.</summary>
    public void Use(IBrain newFast, IBrain newStrong) { fast.Stop(); strong.Stop(); (fast, strong) = (newFast, newStrong); }

    private sealed class Job(string request, CancellationToken token)
    {
        public string Request { get; } = request;
        public CancellationToken Token { get; } = token;
        public readonly List<string> History = [], Searched = [];
        public string? Said;
        public bool Retyped, Doubted;
        /// <summary>The last step can have moved the keyboard: away from one control, or by a click on another.</summary>
        public (bool Can, Target? From, Target? Clicked) Moved;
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
        catch (Miss miss) { job.History.Add(Failed(miss)); }
        await Plan(job);
    }

    /// <summary>The reason can hold names from the screen, so it is quoted like them.</summary>
    private static string Failed(Miss miss) => "failed, try another way: " + Prompt.Quote(miss.Message, 160);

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
            bool started = false, ended = false, again = false, reading = false, harder = false, moved = false, scrolled = false;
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
                        if (++slips > 3) throw new Halt("I could not follow the AI's answer, so I stopped. Try again, or say it another way.");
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
                            selected = step is Step.Click k && place.Targets[k.N - 1].Role is "row" or "listitem" ? place.Targets[k.N - 1] : null;
                            try
                            {
                                if (await Perform(job, step, step is Step.Open or Step.Web ? null : place) is { } did) { history.Add(did); scrolled |= step is Step.Scroll s && did == $"scrolled {s.Lines}"; } else again = true;
                                if (round > 3) Show($"Step {history.Count}: {Text.Prefix(job.Request, 60)}");
                            }
                            catch (Miss miss) { lastMiss = miss.Message; history.Add(Failed(miss)); again = true; }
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
                if (written.Count == 0 || wordsOnly) throw new Halt("I could not follow the AI's answer, so I stopped. Try again, or say it another way.");
                wordsOnly = again = true;
                history.Add("stopped: the reply had words but no step. Write only step lines; give an answer as say \"...\" then done");
            }
            if (ended) return;
            if (!again && ++slips > 3) throw new Halt("The plan broke off part way, so I stopped. Check the screen.");
            if (harder)
            {
                if (brain == strong) throw new Halt("That is too hard for me in one go. Try asking for one part of it.");
                brain = strong; Show("Thinking harder");
            }
            // The same plan on the same screen again means it is stuck. A page that scrolled is not the same, also when it shows no controls.
            repeats = !scrolled && written.Count > 0 && written.SequenceEqual(before) && sight.Targets.SequenceEqual(listed) ? repeats + 1 : 0;
            before = written; listed = sight.Targets;
            if (repeats >= 2)
            {
                if (brain == strong) throw new Halt(lastMiss ?? "I was not getting any further, so I stopped. Try one smaller step.");
                brain = strong; repeats = 0; Show("Trying another way");
                history.Add("stuck: the same steps changed nothing, so find another way");
            }
            sight = moved ? await hands.Settle(job.Token) : await hands.Look(job.Token);
            if (reading) foreach (var line in await hands.Words(job.Token)) if (!text.Contains(line)) text.Add(line);
        }
        throw new Halt(lastMiss ?? "I ran out of tries, so I stopped. Check the screen, then ask for what is left.");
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
                job.Moved = (true, null, target);
                return await Click(c.N - 1, sight, token) ? $"clicked {target.Role} {Prompt.Quote(target.Label, 50)}" : null;
            case Step.Type t:
            {
                t = t with { Text = t.Text.Replace("\r\n", "\n").Replace('\r', '\n') };
                if (t.N is { } n)
                {
                    job.Moved = default;
                    var field = At(n, sight);
                    if (Safety.Secret(field)) throw new Halt(Safety.NoPassword);
                    if (await hands.Focus(token) != field)
                    {
                        if (!await Click(n - 1, sight, token)) return null;
                        for (var k = 0; k < 25 && (await hands.Focus(token))?.Role != field.Role; k++) await hands.Pause(15, token);
                    }
                }
                var focus = await Settled(job);
                if (focus is null || !(focus.IsField || focus.Role == "password")) throw new Miss("Click into a text field first.");
                if (!job.Retyped && Step.Retypes(t.Text, focus, job.Searched))
                {
                    job.Retyped = true;
                    return $"skipped typing {Prompt.Quote(t.Text, 40)}: it is already searched. The results may still be loading, so click the result by its name";
                }
                await Checked(Safety.Check(t, null, focus, sight.Exe, new([], [], Before(sight))), null, focus, sight, token);
                Front(sight, token);
                Typed(sight, t.Text);
                var fresh = job.History.LastOrDefault()?.StartsWith("typed", StringComparison.Ordinal) != true;
                await Pieces(job, t.Text, focus, sight, fresh);
                return $"typed {Text.Count(t.Text)} characters";
            }
            case Step.Key k:
            {
                // These go to the control that has the keyboard, so it must be known where that is.
                var focus = k.Keys[^1] is "return" or "space" or "delete" or "forwarddelete" || k.Keys[^1].Length == 1 ? await Settled(job) : await hands.Focus(token);
                var combo = string.Join("+", k.Keys);
                // One key at a time spells a command too.
                var letter = k.Keys.Count == 1 && focus?.IsField == true ? k.Keys[0] switch { "space" => " ", "delete" => "\b", { Length: 1 } c => c, _ => null } : null;
                if (letter is not null and not "\b" && Safety.Check(new Step.Type(null, letter), null, focus, sight.Exe, new([], [], Before(sight))) is Verdict.Deny no) throw new Halt(no.Text);
                var filled = combo != "ctrl+r" || Safety.Filled(await hands.Fields(token));
                var verdict = Safety.Check(step, null, focus, sight.Exe, new([], [], "", filled));
                string? detail = null;
                // Return in a message field can send it, so the question shows what goes where.
                if (verdict is Verdict.Confirm && k.Keys[^1] == "return")
                {
                    var fields = await hands.Fields(token);
                    if (Safety.RunsDanger(fields, focus, sight.Exe)) throw new Halt("That line is a dangerous shell command.");
                    if (focus is null || focus.IsField || Safety.Sends(focus.Label)) detail = Safety.SendDetail(fields, focus, Safety.RunsCode(sight.Exe) ? 300 : 60);
                }
                await Checked(verdict, detail, focus, sight, token);
                if (letter is not null) Typed(sight, letter);
                Front(sight, token);
                await hands.Press(k.Keys, token);
                if (k.Keys[^1] is "tab" or "return" or "escape" || k.Keys.Contains("alt")) job.Moved = (true, focus, null);
                return "pressed " + string.Join("+", k.Keys);
            }
            case Step.Scroll s:
                Front(sight, token);
                return await hands.Scroll(s.Lines, sight, token) ? $"scrolled {s.Lines}" : $"scrolled {s.Lines}, but the page did not move: that is its end";
        }
        return null;
    }

    /// <summary>
    /// Types a text whose check is done. A Tab goes out as a step of its own, and so does the first line break: apps say late that the keyboard
    /// moved, and what follows could land in a password field. If the first line break moves nothing, the field takes several lines.
    /// </summary>
    private async Task Pieces(Job job, string rest, Target focus, Sight sight, bool fresh)
    {
        var token = job.Token;
        var lines = false;
        while (true)
        {
            var cut = lines ? rest.IndexOf('\t') : rest.IndexOfAny(['\t', '\n']);
            if (cut < 0) { if (rest.Length > 0) await hands.Type(rest, sight, fresh, token); return; }
            var tab = rest[cut] == '\t';
            var piece = rest[..(tab ? cut : cut + 1)];
            rest = rest[(cut + 1)..];
            if (piece.Length > 0) await hands.Type(piece, sight, fresh, token);
            fresh = false;
            if (tab) { Front(sight, token); await hands.Press(["tab"], token); }
            job.Moved = (true, focus, null);
            if (rest.Length == 0) return;
            var now = await Settled(job) ?? throw new Miss("I can't tell where the cursor went, so I typed only the first part. Type into each field by its number.");
            if (Safety.Secret(now)) throw new Halt(Safety.NoPassword);
            var same = now.Role == focus.Role && now.Label == focus.Label;
            if (tab ? same && focus.Role != "textarea" || !now.IsField : !same) throw new Miss("The cursor did not go where the text needs it, so I typed only the first part. Type into each field by its number.");
            // The Yes was for the first field. One that runs code needs its own.
            if (!same && Safety.Check(new Step.Type(null, string.Join(" ", rest.Split('\n', '\t'))), null, now, sight.Exe) is not Verdict.Allow) throw new Miss("That field needs its own step. Type into it by its number.");
            focus = now; lines = !tab;
            Front(sight, token);
        }
    }

    /// <summary>
    /// Where the keyboard is. After a step that can move it, the answer is trusted once it has changed and held still, or has stayed for 0.6 s:
    /// apps report a move late, and until then name the old field.
    /// </summary>
    private async Task<Target?> Settled(Job job)
    {
        var (can, from, clicked) = job.Moved;
        job.Moved = default;
        var now = await hands.Focus(job.Token);
        if (!can || (clicked is not null && Safety.Same(now, clicked))) return now;
        if (clicked is not null) from = now;
        for (var n = 0; n < 6 && Safety.Same(now, from); n++) { await hands.Pause(100, job.Token); now = await hands.Focus(job.Token); }
        for (var n = 0; n < 5 && !Safety.Same(now, from); n++)
        {
            await hands.Pause(100, job.Token);
            var again = await hands.Focus(job.Token);
            if (Safety.Same(now, again)) break;
            now = again;
        }
        return now;
    }

    private static Target At(int n, Sight sight) => n >= 1 && n <= sight.Targets.Count ? sight.Targets[n - 1] : throw new Miss("That control is not on the list.");

    private async Task<bool> Click(int i, Sight sight, CancellationToken token)
    {
        var target = sight.Targets[i];
        if (Safety.Check(new Step.Click(i + 1), target, null, sight.Exe) is not Verdict.Allow || Safety.BesideCancel(target, sight.Targets))
        {
            // Now it is worth a closer look: what the window says decides if it asks, and what the question tells.
            var (was, words) = (await hands.Look(token), await hands.Words(token));
            var fields = await hands.Fields(token);
            if (Place(target, was) is not { } at) return false;
            var verdict = Safety.Check(new Step.Click(i + 1), target, null, sight.Exe, new(was.Targets, words));
            if (await Gate(With(verdict, Safety.Sends(target.Label) ? Safety.SendDetail(fields) : null), token))
            {
                await Unchanged(fields, words, token, async () =>
                {
                    var now = await hands.Look(token);
                    // The same place between the same neighbours. Else it can be the Delete of another row.
                    return Place(was.Targets[at], now) is { } still && Safety.Same(was.Targets[at], now.Targets[still]) && Near(was, at).SequenceEqual(Near(now, still));
                });
            }
        }
        Front(sight, token);
        // The hands read the control again and click only if it still has this name.
        return await hands.Click(i, sight, token);
    }

    /// <summary>Where this control is in a new look: the one in the same place, else the only one of that name.</summary>
    private static int? Place(Target target, Sight sight)
    {
        var all = Enumerable.Range(0, sight.Targets.Count).Where(i => sight.Targets[i].Role == target.Role && sight.Targets[i].Label == target.Label).ToList();
        var same = all.Where(i => Safety.Same(sight.Targets[i], target)).ToList();
        return same.Count > 0 ? same[0] : all.Count == 1 ? all[0] : null;
    }

    private static IEnumerable<string> Near(Sight sight, int i) => sight.Targets.Skip(Math.Max(0, i - 2)).Take(i - Math.Max(0, i - 2) + 3).Select(t => t.Role + " " + t.Label);

    private string Before(Sight sight) => typed.Exe == sight.Exe ? typed.Text : "";
    private void Typed(Sight sight, string text) => typed = (sight.Exe, Safety.Joined(Before(sight), text));

    private static Verdict With(Verdict verdict, string? detail) => detail is not null && verdict is Verdict.Confirm c ? new Verdict.Confirm(c.Text + " " + detail) : verdict;

    /// <summary>True when the owner was asked and said yes.</summary>
    private async Task<bool> Gate(Verdict verdict, CancellationToken token)
    {
        switch (verdict)
        {
            case Verdict.Allow: token.ThrowIfCancellationRequested(); return false;
            case Verdict.Confirm c:
                // The second half of a double click on Yes must not answer the next question.
                if (lastYes is { } last && clock() - last < 0.8) await hands.Pause(800, token);
                var yes = await Ask(c.Text, token);
                token.ThrowIfCancellationRequested();
                lastYes = clock();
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

    /// <summary>
    /// Asks if it must. Then the keyboard must still be where it was: always, because focus can jump into a password field at any time.
    /// After a question the window must also still say and hold the same.
    /// </summary>
    private async Task Checked(Verdict verdict, string? detail, Target? focus, Sight sight, CancellationToken token)
    {
        var asks = verdict is Verdict.Confirm;
        IReadOnlyList<(Target, string)> fields = asks ? await hands.Fields(token) : [];
        IReadOnlyList<string> words = asks ? await hands.Words(token) : [];
        await Gate(With(verdict, detail), token);
        Front(sight, token);
        if (asks) await Unchanged(fields, words, token);
        var now = await hands.Focus(token);
        if (asks ? !Safety.Same(now, focus) : now?.Role != focus?.Role || now?.Label != focus?.Label) throw new Miss("The text field changed before I could use it.");
    }

    /// <summary>What a Yes was given for must still be true. A big window is not always read to its end, so a difference is looked at twice.</summary>
    public static string Why = "";
    private async Task Unchanged(IReadOnlyList<(Target Field, string Text)> fields, IReadOnlyList<string> words, CancellationToken token, Func<Task<bool>>? still = null)
    {
        async Task<string?> Difference()
        {
            var now = await hands.Fields(token);
            var w2 = await hands.Words(token);
            string F(IEnumerable<(Target Field, string Text)> l) => string.Join(" ~ ", l.Select(f => $"{f.Field.Role} '{f.Field.Label}' {f.Text.Length}"));
            Why = $"fields before [{F(fields)}] now [{F(now)}]; only before [{string.Join(" ~ ", Safety.Stakes(words).Except(Safety.Stakes(w2)))}] only now [{string.Join(" ~ ", Safety.Stakes(w2).Except(Safety.Stakes(words)))}] lines {words.Count} then {w2.Count}";
            if (!fields.Select(f => (f.Field.Role, f.Field.Label, f.Text)).SequenceEqual(now.Select(f => (f.Field.Role, f.Field.Label, f.Text)))) return "The message changed while I was asking.";
            if (!Safety.Stakes(words).SequenceEqual(Safety.Stakes(await hands.Words(token)))) return "The window changed while I was asking.";
            return still is null || await still() ? null : "The screen changed while I was asking.";
        }
        if (await Difference() is null) return;
        await hands.Pause(150, token);
        if (await Difference() is { } what) { Why = "MISS " + what + " " + Why; throw new Miss(what); }
    }
}
