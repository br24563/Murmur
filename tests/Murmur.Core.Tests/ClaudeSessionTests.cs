using System.Diagnostics;

namespace Murmur.Core.Tests;

/// <summary>ClaudeSession with a stand-in program that takes a second to start and then answers at once with its own number.</summary>
public class ClaudeSessionTests
{
    private static string Pretend(string folder, string start = "sleep 1")
    {
        var file = Path.Combine(folder, "claude");
        File.WriteAllText(file, """
            #!/bin/sh
            echo x >> "FOLDER/starts"
            START
            while read -r line; do
              printf '%s\n' "$line" >> "FOLDER/turns"
              echo '{"type":"stream_event","event":{"type":"message_start"}}'
              printf '%s\n' "{\"type\":\"stream_event\",\"event\":{\"delta\":{\"type\":\"text_delta\",\"text\":\"say \\\"$$\\\"\\n\"}}}"
              echo '{"type":"result","is_error":false,"result":""}'
            done
            """.Replace("FOLDER", folder).Replace("START", start).ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return file;
    }

    private static async Task<(string Said, long Ms)> Ask(ClaudeSession session, string turn)
    {
        var clock = Stopwatch.StartNew(); var said = "";
        await foreach (var l in session.Lines(turn)) said += l;
        return (said, clock.ElapsedMilliseconds);
    }

    private static int Lines(string file) => File.Exists(file) ? File.ReadAllLines(file).Length : 0;

    /// <summary>A process is replaced after some turns. The turn after that must not wait until the new one has started.</summary>
    [Fact]
    public async Task AFreshProcessStartsWhileTheOldOneStillAnswers()
    {
        if (OperatingSystem.IsWindows()) return;   // the stand-in is a shell script
        var folder = Directory.CreateTempSubdirectory("murmur-claude").FullName;
        try
        {
            using var session = new ClaudeSession("m", true, folder, executable: Pretend(folder)) { MostTurns = 4 };
            await Ask(session, "first");
            var got = new List<(string Said, long Ms)>();
            for (var n = 0; n < 24; n++) { got.Add(await Ask(session, "turn " + n)); await Task.Delay(100); }
            Assert.True(got.Max(g => g.Ms) < 500, string.Join(" ", got.Select(g => g.Ms)));
            Assert.True(got.Select(g => g.Said).Distinct().Count() is >= 2 and <= 4, string.Join(" ", got.Select(g => g.Said)) + " starts " + Lines(Path.Combine(folder, "starts")) + " turns " + Lines(Path.Combine(folder, "turns")));
            // Each process was warmed up by exactly one small request. The last one may still be starting, so give it the time, and then some for one too many.
            (int Want, int Got) Turns() => (24 + Lines(Path.Combine(folder, "starts")), Lines(Path.Combine(folder, "turns")));
            for (var n = 0; n < 50 && Turns() is var t && t.Got < t.Want; n++) await Task.Delay(100);
            await Task.Delay(300);
            Assert.Equal(Turns().Want, Turns().Got);
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>Stopping also ends a process that is only getting ready, and nothing starts after it.</summary>
    [Fact]
    public async Task StopEndsAProcessThatIsGettingReady()
    {
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("murmur-claude").FullName;
        try
        {
            var session = new ClaudeSession("m", true, folder, executable: Pretend(folder)) { MostTurns = 2 };
            await Ask(session, "a"); await Ask(session, "b"); await Task.Delay(300);
            var starts = Lines(Path.Combine(folder, "starts"));
            session.Stop(); await Task.Delay(1500);
            Assert.Equal(2, starts);
            Assert.Equal(starts, Lines(Path.Combine(folder, "starts")));
            Assert.Equal(2, Lines(Path.Combine(folder, "turns")));
        }
        finally { Directory.Delete(folder, true); }
    }
}
