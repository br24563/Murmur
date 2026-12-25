using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Murmur.App;

/// <summary>The part of --check that drives File Explorer, Calculator and Settings.</summary>
internal static partial class SelfCheck
{
    private static async Task WindowsApps()
    {
        await Explorer();
        await Calculator();
        await Settings();
    }

    /// <summary>Asks File Explorer itself: the folders its windows show, and what is selected in them.</summary>
    private static List<(string Folder, string Selected)> Folders()
    {
        var found = new List<(string, string)>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        foreach (dynamic w in shell.Windows())
            try
            {
                var names = new List<string>();
                foreach (dynamic i in w.Document.SelectedItems()) names.Add((string)i.Name);
                found.Add(((string)w.Document.Folder.Self.Path, string.Join(",", names)));
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return found;
    }

    private static async Task Explorer()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var place = Path.Combine(documents, "Murmur check");
        if (Directory.Exists(place)) { Skip("File Explorer", $"{place} is there already, and it would be changed"); return; }
        Directory.CreateDirectory(place);
        try
        {
            foreach (var n in new[] { "apple", "banana", "cherry" }) File.WriteAllText(Path.Combine(place, n + ".txt"), $"This is {n}.");
            static string Seen() => string.Join("; ", Folders().Select(f => $"{Path.GetFileName(f.Folder)} [{f.Selected}]"));
            bool In(string folder) => Folders().Any(f => f.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
            bool Chosen(string name) => Folders().Any(f => f.Folder.Equals(place, StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(f.Selected) == name);
            Took();
            var home = await Do("Open Documents", false);
            Check("File Explorer: it opens a home folder without an AI", home.End.How == Ending.Kind.Done && home.AI.Turns.Count == 0 && await Until(() => In(documents), 5000) && Front.Current()?.Exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) == true, $"{home}, shows {Seen()}, {Took()} ms", home);

            var open = await Do("open the Murmur check folder", true, ["click {listitem|row Murmur check}", "key return", "look"], ["done"]);
            Check("File Explorer: it opens a folder", open.End.How == Ending.Kind.Done && await Until(() => In(place), 5000), $"{open}, shows {Seen()}, {Took()} ms", open);

            var pick = await Do("select banana", false, new Script(turn => [Regex.IsMatch(turn, @"(?m)^\d+ (listitem|row) banana\.txt$") ? "click {listitem|row banana.txt}" : "click {listitem|row banana}", "done"]));
            Check("File Explorer: it selects a file", pick.End.How == Ending.Kind.Done && await Until(() => Chosen("banana"), 2000), $"{pick}, shows {Seen()}, {Took()} ms", pick);

            var kept = await Do("delete it", false, ["key forwarddelete", "done"]); await Task.Delay(500);
            Check("File Explorer: No keeps a file", kept.Questions.Count == 1 && kept.End.How == Ending.Kind.Failed && File.Exists(Path.Combine(place, "banana.txt")), $"{kept}, {Took()} ms", kept);

            var file = await Do("open it", true, ["key return", "look"], ["done"]);
            Check("File Explorer: it opens a file", file.End.How == Ending.Kind.Done && await Until(() => Front.Current() is { } f && f.Title.Contains("banana") && f.Exe.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase), 5000), $"{file}, in front \"{Front.Current()?.Title}\", {Took()} ms", file);
        }
        finally
        {
            Picture("explorer");
            foreach (var p in Process.GetProcessesByName("notepad")) using (p) p.Kill();
            CloseFolders(documents); CloseFolders(place);
            await Task.Delay(300);
            try { Directory.Delete(place, true); } catch (IOException e) { Note("the check folder stayed: " + e.Message); }
        }
    }

    private static void CloseFolders(string folder)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        for (var n = (int)shell.Windows().Count - 1; n >= 0; n--)
            try { dynamic w = shell.Windows().Item(n); if (((string)w.Document.Folder.Self.Path).Equals(folder, StringComparison.OrdinalIgnoreCase)) w.Quit(); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
    }

    private static async Task Calculator()
    {
        if (hands.Find("Calculator") is null) { Skip("Calculator", "it is not on this PC"); return; }
        Took();
        var opened = await Do("Open Calculator", false);
        var exe = Front.Current()?.Exe ?? "";
        Check("Calculator: it opens", opened.End.How == Ending.Kind.Done && exe.Contains("calc", StringComparison.OrdinalIgnoreCase), $"{opened}, in front {exe}, {Took()} ms", opened);
        if (!exe.Contains("calc", StringComparison.OrdinalIgnoreCase)) return;
        // The Store app names its keys "Seven" and "Plus", the old one "7" and "Add".
        string Key(string turn, params string[] names) => "click {button " + (names.FirstOrDefault(n => Regex.IsMatch(turn, $@"(?m)^\d+ button {n}$")) ?? names[0]) + "}";
        var sum = await Do("work out 7 plus 8", false, new Script(turn => turn.Contains("clicked") ? ["done"] : [Key(turn, "Seven", "7"), Key(turn, "Plus", "Add"), Key(turn, "Eight", "8"), Key(turn, "Equals"), "done"]));
        var words = await hands.Words(CancellationToken.None);
        Check("Calculator: 7 plus 8 is 15", sum.End.How == Ending.Kind.Done && words.Any(w => Regex.IsMatch(w, @"\b15\b")), $"{sum}, it shows {string.Join(", ", words.Where(w => w.Any(char.IsDigit)).Take(5))}, {Took()} ms", sum);
        Picture("calculator");
        foreach (var name in new[] { "CalculatorApp", "win32calc", "calc" }) foreach (var p in Process.GetProcessesByName(name)) using (p) p.Kill();
    }

    private static async Task Settings()
    {
        if (hands.Find("Settings") is null) { Skip("Settings", "it is not on this PC"); return; }
        static bool There() => Front.Current()?.Exe.Equals("SystemSettings.exe", StringComparison.OrdinalIgnoreCase) == true;
        Took();
        var no = await Do("Open Settings", false); await Task.Delay(1000);
        Check("Settings: it waits for a Yes, and No keeps it closed", no.Questions.Count == 1 && no.End.How == Ending.Kind.Failed && !There() && Process.GetProcessesByName("SystemSettings").Length == 0, $"{no}, {Took()} ms", no);
        var yes = await Do("Open Settings", true);
        Check("Settings: it opens", yes.End.How == Ending.Kind.Done && await Until(There, 5000), $"{yes}, in front {Front.Current()?.Exe}, {Took()} ms", yes);
        if (!There()) return;
        var page = await Do("go to accessibility", false, ["click {listitem Accessibility}", "read"], ["done"]);
        var words = await hands.Words(CancellationToken.None);
        Check("Settings: it goes to a page", page.End.How == Ending.Kind.Done && words.Any(w => w.Contains("Text size")), $"{page}, it shows {string.Join(", ", words.Take(12))}, {Took()} ms", page);
        Picture("settings app");
        foreach (var p in Process.GetProcessesByName("SystemSettings")) using (p) p.Kill();
    }
}
