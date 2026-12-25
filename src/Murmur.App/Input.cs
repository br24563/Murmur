// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Murmur.Core;
using static Murmur.App.Native;

namespace Murmur.App;

/// <summary>The only place that creates mouse and keyboard events (the Windows twin of Input.swift). Points are physical pixels.</summary>
internal static class Input
{
    /// <summary>
    /// Marks Murmur's own events. The hooks skip only these: keys that other tools inject (PowerToys or AutoHotkey
    /// remaps, dictation) count as the owner's.
    /// </summary>
    public static readonly nint Tag = (nint)0x05D1_7E00;

    public static PointD Pointer => GetCursorPos(out var p) ? new PointD(p.X, p.Y) : new PointD(0, 0);

    // ---- the owner's own keys ----------------------------------------------------------------------------------

    private static int touches;

    /// <summary>Called by the hook thread on every real key press or click of the owner, before the UI hears of it.</summary>
    public static void OwnerTouched() => Interlocked.Increment(ref touches);
    public static int Touches => Volatile.Read(ref touches);

    private static bool ModifiersDown() => Desktop.HeldModifiers.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);

    private const string LetGo = "Let go of Ctrl, Alt, Shift and the Windows key, then try again.";

    /// <summary>
    /// Injected Enter, Tab or a click would pick up a Ctrl, Alt, Shift or Windows key the owner still holds (the talk key
    /// is right Ctrl), so input waits until they are up. The UI keeps running meanwhile. A key press or click by the owner
    /// while it waits means they took over.
    /// </summary>
    private static void WaitForModifiers(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!ModifiersDown()) return;
        var since = Volatile.Read(ref touches);
        var clock = Stopwatch.StartNew();
        var ui = Dispatcher.FromThread(Thread.CurrentThread);
        while (ModifiersDown())
        {
            token.ThrowIfCancellationRequested();
            if (Volatile.Read(ref touches) != since) throw new OperationCanceledException("The owner took over.");
            if (clock.Elapsed > TimeSpan.FromSeconds(20)) throw new Halt(LetGo);
            if (ui is null || !Pump(ui, 15)) Thread.Sleep(15);
        }
        token.ThrowIfCancellationRequested();
        if (Volatile.Read(ref touches) != since) throw new OperationCanceledException("The owner took over.");
    }

    /// <summary>Lets the UI thread work for a few milliseconds. False when it cannot (the dispatcher is busy laying out).</summary>
    private static bool Pump(Dispatcher ui, int ms)
    {
        if (ui.HasShutdownStarted) return false;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Send, ui) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        try
        {
            timer.Start();
            Dispatcher.PushFrame(frame);
            return true;
        }
        catch (InvalidOperationException) { return false; }
        finally { timer.Stop(); }
    }

    /// <summary>The same wait without blocking: for async callers that hold the request's token.</summary>
    public static async Task Ready(CancellationToken token)
    {
        if (!ModifiersDown()) return;
        var since = Volatile.Read(ref touches);
        var clock = Stopwatch.StartNew();
        while (ModifiersDown())
        {
            if (Volatile.Read(ref touches) != since) throw new OperationCanceledException("The owner took over.");
            if (clock.Elapsed > TimeSpan.FromSeconds(20)) throw new Halt(LetGo);
            await Task.Delay(15, token);
        }
        if (Volatile.Read(ref touches) != since) throw new OperationCanceledException("The owner took over.");
    }

    private static void Send(CancellationToken token, params INPUT[] inputs)
    {
        if (inputs.Length == 0) return;
        WaitForModifiers(token);
        SendNow(inputs);
    }

    /// <summary>When the first input since the last 0 went out. Only the check sets it back, to keep the time.</summary>
    internal static long FirstSent;

    /// <summary>Sends at once, even while the owner holds a modifier. Only for blank keys, Alt taps and mouse moves, which mean the same with one.</summary>
    private static void SendNow(params INPUT[] inputs)
    {
        if (inputs.Length == 0) return;
        if (FirstSent == 0) FirstSent = Stopwatch.GetTimestamp();
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        // UIPI blocks input to apps that run as administrator without an error, so that case is checked before any step.
        if (sent == inputs.Length) return;
        // Only part of it went in: let go of what went down, or a Ctrl or a mouse button stays pressed.
        var held = new List<INPUT>();
        foreach (var i in inputs.Take((int)sent))
        {
            if (i.type != INPUT_KEYBOARD) { if (i.u.mi.dwFlags is MOUSEEVENTF_LEFTDOWN or MOUSEEVENTF_RIGHTDOWN) held.Add(Mouse(i.u.mi.dwFlags << 1)); else if (i.u.mi.dwFlags is MOUSEEVENTF_LEFTUP or MOUSEEVENTF_RIGHTUP) held.Clear(); }
            else if ((i.u.ki.dwFlags & KEYEVENTF_KEYUP) == 0) { var up = i; up.u.ki.dwFlags |= KEYEVENTF_KEYUP; held.Add(up); }
            else held.RemoveAll(h => h.u.ki.wVk == i.u.ki.wVk && h.u.ki.wScan == i.u.ki.wScan);
        }
        if (held.Count > 0) SendInput((uint)held.Count, held.ToArray(), Marshal.SizeOf<INPUT>());
        throw new Halt("Windows refused the input event.");
    }

    private static INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) => new()
    {
        type = INPUT_MOUSE,
        u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags, dwExtraInfo = Tag } },
    };

    private static INPUT Key(ushort vk, bool up, ushort scan = 0, uint extra = 0) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = (up ? KEYEVENTF_KEYUP : 0) | extra, dwExtraInfo = Tag } },
    };

    /// <summary>A move to a desktop point. Absolute input is 0 to 65535 across the whole virtual desktop.</summary>
    private static INPUT MoveTo(PointD p)
    {
        double vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        double vw = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN) - 1), vh = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN) - 1);
        var x = (int)Math.Round((p.X - vx) * 65535 / vw);
        var y = (int)Math.Round((p.Y - vy) * 65535 / vh);
        return Mouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, x, y);
    }

    public static void Click(PointD p, int count = 1, bool right = false, CancellationToken token = default)
    {
        // With the buttons swapped in Windows, its "left" event is the owner's right button.
        var (down, up) = right != (GetSystemMetrics(SM_SWAPBUTTON) != 0) ? (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP) : (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP);
        var list = new List<INPUT> { MoveTo(p) };
        for (int n = 0; n < Math.Max(1, count); n++) { list.Add(Mouse(down)); list.Add(Mouse(up)); }
        Send(token, list.ToArray());
    }

    // ---- keys --------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, ushort> Named = new()
    {
        ["ctrl"] = 0x11, ["alt"] = 0x12, ["shift"] = 0x10, ["win"] = 0x5B,
        ["return"] = 0x0D, ["tab"] = 0x09, ["space"] = 0x20, ["delete"] = 0x08, ["escape"] = 0x1B, ["forwarddelete"] = 0x2E,
        ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
    };

    /// <summary>US layout codes, used only when the owner's layout has no key for the character.</summary>
    private static readonly Dictionary<char, ushort> Oem = new()
    {
        ['='] = 0xBB, ['-'] = 0xBD, [']'] = 0xDD, ['['] = 0xDB, ['\''] = 0xDE, [';'] = 0xBA, [','] = 0xBC, ['/'] = 0xBF, ['.'] = 0xBE, ['\\'] = 0xDC, ['`'] = 0xC0,
    };

    // Arrows, Home, End, Page Up, Page Down, Insert, Delete, the Windows keys, right Ctrl and right Alt sit on the extended part of the keyboard.
    private static readonly HashSet<ushort> Extended = new() { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C, 0xA3, 0xA5 };

    public static ushort Code(string name)
    {
        if (Named.TryGetValue(name, out var vk)) return vk;
        if (name.Length >= 2 && name[0] == 'f' && int.TryParse(name[1..], out var f) && f is >= 1 and <= 12) return (ushort)(0x70 + f - 1);
        if (name.Length == 1)
        {
            var c = name[0];
            if (c is >= 'a' and <= 'z') return (ushort)char.ToUpperInvariant(c);
            if (c is >= '0' and <= '9') return c;
            var scan = VkKeyScanW(c);
            if (scan != -1) return (ushort)(scan & 0xFF);
            if (Oem.TryGetValue(c, out var oem)) return oem;
        }
        throw new Halt("Unknown key.");
    }

    private static INPUT Press(ushort vk, bool up)
    {
        var scan = (ushort)MapVirtualKeyW(vk, 0);
        return Key(vk, up, scan, Extended.Contains(vk) ? KEYEVENTF_EXTENDEDKEY : 0);
    }

    /// <summary>A key with its modifiers, from Core key names: modifiers first, the key last.</summary>
    public static void Keys(IReadOnlyList<string> keys, CancellationToken token = default)
    {
        if (keys.Count == 0) throw new Halt("Unknown key.");
        var codes = keys.Select(Code).ToList();
        var list = new List<INPUT>();
        foreach (var c in codes) list.Add(Press(c, false));
        for (int i = codes.Count - 1; i >= 0; i--) list.Add(Press(codes[i], true));
        Send(token, list.ToArray());
    }

    /// <summary>
    /// Types text as Unicode characters, so the keyboard layout does not matter. Line breaks and tabs are real keys, and <c>afterKey</c> checks focus after each one that more text follows.
    /// <c>keepUp</c> gets the letters sent so far, and waits when the app is behind; <paramref name="strict"/> asks it after every group.
    /// Small groups with a short gap let a stop land between them. Browsers, terminals and Electron apps drop characters that come
    /// too fast, so they get smaller groups (<see cref="Desktop.TypingPace"/>).
    /// </summary>
    public static async Task Type(string text, Func<Task> stillOk, Func<char, int, Task> afterKey, Func<int, Task> keepUp, bool strict, CancellationToken token)
    {
        var (batch, gap) = Desktop.TypingPace(Front.Current()?.Exe);
        var group = new List<INPUT>();
        int sent = 0, looked = 0;
        async Task Flush()
        {
            if (group.Count == 0) return;
            // The look takes a moment, in which the owner may press Ctrl: Enter would become Ctrl+Enter.
            do { await Ready(token); await stillOk(); } while (ModifiersDown());
            token.ThrowIfCancellationRequested();   // letting go of the talk key can take a while
            SendNow(group.ToArray());
            sent += group.Count / 2;
            group.Clear();
        }
        var units = text.Replace("\r\n", "\n");
        for (var n = 0; n < units.Length; n++)
        {
            var c = units[n];
            // Never between the two halves of an emoji.
            if (group.Count >= batch * 2 && !char.IsLowSurrogate(c))
            {
                await Flush(); await Task.Delay(gap, token);
                if (strict || sent - looked >= TypingLead.Every) { await keepUp(sent); looked = sent; }
            }
            // Enter and Tab can move focus, so each one goes out alone and the focus is read again before more text follows.
            if (c is '\n' or '\r' or '\t')
            {
                await Flush();
                var vk = c == '\t' ? (ushort)0x09 : (ushort)0x0D;
                group.Add(Press(vk, false)); group.Add(Press(vk, true));
                await Flush();
                token.ThrowIfCancellationRequested();
                if (n + 1 < units.Length) { await afterKey(c, sent); looked = sent; }
                continue;
            }
            group.Add(Key(0, false, c, KEYEVENTF_UNICODE));
            group.Add(Key(0, true, c, KEYEVENTF_UNICODE));
        }
        token.ThrowIfCancellationRequested();
        await Flush();
    }

    /// <summary>A key no app uses (0xE8). Pressed while Alt or the Windows key is held, so its release opens no menu.</summary>
    public static void Blank()
    {
        try { SendNow(Key(0xE8, false), Key(0xE8, true)); } catch (Halt) { }
    }

    /// <summary>
    /// The talk key was right Alt, and the hook kept its real release from apps. Sends the blank key, then the release,
    /// so the app sees right Alt go up with a key in between and opens no menu. Runs off the hook callback.
    /// </summary>
    public static void ReleaseRightAlt()
    {
        try { SendNow(Key(0xE8, false), Key(0xE8, true), Press(0xA5, true)); } catch (Halt) { }
    }

    /// <summary>Holds Alt for <see cref="Native.Raise"/>. Always followed by <see cref="AltUpQuietly"/>.</summary>
    public static void AltDown()
    {
        try { SendNow(Press(0x12, false)); } catch (Halt) { }
    }

    public static void AltUpQuietly()
    {
        try { SendNow(Key(0xE8, false), Key(0xE8, true), Press(0x12, true)); } catch (Halt) { }
    }

    // ---- scrolling ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Moves the pointer into the window, so the wheel reaches it. Returns where the pointer was and where it went, or
    /// null when it was inside already and did not move.
    /// </summary>
    public static (PointD Home, PointD At)? Aim(RectD window)
    {
        if (window.Width <= 0 || window.Height <= 0 || window.Width > 1e5) return null;
        var home = Pointer;
        if (window.Contains(home)) return null;
        var at = new PointD(window.X + window.Width / 2, window.Y + window.Height / 2);
        SendNow(MoveTo(at));
        return (home, at);
    }

    /// <summary>
    /// Positive lines scroll down. Windows counts 120 per wheel notch and scrolls three lines per notch by default,
    /// so one line is 40. Most apps take part notches; old ones wait until 120 add up.
    /// The wheel goes to the window under the pointer, so the pointer visits the window and then goes back where the
    /// owner left it. Each move and wheel go out in order in one input stream, so the wheel lands before the move back.
    /// If the owner moved the mouse meanwhile, it stays where they put it.
    /// </summary>
    public static async Task Scroll(int lines, RectD window, CancellationToken token)
    {
        var aimed = Aim(window);
        try
        {
            var left = lines;
            while (left != 0)
            {
                token.ThrowIfCancellationRequested();
                var part = Math.Clamp(left, -6, 6);
                Send(token, Mouse(MOUSEEVENTF_WHEEL, data: -part * 40));
                left -= part;
                if (left != 0) await Task.Delay(8, token);
            }
        }
        finally
        {
            if (aimed is { } a)
            {
                var now = Pointer;
                if (Math.Abs(now.X - a.At.X) <= 2 && Math.Abs(now.Y - a.At.Y) <= 2)
                    try { SendNow(MoveTo(a.Home)); } catch (Halt) { }
            }
        }
    }
}
