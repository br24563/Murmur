using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Murmur.App;

internal static class Folders
{
    public static string Local => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Murmur");
}

/// <summary>The owner's choices, in %LOCALAPPDATA%\Murmur\settings.json. No keys, and nothing the owner said.</summary>
internal sealed class Settings
{
    public Choice AI { get; set; } = Choice.Claude;
    /// <summary>An id from <see cref="Desktop.TalkKeys"/>.</summary>
    public string TalkKey { get; set; } = Desktop.DefaultTalkKey;
    /// <summary>The microphone's id, or null for the one Windows uses.</summary>
    public string? Microphone { get; set; }

    private static string File => Path.Combine(Folders.Local, "settings.json");

    public static Settings Load()
    {
        try { if (System.IO.File.Exists(File) && JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(File)) is { } s && Enum.IsDefined(s.AI)) return s; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { AppLog.Error("settings", e); }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folders.Local);
            System.IO.File.WriteAllText(File + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            System.IO.File.Move(File + ".tmp", File, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("save settings", e); }
    }
}

/// <summary>The Gemini key lives in Windows Credential Manager, nowhere else.</summary>
internal static class KeyStore
{
    private const string Target = "Murmur: Gemini API key";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags, Type; public string TargetName; public string? Comment; public long LastWritten;
        public uint CredentialBlobSize; public nint CredentialBlob; public uint Persist, AttributeCount; public nint Attributes; public string? TargetAlias; public string UserName;
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredWriteW(ref CREDENTIAL credential, uint flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredReadW(string target, uint type, uint flags, out nint credential);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredDeleteW(string target, uint type, uint flags);
    [DllImport("advapi32.dll")] private static extern void CredFree(nint buffer);
    private const uint Generic = 1, ThisPC = 2;

    public static string? Read()
    {
        if (!CredReadW(Target, Generic, 0, out var p)) return null;
        try
        {
            var c = Marshal.PtrToStructure<CREDENTIAL>(p);
            return c.CredentialBlobSize == 0 ? null : Marshal.PtrToStringUni(c.CredentialBlob, (int)c.CredentialBlobSize / 2);
        }
        finally { CredFree(p); }
    }

    public static void Save(string key)
    {
        var bytes = Encoding.Unicode.GetBytes(key);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new CREDENTIAL { Type = Generic, TargetName = Target, CredentialBlob = blob, CredentialBlobSize = (uint)bytes.Length, Persist = ThisPC, UserName = "Murmur" };
            if (!CredWriteW(ref c, 0)) throw new Halt("Windows did not save the key: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }
        finally { Marshal.FreeHGlobal(blob); }
    }

    public static void Remove() => CredDeleteW(Target, Generic, 0);
}
