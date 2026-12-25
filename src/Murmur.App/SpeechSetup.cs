// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using Murmur.Core;
using SharpCompress.Compressors.BZip2;

namespace Murmur.App;

/// <summary>
/// Sets up the speech model in %LOCALAPPDATA%\Murmur\models with <see cref="SpeechInstall"/>, and says how far it is.
/// Only an explicit <see cref="StartInstall"/> (the settings window) downloads anything; the talk key never does.
/// </summary>
internal static class SpeechSetup
{
    public const string RuntimeText =
        "Speech could not start because a Windows library is missing. Install it from https://aka.ms/vc14/vc_redist.{0}.exe (Microsoft Visual C++ Redistributable), then quit Murmur and open it again.";

    /// <summary>Raised on a worker thread whenever status changes. UI code must move to its own thread.</summary>
    public static event Action? Changed;

    public static string ModelsFolder => Path.Combine(Folders.Local, "models");

    public static string PathOf(SpeechModel m, string file) => Path.Combine(ModelsFolder, SpeechModels.Home(m), file);

    private static readonly object gate = new();
    private static Task? running;
    private static CancellationTokenSource? cancel;
    private static SpeechProgress? progressNow;
    private static string? error;
    private static bool broken, damaged;

    /// <summary>Set by <see cref="Speech"/>: loads the active engine and runs a second of silence through it.</summary>
    internal static Func<CancellationToken, Task>? Warmer;

    private static void Raise()
    {
        try { Changed?.Invoke(); } catch (Exception e) { Native.Log("speech changed", e); }
    }

    /// <summary>Speech can be turned into text now.</summary>
    public static bool Ready { get { lock (gate) if (broken) return false; return Files.Installed; } }
    /// <summary>Null as soon as it has ended: the last <see cref="Changed"/> comes a moment before the task itself is done.</summary>
    public static SpeechProgress? Installing { get { lock (gate) return pretend ?? (running is { IsCompleted: false } && progressNow is { Stage: not (SpeechStage.Ready or SpeechStage.Failed) } p ? p : null); } }
    public static string? Error { get { lock (gate) return error; } }

    /// <summary>Only the check calls this, to see the settings window at every stage.</summary>
    internal static void Pretend(SpeechProgress? stage, string? why = null) { lock (gate) { pretend = stage; error = why; } Raise(); }
    private static SpeechProgress? pretend;
    internal const string StoppedText = "Stopped. Press Set up speech to go on where it was.";

    /// <summary>The model would not load. It counts as missing until it is installed again.</summary>
    /// <param name="files">The model's own files are to blame, so a new download can help.</param>
    internal static void MarkBroken(string message, bool files)
    {
        lock (gate) { broken = true; damaged = files; error = message; }
        Raise();
    }

    /// <summary>
    /// Downloads, checks, unpacks and loads the model. Gives the running install if one is already going.
    /// Cancelling keeps the .part file, so the next start resumes.
    /// </summary>
    /// <param name="progress">Not used: <see cref="Changed"/> and <see cref="Installing"/> tell how far it is.</param>
    public static Task StartInstall(IProgress<SpeechProgress>? progress, CancellationToken token)
    {
        lock (gate)
        {
            if (running is { IsCompleted: false }) return running;
            cancel?.Dispose();
            cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
            error = null; progressNow = new(SpeechStage.Downloading, 0);
            var ct = cancel.Token;
            return running = Task.Run(() => Install(ct), ct);
        }
    }

    /// <summary>Stops a running install. What was downloaded stays for the next start.</summary>
    public static void Cancel()
    {
        lock (gate) cancel?.Cancel();
    }

    private static readonly HttpClient Http = MakeHttp();

    private static HttpClient MakeHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.None })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Murmur");
        return h;
    }

    private static void Report(SpeechProgress p)
    {
        lock (gate) progressNow = p;
        Raise();
    }

    // true: archives made by parallel bzip2 tools are several bzip2 streams in a row.
    private static readonly SpeechInstall Files = new(SpeechModels.Parakeet, ModelsFolder, Http,
        s => new BZip2Stream(s, SharpCompress.Compressors.CompressionMode.Decompress, true), Free, Report);

    private static long? Free()
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(ModelsFolder))!).AvailableFreeSpace; }
        catch (Exception e) { Native.Log("disk space", e); return null; }
    }

    private static async Task Install(CancellationToken token)
    {
        try
        {
            // It would not load before. Perhaps that was the moment, not the files: try once more before downloading all of it again.
            // The files that are there stay until the new ones are complete.
            if (Files.Installed && damaged) await Load(token);
            if (!Files.Installed || damaged) await Files.Run(token);
            await Load(token);
            lock (gate) if (broken) throw new Halt(error!);
            Report(new SpeechProgress(SpeechStage.Ready, 1));
        }
        catch (OperationCanceledException)
        {
            lock (gate) { progressNow = null; error = StoppedText; }
            Raise();
            throw;
        }
        catch (Exception e)
        {
            Native.Log("speech install", e);
            var text = SpeechInstall.Why(e);
            lock (gate) error = text;
            Report(new SpeechProgress(SpeechStage.Failed, 0));
            throw new Halt(text);
        }
    }

    /// <summary>Loads the model. When that fails, <see cref="Speech"/> calls <see cref="MarkBroken"/>.</summary>
    private static async Task Load(CancellationToken token)
    {
        lock (gate) { broken = damaged = false; error = null; }
        if (Warmer is not { } warm) return;
        Report(new SpeechProgress(SpeechStage.Loading, 0));
        try { await warm(token); } catch (Halt) when (broken) { }
    }

    /// <summary><see cref="RuntimeText"/> for this PC's processor (x64 or arm64).</summary>
    public static string RuntimeMessage =>
        string.Format(RuntimeText, RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64");
}
