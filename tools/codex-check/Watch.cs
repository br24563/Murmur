using System.Runtime.InteropServices;

namespace Murmur.CodexCheck;

/// <summary>Looks at the list of processes about 40 times a second and keeps every program that Codex started, at any depth.</summary>
public sealed class Watch : IDisposable
{
    private readonly HashSet<(int Id, int Parent, string Name)> before = [.. All()];
    private readonly HashSet<string> seen = [];
    private readonly CancellationTokenSource end = new();
    private readonly Thread thread;
    public int Looks { get; private set; }

    public Watch() { thread = new(Loop) { IsBackground = true }; thread.Start(); }

    public List<string> Seen { get { lock (seen) return [.. seen.Order()]; } }
    public void Clear() { lock (seen) seen.Clear(); }

    private void Loop()
    {
        while (!end.Token.WaitHandle.WaitOne(25))
        {
            var all = All(); Looks++;
            // Windows gives the number of an ended process to a new one, so an ended one is forgotten at once.
            before.IntersectWith(all);
            // Codex itself is started by this program. All below it was started by Codex. A process from before cannot be one of them.
            var family = all.Where(p => p.Parent == Environment.ProcessId && !before.Contains(p)).Select(p => p.Id).ToHashSet(); var own = family.ToHashSet();
            for (var grown = true; grown;) { grown = false; foreach (var p in all) if (!before.Contains(p) && family.Contains(p.Parent) && family.Add(p.Id)) grown = true; }
            lock (seen) foreach (var p in all) if (family.Contains(p.Id) && !own.Contains(p.Id)) seen.Add(p.Name);
        }
    }

    private static List<(int Id, int Parent, string Name)> All()
    {
        var found = new List<(int, int, string)>();
        if (OperatingSystem.IsWindows())
        {
            var list = CreateToolhelp32Snapshot(2, 0); var e = new Entry { Size = Marshal.SizeOf<Entry>() };
            for (var ok = Process32FirstW(list, ref e); ok; ok = Process32NextW(list, ref e)) found.Add((e.Id, e.Parent, e.Name));
            CloseHandle(list);
            return found;
        }
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
            if (int.TryParse(Path.GetFileName(dir), out var id))
                try { var s = File.ReadAllText(dir + "/stat"); var close = s.LastIndexOf(')'); found.Add((id, int.Parse(s[(close + 2)..].Split(' ')[1]), s[(s.IndexOf('(') + 1)..close])); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return found;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public int Size, Usage, Id; public nint Heap; public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll")] private static extern nint CreateToolhelp32Snapshot(uint what, uint id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(nint list, ref Entry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(nint list, ref Entry e);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint list);

    public void Dispose() { end.Cancel(); thread.Join(2000); }
}
