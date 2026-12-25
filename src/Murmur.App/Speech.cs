// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.IO;
using SherpaOnnx;

namespace Murmur.App;

/// <summary>Records while the talk key is held and turns the words into text on this PC with NVIDIA Parakeet. Audio never leaves it.</summary>
internal sealed class Speech : IDisposable
{
    private readonly Mic mic = new();
    private readonly SemaphoreSlim busy = new(1, 1);
    private OfflineRecognizer? recognizer;
    private volatile bool disposed;

    /// <summary>How many processors read the words.</summary>
    internal int Threads { get; init; } = Desktop.SpeechThreads(Environment.ProcessorCount, Native.Cores);
    public bool Recording => mic.Taking;
    public string? DeviceId { get => mic.DeviceId; set => mic.DeviceId = value; }
    /// <summary>Recording cannot go on, and why. On a worker thread.</summary>
    public event Action<string>? Lost { add => mic.Lost += value; remove => mic.Lost -= value; }
    public List<MicDevice> Devices() => mic.Devices();

    public Speech()
    {
        SpeechSetup.Warmer = WarmUp;
        if (SpeechSetup.Ready) _ = Quiet(WarmUp(CancellationToken.None));
    }

    private static async Task Quiet(Task t) { try { await t; } catch (Exception e) { AppLog.Error("speech warm-up", e); } }

    /// <summary>Opens the microphone. False when there is none or Windows privacy settings block it.</summary>
    public bool Start() => mic.Begin();
    public void Stop() => mic.Abort();

    /// <summary>Records a moment more, stops and gives the audio (16 kHz mono), or null for a tap or a stop. <c>Why</c> says what went wrong.</summary>
    public async Task<(float[] Audio, string? Why)?> Finish()
    {
        if (await mic.End() is not { } got || got.Held.TotalSeconds < 0.3) return null;
        return got.Loudest < 0.01 ? ([], "I did not hear anything. Check that the microphone is on and picked in Murmur's settings, and that Windows lets desktop apps use it.") : (got.Audio, null);
    }

    /// <summary>The words, on a worker thread. The model stays loaded between requests.</summary>
    public async Task<string> Transcribe(float[] audio, CancellationToken token) => await Task.Run(async () =>
    {
        await busy.WaitAsync(token);
        try
        {
            var r = Loaded();
            using var stream = r.CreateStream();
            stream.AcceptWaveform(AudioMath.SpeechRate, audio);
            r.Decode(stream);
            token.ThrowIfCancellationRequested();
            return (stream.Result.Text ?? "").Trim();
        }
        finally { busy.Release(); }
    }, token);

    /// <summary>Loads the model and runs a second of silence through it, so the first request does not pay for it.</summary>
    private async Task WarmUp(CancellationToken token) { if (!disposed) await Transcribe(new float[AudioMath.SpeechRate], token); }

    private OfflineRecognizer Loaded()
    {
        if (recognizer is not null) return recognizer;
        var m = SpeechModels.Parakeet;
        string P(string f) => File.Exists(SpeechSetup.PathOf(m, f)) ? SpeechSetup.PathOf(m, f) : throw new Halt("Speech is not set up yet. Open Murmur's settings to set it up.");
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = AudioMath.SpeechRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = P("encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = P("decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = P("joiner.int8.onnx");
        config.ModelConfig.Tokens = P("tokens.txt");
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.NumThreads = Threads;
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";
        try
        {
            var made = new OfflineRecognizer(config);
            // With damaged files the library makes an empty recognizer and says nothing.
            using (var probe = made.CreateStream()) if (probe.Handle != 0) return recognizer = made;
            made.Dispose();
            throw new InvalidDataException("The speech library refused the model files.");
        }
        catch (Exception e)
        {
            AppLog.Error("speech load", e);
            var runtime = MissingRuntime(e);
            var why = runtime ? SpeechSetup.RuntimeMessage : "The speech model could not load. Set it up again in Murmur's settings.";
            SpeechSetup.MarkBroken(why, !runtime);
            throw new Halt(why);
        }
    }

    /// <summary>The native speech library or the Visual C++ runtime it needs is missing.</summary>
    private static bool MissingRuntime(Exception e) => e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException || (e is TypeInitializationException { InnerException: { } inner } && MissingRuntime(inner));

    public void Dispose()
    {
        disposed = true;
        SpeechSetup.Warmer = null;
        mic.Dispose();
        // Words may still be read; free the model only when that is done.
        if (busy.Wait(2000)) { recognizer?.Dispose(); recognizer = null; busy.Release(); }
    }
}
