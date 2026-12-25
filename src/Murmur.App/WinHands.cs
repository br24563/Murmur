// How it waits for windows, clicks and types follows OsmoDive's Engine.cs (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using FlaUI.Core.AutomationElements;

namespace Murmur.App;

/// <summary>The engine's hands on a real PC. It carries out steps that <see cref="Runner"/> has already checked.</summary>
internal sealed class WinHands : IHands, IDisposable
{
    public const string AdminText = "That app runs as administrator, so Windows blocks Murmur from controlling it.";

    // UI Automation calls must never wait on the UI thread, so it is made and used on worker threads.
    private readonly Screen screen = Task.Run(() => new Screen()).GetAwaiter().GetResult();
    /// <summary>The last few looks, so a step can only use controls from a look it was given.</summary>
    private readonly Dictionary<int, Shot> shots = [];
    /// <summary>Windows that were waited for once, since when they show what they show, and whether that is a web page.</summary>
    private readonly Dictionary<nint, (long Since, bool Page)> awake = [];
    private int number;

    public Apps? Apps { get; set; }
    /// <summary>The last app in front that was not Murmur.</summary>
    public nint LastApp { get; set; }

    public void Dispose() => screen.Dispose();

    // ---- looking ---------------------------------------------------------------------------------------------------

    /// <summary>Murmur's own windows, the taskbar, Start and search are never the thing to control: go back to the last app.</summary>
    public void StepAside()
    {
        var front = Native.GetForegroundWindow();
        if (LastApp != 0 && (front == 0 || Native.Pid(front) == Environment.ProcessId || Front.IsShell(front))) Native.Raise(LastApp);
    }

    private async Task<Front> InFront(CancellationToken token)
    {
        if (Front.Current() is null) StepAside();
        for (var n = 0; n < 25 && Front.Current() is null; n++) await Task.Delay(20, token);
        var front = Front.Current() ?? throw new Halt("Click the app you want me to use, then try again.");
        if (Native.Blocked(front.Pid) || (front.AppPid != front.Pid && Native.Blocked(front.AppPid))) throw new Halt(AdminText);
        return front;
    }

    internal static readonly System.Collections.Concurrent.ConcurrentQueue<string> Trace = new();
    private static void T(string s) => Trace.Enqueue($"{Environment.TickCount64 % 100000} {s}");
    private Task<T> Off<T>(Func<T> read, CancellationToken token) => Task.Run(read, token);

    public async Task<Sight> Look(CancellationToken token)
    {
        var (front, shot) = await See(token);
        // Another window came to the front during the look, such as a folder that is just opening: that one counts.
        for (var n = 0; n < 3 && Front.Current() is { } now && now.Hwnd != front.Hwnd; n++) (front, shot) = await See(token);
        if (awake.Count > 500) awake.Clear();
        // Chrome's own dialogs come in the same window, and hide the page while they are open.
        var page = shot?.WebReady == true;
        if (!awake.TryGetValue(front.Hwnd, out var old) || old.Page != page) awake[front.Hwnd] = (Environment.TickCount64, page);
        number++;
        if (shot is null) return new(number, front.Name, front.Exe, []);
        shots[number] = shot; shots.Remove(number - 16);
        return new(number, front.Name, front.Exe, shot.Targets);
    }

    /// <summary>Reads the window in front, and waits for it when it is new and shows nothing yet. Ends early when another one comes to the front.</summary>
    private async Task<(Front Front, Shot? Shot)> See(CancellationToken token)
    {
        var front = await InFront(token);
        var shot = await Off(() => screen.Scan(front), token);
        // A window that is still loading, or a browser that only now builds its list, shows almost nothing.
        if (!awake.ContainsKey(front.Hwnd) && shot?.HasPage != true)
        {
            // File Explorer always runs, so the age of its program says nothing about the window.
            var limit = shot?.Folder == true || Young(front.AppPid) ? 8000 : 3000;
            var waited = Stopwatch.StartNew(); long? bars = null;
            while (waited.ElapsedMilliseconds < limit && shot?.HasPage != true && (Front.Current() is not { } now || now.Hwnd == front.Hwnd))
            {
                if (shot is not null && Loading.BarsOnly(shot.Folder, shot.Targets) && waited.ElapsedMilliseconds - (bars ??= waited.ElapsedMilliseconds) >= Loading.FilesMs) break;
                await Task.Delay(200, token);
                shot = await Off(() => screen.Scan(front), token);
            }
        }
        return (front, shot);
    }

    private static bool Young(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return (DateTime.Now - p.StartTime).TotalSeconds < 15; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Quick checks until the screen holds still, for at most 1.2 s, then one full look.</summary>
    public async Task<Sight> Settle(CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        await Task.Delay(Settling.FirstMs, token);
        Glance? last = null;
        var front = Front.Current();
        var agreed = 0;
        while (clock.ElapsedMilliseconds < Settling.Most)
        {
            var now = Front.Current();
            // A new window came to the front, such as a dialog: check that one from the start.
            if (now?.Hwnd != front?.Hwnd) { front = now; last = null; agreed = 0; }
            var next = front is null ? null : await Off(() => screen.Check(front), token);
            if (last is not null && next is not null)
            {
                agreed = Settling.Steady(last, next) ? agreed + 1 : 0;
                if (agreed >= Settling.Needed(last, next)) break;
            }
            last = next;
            await Task.Delay(Settling.EveryMs, token);
        }
        return await Look(token);
    }

    public async Task<IReadOnlyList<string>> Words(CancellationToken token) { var f = await InFront(token); return await Off(() => screen.Words(f), token); }
    public async Task<Target?> Focus(CancellationToken token) => (await At(await InFront(token), 400, token))?.Target;
    public async Task<IReadOnlyList<(Target Field, string Text)>> Fields(CancellationToken token)
    {
        var f = await InFront(token);
        return await Off(() => screen.Scan(f) is { } shot ? screen.Fields(shot) : [], token);
    }

    public bool IsFront(Sight sight) => shots.TryGetValue(sight.Id, out var shot) ? Front.Current() is { } f && f.Hwnd == shot.Front.Hwnd : Front.Current()?.Exe == sight.Exe;

    private void Same(Sight sight) { if (!IsFront(sight)) throw new Miss("The app in front changed."); }

    // ---- where the cursor is ---------------------------------------------------------------------------------------

    /// <summary>
    /// Set by a step that can move the cursor, until its effect was seen. A browser tells late where the cursor is, a busy page much later,
    /// so an answer that did not change says nothing. <paramref name="To"/> is the field that was clicked. Otherwise the cursor must be seen
    /// somewhere else than <paramref name="From"/>; with neither, only a click into a field ends the doubt.
    /// </summary>
    private sealed record Doubt(AutomationElement? From, AutomationElement? To, int Touches);
    private Doubt? doubt;

    /// <summary>Call right before a step that can move the cursor.</summary>
    private async Task Moving(Front front, CancellationToken token)
    {
        var from = doubt is null ? (await Off(() => screen.Focus(front), token))?.Element : null;
        doubt = new(from, null, Input.Touches);
    }

    /// <summary>
    /// The control that has the keyboard. Null when a step may still be moving the cursor and the window has a password field:
    /// then nothing is typed until a field is clicked. That click is safe, because Windows and browsers take clicks and letters in order.
    /// </summary>
    private async Task<(Target Target, AutomationElement Element)?> At(Front front, int ms, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var now = await Off(() => screen.Focus(front), token);
            // The owner's own click or key also ends the doubt.
            if (doubt is not { } d || d.Touches != Input.Touches) { doubt = null; return now; }
            if (now is { } n && (d.To ?? d.From) is { } known && Arrival.Seen(d.To is not null, await Off(() => Screen.Same(n.Element, known), token))) { doubt = null; return now; }
            if (clock.ElapsedMilliseconds >= ms)
            {
                if (await Off(() => screen.HasPassword(front), token)) return null;
                doubt = null;
                return now;
            }
            await Task.Delay(20, token);
        }
    }

    /// <summary>Right before letters go out. No answer counts as a password field.</summary>
    private async Task NoPassword(CancellationToken token)
    {
        for (var n = 0; ; n++)
        {
            var inside = await Off(screen.InPassword, token);
            if (inside == false) return;
            if (inside == true) throw new Halt("I never type into password fields.");
            if (n == 5) throw new Miss(LostText);
            await Task.Delay(40, token);
        }
    }

    private const string LostText = "I can't tell where the cursor is, so I typed no further. Use type with the number of the field.";

    // ---- acting ----------------------------------------------------------------------------------------------------

    private static bool SameKind(string a, string b) =>
        a == b || (a is "menu" or "menuitem" && b is "menu" or "menuitem") || (a is "button" or "window button" && b is "button" or "window button");

    /// <summary>Buttons and links are pressed through Windows' accessibility interface. Fields and rows get a real click, so the cursor lands where a person would put it.</summary>
    public async Task<bool> Click(int index, Sight sight, CancellationToken token)
    {
        if (!shots.TryGetValue(sight.Id, out var shot) || index >= shot.Items.Count) return false;
        var item = shot.Items[index];
        // Chrome ignores a click in the first half second of a dialog, in case it was meant for what is under it.
        if (awake.TryGetValue(shot.Front.Hwnd, out var seen) && !seen.Page && 600 - (Environment.TickCount64 - seen.Since) is > 0 and var left)
            await Task.Delay((int)left, token);
        var now = await Off(() => screen.Current(item.Element), token);
        if (now is null || !SameKind(now.Role, item.Target.Role) || now.Label != item.Target.Label) return false;
        token.ThrowIfCancellationRequested(); Same(sight);
        await Moving(shot.Front, token);
        token.ThrowIfCancellationRequested(); Same(sight);
        if (item.Target.Role is "button" or "window button" or "checkbox" or "radio" or "link" or "menuitem" or "menu" or "tab" && await Off(() => screen.Press(item), token)) return true;
        var point = new PointD(now.Rect.X + now.Rect.Width / 2, now.Rect.Y + now.Rect.Height / 2);
        var hit = await Off(() => screen.HitTest(item.Element, point, shot.Front), token);
        token.ThrowIfCancellationRequested(); Same(sight);
        switch (hit)
        {
            case Screen.Hit.Clear:
                Input.Click(point, token: token);
                T($"click {item.Target.Role} '{item.Target.Label}' at {point.X:0},{point.Y:0}, title '{Native.Title(shot.Front.Hwnd)}'");
                if (item.Target.IsField || item.Target.Role == "password")
                {
                    doubt = new(null, item.Element, Input.Touches);
                    await At(shot.Front, 600, token);
                    { var f = await Off(() => screen.Focus(shot.Front), token); T($"after click: focus {f?.Target.Role} '{f?.Target.Label}', same {(f is { } ff ? Screen.Same(ff.Element, item.Element) : null)}, doubt {doubt is not null}"); }
                }
                return true;
            case Screen.Hit.Covered when await Off(() => screen.Press(item), token): return true;
            case Screen.Hit.Covered: throw new Miss($"“{Native.Prefix(item.Target.Label, 40)}” is covered by something.");
            default: throw new Miss("Another app covers that control.");
        }
    }

    public async Task Type(string text, Sight sight, bool fresh, CancellationToken token)
    {
        var front = await InFront(token);
        if (await At(front, 400, token) is not { } focus) throw new Miss("Click into a text field first.");
        T($"type {text.Length}: focus {focus.Target.Role} '{focus.Target.Label}' at {focus.Target.Rect.X:0},{focus.Target.Rect.Y:0}, doubt {doubt is not null}, fresh {fresh}, title '{Native.Title(front.Hwnd)}'");
        // A new search replaces the old one. Adding to it finds nothing.
        if (fresh && await Off(() => screen.OldSearch(front), token)) { Same(sight); Input.Keys(["ctrl", "a"], token); await Task.Delay(30, token); }
        else if (!text.Contains('\n') && focus.Target.Role != "password" && await Off(() => screen.SetEmpty(focus.Element, text), token)) return;
        var field = focus.Element;
        var strict = await Off(() => screen.HasPassword(front), token);
        var lead = new TypingLead { Strict = strict };
        async Task<int?> Length() => await Off(() => screen.Length(field), token);
        void Lost() { if (lead.Lost) throw new Miss(LostText); }
        await NoPassword(token);
        // Text that is selected goes when the first letter arrives.
        lead.Restart(0, await Length() - await Off(() => screen.Selected(field), token), Environment.TickCount64); Lost();
        await Input.Type(text, async () => { await NoPassword(token); token.ThrowIfCancellationRequested(); Same(sight); }, async (key, sent) =>
        {
            // Enter and Tab can move the cursor, for example into a password field.
            Same(sight);
            var (web, lines) = await Off(() => screen.Kind(field), token);
            if (key == '\t' ? web || !lines : !lines)
            {
                doubt = new(field, null, Input.Touches);
                if (await At(front, key == '\t' ? 800 : 250, token) is not { } next) throw new Miss(LostText);
                await NoPassword(token);
                // Enter in a one-line field of a page sends it. What comes next may be another page, with a password field.
                if (web && key != '\t') throw new Miss("Enter ended that field, so the text after it was not typed. Look, then type the rest where it belongs.");
                field = next.Element;
            }
            lead.Restart(sent, await Length(), Environment.TickCount64); Lost();
        }, async sent =>
        {
            while (lead.Behind(sent, await Length(), Environment.TickCount64)) { await Task.Delay(15, token); Same(sight); }
            Lost();
        }, strict, token);
        { var f = await Off(() => screen.Focus(front), token); T($"typed: focus {f?.Target.Role} '{f?.Target.Label}', field length {await Length()}, strict {strict}, lost {lead.Lost}"); }
    }

    public async Task Press(IReadOnlyList<string> keys, CancellationToken token)
    {
        if (Cursor.Moves(keys))
        {
            var before = Native.GetForegroundWindow();
            var front = await InFront(token);
            // Enter in a native text area only makes a new line.
            if (!(keys is ["return"] && doubt is null && await Off(() => screen.Focus(front) is { } f && screen.Kind(f.Element) is (false, true), token))) await Moving(front, token);
            token.ThrowIfCancellationRequested();
            if (Native.GetForegroundWindow() != before) throw new Miss("The app in front changed.");
        }
        Input.Keys(keys, token);
    }

    public async Task<bool> Scroll(int lines, Sight sight, CancellationToken token)
    {
        var front = await InFront(token);
        var r = Native.Rect(front.Hwnd);
        var before = await Off(() => screen.Layout(front), token);
        Same(sight);
        await Input.Scroll(lines, shots.TryGetValue(sight.Id, out var shot) ? shot.Window : new RectD(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), token);
        if (before is null) return true;
        // Pages glide, and some start late. Wait until it moved and stands still, so that the next scroll is not measured in the middle of this one.
        var clock = Stopwatch.StartNew();
        var last = before;
        while (clock.ElapsedMilliseconds < (last == before ? 700 : 1500))
        {
            await Task.Delay(80, token);
            var now = await Off(() => screen.Layout(front), token);
            if (now is null) continue;
            if (now == last && now != before) return true;
            last = now;
        }
        return last != before;
    }

    public FoundApp? Find(string name) =>
        (Apps ?? throw new Halt("Murmur is still starting. Try again in a moment.")).Find(name) is { } f ? new(f.Entry.Name, f.Entry.Kind == "folder" ? null : f.Entry.Exe ?? "", f.Exact, f.Entry) : null;

    public Task Open(FoundApp app, CancellationToken token) => Apps!.Open((AppEntry)app.Entry!, token);

    /// <summary>Opens the address in the default browser and waits until the window or its title has changed and held still, at most three seconds.</summary>
    public async Task OpenPage(Uri page, CancellationToken token)
    {
        if (Front.Current() is { } old) await Moving(old, token);
        var (was, title) = (Native.GetForegroundWindow(), Native.Title(Native.GetForegroundWindow()));
        Apps.Shell(page.AbsoluteUri);
        var clock = Stopwatch.StartNew();
        var (window, text, since) = (was, title, 0L);
        while (clock.ElapsedMilliseconds < 3000)
        {
            await Task.Delay(50, token);
            var now = Native.GetForegroundWindow(); var called = Native.Title(now);
            if (now != window || called != text) { (window, text, since) = (now, called, clock.ElapsedMilliseconds); continue; }
            if (now != 0 && (now != was || called != title) && clock.ElapsedMilliseconds >= 500 && clock.ElapsedMilliseconds - since >= 250) return;
        }
    }

    public Task Pause(int milliseconds, CancellationToken token) => Task.Delay(milliseconds, token);
}
