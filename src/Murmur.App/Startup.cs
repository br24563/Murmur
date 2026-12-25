using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Murmur.App;

/// <summary>
/// Start with Windows: one line in this Windows user's own Run list, off until the owner turns it on. Nothing is kept
/// anywhere else, so what Settings shows is what Windows will do.
/// </summary>
internal sealed class Startup(string name, string exe)
{
    /// <summary>Started this way Murmur opens no window.</summary>
    public const string Quiet = "--startup";
    public static readonly Startup Mine = new("Murmur", Environment.ProcessPath ?? "");

    /// <summary>OffInWindows: it is in the list, but the Startup apps page of Windows switched it off.</summary>
    public enum State { Off, On, OffInWindows }

    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>Where Windows' own Startup apps page and Task Manager keep their switches. An odd first byte is off, no entry is on.</summary>
    private const string Switches = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    /// <summary>Windows takes no longer line from the Run list.</summary>
    private const int Longest = 260;

    public string Line => $"\"{exe}\" {Quiet}";

    public State Now
    {
        get
        {
            try { return Read(Run) is not string ? State.Off : Read(Switches) is byte[] { Length: > 0 } s && (s[0] & 1) == 1 ? State.OffInWindows : State.On; }
            catch (Exception e) when (Refused(e)) { AppLog.Error("start with Windows", e); return State.Off; }
        }
    }

    /// <summary>What the owner chose. Gives what went wrong, or null.</summary>
    public string? Set(bool on)
    {
        if (on && Line.Length > Longest) return "Windows cannot start an app from a folder with such a long path. Move Murmur to a shorter one.";
        try
        {
            // The owner's newest choice counts, so an older switch on Windows' own page goes too.
            Remove(Switches);
            if (on) Write(); else Remove(Run);
            return null;
        }
        catch (Exception e) when (Refused(e)) { AppLog.Error("start with Windows", e); return "Windows did not allow that change."; }
    }

    /// <summary>After the folder was moved: puts the new place in the list. Only while it is on, so it never turns itself on.</summary>
    public void Follow()
    {
        try { if (Now == State.On && Read(Run) as string != Line && Line.Length <= Longest) Write(); }
        catch (Exception e) when (Refused(e)) { AppLog.Error("start with Windows", e); }
    }

    private static bool Refused(Exception e) => e is UnauthorizedAccessException or SecurityException or IOException;

    private object? Read(string list) { using var key = Registry.CurrentUser.OpenSubKey(list); return key?.GetValue(name); }
    private void Write() { using var key = Registry.CurrentUser.CreateSubKey(Run); key.SetValue(name, Line, RegistryValueKind.String); }
    private void Remove(string list) { using var key = Registry.CurrentUser.OpenSubKey(list, true); key?.DeleteValue(name, false); }
}
