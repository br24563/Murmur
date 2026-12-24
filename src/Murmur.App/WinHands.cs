// How it waits for windows, clicks and types follows OsmoDive's Engine.cs (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;

namespace Murmur.App;

/// <summary>The engine's hands on a real PC. It carries out steps that <see cref="Runner"/> has already checked.</summary>
internal sealed class WinHands : IHands, IDisposable
{
    public const string AdminText = "That app runs as administrator, so Windows blocks Murmur from controlling it.";

    // UI Automation calls must never wait on the UI thread, so it is made and used on worker threads.
    private readonly Screen screen = Task.Run(() => new Screen()).GetAwaiter().GetResult();
    /// <summary>The last few looks, so a step can only use controls from a look it was given.</summary>
    private readonly Dictionary<int, Shot> shots = [];
    /// <summary>Windows that were waited for once.</summary>
    private readonly HashSet<nint> awake = [];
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

    private Task<T> Off<T>(Func<T> read, CancellationToken token) => Task.Run(read, token);

    public async Task<Sight> Look(CancellationToken token)
    {
        var front = await InFront(token);
        var shot = await Off(() => screen.Scan(front), token);
        // A window that is still loading, or a browser that only now builds its list, shows almost nothing.
        if (!awake.Contains(front.Hwnd) && shot?.HasPage != true)
        {
            var limit = Young(front.AppPid) ? 8000 : 3000;
            var waited = Stopwatch.StartNew();
            while (waited.ElapsedMilliseconds < limit && shot?.HasPage != true)
            {
                await Task.Delay(200, token);
                shot = await Off(() => screen.Scan(front), token);
            }
        }
        if (awake.Count > 500) awake.Clear();
        awake.Add(front.Hwnd);
        number++;
        if (shot is null) return new(number, front.Name, front.Exe, []);
        shots[number] = shot; shots.Remove(number - 16);
        return new(number, front.Name, front.Exe, shot.Targets);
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
    public async Task<Target?> Focus(CancellationToken token) { var f = await InFront(token); return (await Off(() => screen.Focus(f), token))?.Target; }
    public async Task<IReadOnlyList<(Target Field, string Text)>> Fields(CancellationToken token)
    {
        var f = await InFront(token);
        return await Off(() => screen.Scan(f) is { } shot ? screen.Fields(shot) : [], token);
    }

    public bool IsFront(Sight sight) => shots.TryGetValue(sight.Id, out var shot) ? Front.Current() is { } f && f.Hwnd == shot.Front.Hwnd : Front.Current()?.Exe == sight.Exe;

    private void Same(Sight sight) { if (!IsFront(sight)) throw new Miss("The app in front changed."); }

    // ---- acting ----------------------------------------------------------------------------------------------------

    private static bool SameKind(string a, string b) =>
        a == b || (a is "menu" or "menuitem" && b is "menu" or "menuitem") || (a is "button" or "window button" && b is "button" or "window button");

    /// <summary>Buttons and links are pressed through Windows' accessibility interface. Fields and rows get a real click, so the cursor lands where a person would put it.</summary>
    public async Task<bool> Click(int index, Sight sight, CancellationToken token)
    {
        if (!shots.TryGetValue(sight.Id, out var shot) || index >= shot.Items.Count) return false;
        var item = shot.Items[index];
        var now = await Off(() => screen.Current(item.Element), token);
        if (now is null || !SameKind(now.Role, item.Target.Role) || now.Label != item.Target.Label) return false;
        token.ThrowIfCancellationRequested(); Same(sight);
        if (item.Target.Role is "button" or "window button" or "checkbox" or "radio" or "link" or "menuitem" or "menu" or "tab" && await Off(() => screen.Press(item), token)) return true;
        var point = new PointD(now.Rect.X + now.Rect.Width / 2, now.Rect.Y + now.Rect.Height / 2);
        var hit = await Off(() => screen.HitTest(item.Element, point, shot.Front), token);
        token.ThrowIfCancellationRequested(); Same(sight);
        switch (hit)
        {
            case Screen.Hit.Clear: Input.Click(point); return true;
            case Screen.Hit.Covered when await Off(() => screen.Press(item), token): return true;
            case Screen.Hit.Covered: throw new Miss($"“{Native.Prefix(item.Target.Label, 40)}” is covered by something.");
            default: throw new Miss("Another app covers that control.");
        }
    }

    public async Task Type(string text, Sight sight, bool fresh, CancellationToken token)
    {
        var front = await InFront(token);
        if (await Off(() => screen.Focus(front), token) is not { } focus) throw new Miss("Click into a text field first.");
        // A new search replaces the old one. Adding to it finds nothing.
        if (fresh && await Off(() => screen.OldSearch(front), token)) { Same(sight); Input.Keys(["ctrl", "a"], token); await Task.Delay(30, token); }
        else if (!text.Contains('\n') && focus.Target.Role != "password" && await Off(() => screen.SetEmpty(focus.Element, text), token)) return;
        await Input.Type(text, () => { token.ThrowIfCancellationRequested(); Same(sight); }, async () =>
        {
            // Enter and Tab can move the cursor, for example into a password field.
            Same(sight);
            if ((await Off(() => screen.Focus(front), token))?.Target.Role == "password") throw new Halt("I never type into password fields.");
        }, token);
    }

    public Task Press(IReadOnlyList<string> keys, CancellationToken token) { Input.Keys(keys, token); return Task.CompletedTask; }

    public async Task<bool> Scroll(int lines, Sight sight, CancellationToken token)
    {
        var front = await InFront(token);
        var r = Native.Rect(front.Hwnd);
        var before = await Off(() => screen.Layout(front), token);
        Same(sight);
        await Input.Scroll(lines, shots.TryGetValue(sight.Id, out var shot) ? shot.Window : new RectD(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), token);
        if (before is null) return true;
        await Task.Delay(180, token);
        return await Off(() => screen.Layout(front), token) != before;
    }

    public FoundApp? Find(string name) =>
        (Apps ?? throw new Halt("Murmur is still starting. Try again in a moment.")).Find(name) is { } f ? new(f.Entry.Name, f.Entry.Kind == "folder" ? null : f.Entry.Exe ?? "", f.Exact, f.Entry) : null;

    public Task Open(FoundApp app, CancellationToken token) => Apps!.Open((AppEntry)app.Entry!, token);

    /// <summary>Opens the address in the default browser and waits until the window or its title has changed and held still, at most three seconds.</summary>
    public async Task OpenPage(Uri page, CancellationToken token)
    {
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
