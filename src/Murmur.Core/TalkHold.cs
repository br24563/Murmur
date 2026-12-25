// Follows the talk key rules of OsmoDive's Hooks.cs (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Murmur.Core;

/// <summary>
/// Whether the talk key is down. Windows does not always tell when it comes up (the lock screen, an administrator prompt,
/// a hook it dropped, another program that kept the key), and a key that seems held keeps the microphone on. No Windows calls.
/// </summary>
public sealed class TalkHold
{
    /// <summary><see cref="Again"/>: the last release was lost, so end that talk and begin a new one. <see cref="Dropped"/>: end it and do nothing with it.</summary>
    public enum News { None, Down, Again, Up, Dropped }

    /// <summary>
    /// A held key repeats. Windows waits up to a second for the first repeat, and Filter Keys up to two between repeats,
    /// so a longer silence means it is up.
    /// </summary>
    public const long SilentMs = 2500;
    /// <summary>Windows needs a moment after the hook before it counts the key as down.</summary>
    public const long SettleMs = 150;

    private long downAt, lastDown;
    private bool repeated;

    public bool Holding { get; private set; }
    /// <summary>No other key joined. With one it is a shortcut such as right Ctrl+C, not talk.</summary>
    public bool Alone { get; private set; }

    /// <summary>The talk key went down, or repeats.</summary>
    public News Press(long now)
    {
        var lost = Holding && now - lastDown > SilentMs;
        var repeat = Holding && !lost;
        lastDown = now;
        if (repeat) { repeated = true; return News.None; }
        Holding = Alone = true; repeated = false; downAt = now;
        return lost ? News.Again : News.Down;
    }

    public News Release() { if (!Holding) return News.None; Holding = false; return News.Up; }

    /// <summary>Another key went down. True for the first one while the talk key is held.</summary>
    public bool Join() { var first = Holding && Alone; if (first) Alone = false; return first; }

    /// <summary>The session changed or there is a new talk key: whatever was held no longer counts.</summary>
    public News Drop() { if (!Holding) return News.None; Holding = false; return News.Dropped; }

    /// <summary>Looks a few times a second for a release that never came.</summary>
    /// <param name="hidden">Murmur keeps this key from Windows, so Windows always calls it up. Its repeats show whether it is held.</param>
    /// <param name="down">Windows says the key is down.</param>
    /// <param name="here">The owner's desktop is on screen, not the lock screen or an administrator prompt.</param>
    public News Check(long now, bool hidden, bool down, bool here)
    {
        if (!Holding) return News.None;
        if (!here) return Drop();
        // Another key takes over the repeating, so silence says nothing then.
        var up = hidden ? repeated && Alone && now - lastDown > SilentMs : !down && now - downAt > SettleMs;
        return up ? Release() : News.None;
    }

    /// <summary>
    /// On layouts with AltGr, Windows makes up a left Ctrl before right Alt, repeats too. Nobody pressed it, so with right Alt
    /// as the talk key a left Ctrl never counts as another key.
    /// </summary>
    public static bool MadeUpCtrl(uint key, uint talk) => key == 0xA2 && talk == 0xA5;
}
