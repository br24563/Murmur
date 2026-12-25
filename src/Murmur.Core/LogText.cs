// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.ComponentModel;
using System.Text;

namespace Murmur.Core;

/// <summary>A failure as one entry for the log: type, message and where. Never what the owner said.</summary>
public static class LogText
{
    public static string Of(string what, Exception e)
    {
        var sb = new StringBuilder();
        sb.Append(what).Append(": ").Append(e.GetType().FullName).Append(": ").Append(Clip(Message(e), 300));
        for (var inner = e.InnerException; inner is not null; inner = inner.InnerException)
            sb.Append(" <- ").Append(inner.GetType().FullName).Append(": ").Append(Clip(Message(inner), 200));
        if (e.StackTrace is { Length: > 0 } stack) sb.Append('\n').Append(stack);
        return sb.ToString();
    }

    /// <summary>When Windows cannot start something, .NET names it in the message, and a search holds the owner's words. The reason alone is enough.</summary>
    private static string Message(Exception e) => e is Win32Exception w ? $"error {w.NativeErrorCode}, {new Win32Exception(w.NativeErrorCode).Message}" : e.Message;

    public static string Clip(string s, int n) => s.Length <= n ? s : s[..n] + "...";
}
