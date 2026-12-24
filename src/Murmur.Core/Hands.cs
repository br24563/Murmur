namespace Murmur.Core;

/// <summary>One look at the front app. <paramref name="Exe"/> is its program, such as notepad.exe.</summary>
public sealed record Sight(int Id, string App, string Exe, IReadOnlyList<Target> Targets)
{
    internal bool Same(Sight o) => App == o.App && Exe == o.Exe && Targets.SequenceEqual(o.Targets);
}

/// <summary>An app or folder found on this PC. <paramref name="Exe"/> is null for a folder, empty when unknown. <paramref name="Exact"/> is false when only the start of the name matched.</summary>
public sealed record FoundApp(string Name, string? Exe, bool Exact, object? Entry = null);

/// <summary>All the engine can do to a PC. It never decides what is allowed: <see cref="Runner"/> asks <see cref="Safety"/> first, right before each call.</summary>
public interface IHands
{
    Task<Sight> Look(CancellationToken token);
    /// <summary>A look once the screen holds still, so a plan is not made from a half-drawn window.</summary>
    Task<Sight> Settle(CancellationToken token);
    /// <summary>The text in the front window, never what is typed in fields.</summary>
    Task<IReadOnlyList<string>> Words(CancellationToken token);
    /// <summary>The control that has the keyboard.</summary>
    Task<Target?> Focus(CancellationToken token);
    /// <summary>The text fields of the front window with what they hold, to show the owner before a send.</summary>
    Task<IReadOnlyList<(Target Field, string Text)>> Fields(CancellationToken token);
    /// <summary>The window of this look is still in front.</summary>
    bool IsFront(Sight sight);
    /// <summary>Clicks control <paramref name="index"/>, but only if it is still there under the same name. False when it is not: nothing was clicked.</summary>
    Task<bool> Click(int index, Sight sight, CancellationToken token);
    /// <summary><paramref name="fresh"/> replaces an earlier search in a search field.</summary>
    Task Type(string text, Sight sight, bool fresh, CancellationToken token);
    Task Press(IReadOnlyList<string> keys, CancellationToken token);
    /// <summary>False when the page did not move.</summary>
    Task<bool> Scroll(int lines, Sight sight, CancellationToken token);
    FoundApp? Find(string name);
    Task Open(FoundApp app, CancellationToken token);
    Task OpenPage(Uri page, CancellationToken token);
    Task Pause(int milliseconds, CancellationToken token);
}

/// <summary>A step that did not work. The AI hears why and may try another way.</summary>
public sealed class Miss(string message) : Exception(message);

/// <summary>The end of a request, with the reason for the owner.</summary>
public sealed class Halt(string message) : Exception(message);
