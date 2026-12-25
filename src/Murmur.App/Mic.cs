// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
// WasapiCapture is marked obsolete in NAudio 3.4 in favour of the newer WasapiRecorder. WasapiCapture is the long-tested
// path and does all Murmur needs; moving is a later change once Windows testing has a baseline.
#pragma warning disable CS0618
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Murmur.Core;

namespace Murmur.App;

/// <summary>A recording device as the settings window lists it.</summary>
internal sealed record MicDevice(string Id, string Name, bool IsDefault);

/// <summary>
/// The microphone through WASAPI shared mode, on the Windows default recording device or a chosen one. It is open only during
/// a take, and each take finds its device anew, so a changed default, a new headset or a restarted audio service needs no care.
/// Every WASAPI and MMDevice call runs on worker (MTA) threads, never on the WPF (STA) thread: COM objects made in one
/// apartment do not work from the other. Audio arrives in the device's own format (usually 48 kHz float stereo) and is
/// kept as mono at the device rate; <see cref="End"/> turns it into 16 kHz mono for the speech models.
/// </summary>
internal sealed class Mic : IDisposable
{
    /// <summary>Recording goes on at most this long after the key comes up, so the last word is not cut.</summary>
    public const int TailMs = 250;
    /// <summary>
    /// It always goes on this long: buffers arrive every 20 ms, so the newest sound is up to about 40 ms late. After that
    /// the tail ends as soon as the last 150 ms are quiet (<see cref="AudioMath.TailQuiet"/>), which is the usual case when
    /// the owner stopped talking before letting go.
    /// </summary>
    public const int ShortestTailMs = 100;
    /// <summary>The longest take. A key that got stuck must not keep the microphone on, nor fill the memory.</summary>
    public const int MostSeconds = 120;
    /// <summary>A driver that hangs may hold up the app this long, not longer.</summary>
    private const int OpenMs = 3000;

    /// <summary>Held by workers while they open or close a device. The UI thread never waits for it: a driver can hang.</summary>
    private readonly object door = new();
    /// <summary>Held for moments only. Guards everything below.</summary>
    private readonly object gate = new();
    private WasapiCapture? capture;
    private MMDevice? device;
    private TaskCompletionSource? stopped;
    /// <summary>Counts takes, so work for an old one cannot touch the next.</summary>
    private int takeId;
    private SampleKind kind;
    private int channels, rate;
    private List<float> take = [];
    private float loudest;
    private bool taking, ending;
    private DateTime began;

    public bool Taking { get { lock (gate) return taking; } }

    /// <summary>Null follows the Windows default recording device. Otherwise a device ID from <see cref="Devices"/>.</summary>
    public string? DeviceId { get; set; }

    /// <summary>The take cannot go on: the microphone went away or it got too long. Says why, on a worker thread. The take is still open.</summary>
    public event Action<string>? Lost;

    /// <summary>Active recording devices. Runs on a worker thread; call it from any thread.</summary>
    public List<MicDevice> Devices() => Task.Run(() =>
    {
        var list = new List<MicDevice>();
        try
        {
            using var en = new MMDeviceEnumerator();
            string? fallback = null;
            if (en.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Console, out var d)) using (d) fallback = d.ID;
            using var all = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            foreach (var m in all) using (m) list.Add(new MicDevice(m.ID, m.FriendlyName, m.ID == fallback));
        }
        catch (Exception e) { Native.Log("mic list", e); }
        return list;
    }).GetAwaiter().GetResult();

    /// <summary>Drops any take and starts a new one. False when there is no device, privacy settings block it or its driver hangs.</summary>
    public bool Begin()
    {
        int mine;
        lock (gate) { taking = false; mine = ++takeId; }
        // Opening takes tens of milliseconds on a worker thread, and the WPF thread waits for it.
        var open = Task.Run(() => Open(mine));
        if (open.Wait(OpenMs)) return open.Result;
        // The worker closes what it opens too late.
        lock (gate) if (takeId == mine) { taking = false; takeId++; }
        AppLog.Info("mic", "the microphone did not open in time");
        return false;
    }

    /// <summary>
    /// Ends the take after the tail and returns its audio as 16 kHz mono, the loudest sample and how long the key was held.
    /// </summary>
    public async Task<(float[] Audio, float Loudest, TimeSpan Held)?> End()
    {
        TimeSpan held; int id; float peak;
        lock (gate)
        {
            if (!taking) return null;
            held = DateTime.UtcNow - began; id = takeId;
            // The spoken peak without the key clicks, read once at key up.
            peak = AudioMath.SpeechPeak(take, rate, take.Count);
        }
        var tail = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(ShortestTailMs);
        while (true)
        {
            bool quiet;
            lock (gate)
            {
                if (!taking || takeId != id) return null;   // stopped, or a new take began, during the tail
                quiet = AudioMath.TailQuiet(take, rate, peak);
                ending = quiet || tail.ElapsedMilliseconds >= TailMs;
            }
            if (ending) break;
            await Task.Delay(20);
        }
        await Task.Run(StopDevice);
        List<float> audio; int from; float loud;
        lock (gate)
        {
            if (!taking || takeId != id) return null;
            taking = false;
            (audio, take) = (take, []);
            from = rate; loud = loudest;
        }
        _ = Task.Run(CloseIdle);
        return (await Task.Run(() => AudioMath.Resample(audio, from)), loud, held);
    }

    /// <summary>Drops the take. The device closes on a worker thread.</summary>
    public void Abort()
    {
        lock (gate) { taking = false; takeId++; take = []; if (capture is null) return; }
        _ = Task.Run(CloseIdle);
    }

    // ---- the device, on worker threads ---------------------------------------------------------------------------

    private bool Open(int mine)
    {
        lock (door)
        {
            Close();
            WasapiCapture? c = null; MMDevice? d = null;
            try
            {
                using (var en = new MMDeviceEnumerator())
                {
                    d = Chosen(en);
                    // The chosen device is gone: use the default rather than fail.
                    if (d is null && !en.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Console, out d)) return false;
                }
                // Event-driven with 20 ms buffers: low delay, and nothing to poll.
                c = new WasapiCapture(d, true, 20);
                var f = c.WaveFormat;
                if (Kind(f) is not { } k) throw new NotSupportedException("Recording format " + f);
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                c.DataAvailable += OnData;
                c.RecordingStopped += (sender, e) => { done.TrySetResult(); Stopped(sender, e.Exception); };
                lock (gate)
                {
                    if (takeId == mine)
                    {
                        // Set before StartRecording: the first buffer checks that it comes from the current stream.
                        kind = k; channels = f.Channels; rate = f.SampleRate;
                        capture = c; device = d; stopped = done;
                        take = []; loudest = 0; taking = true; ending = false; began = DateTime.UtcNow;
                    }
                }
                if (Current(c))
                {
                    c.StartRecording();
                    lock (gate) if (takeId == mine) { began = DateTime.UtcNow; return true; }
                    // Dropped while it opened.
                    Close();
                    return false;
                }
            }
            // Access denied (privacy settings), a device that vanished or an odd format: free it and report no mic.
            catch (Exception e) { Native.Log("mic", e); }
            lock (gate) if (c is not null && ReferenceEquals(capture, c)) { capture = null; device = null; stopped = null; if (takeId == mine) taking = false; }
            Free(c, d);
            return false;
        }
    }

    private bool Current(WasapiCapture c) { lock (gate) return ReferenceEquals(capture, c); }

    private MMDevice? Chosen(MMDeviceEnumerator en)
    {
        if (DeviceId is not { } id) return null;
        try
        {
            var d = en.GetDevice(id);
            if (d.State == DeviceState.Active) return d;
            d.Dispose();
        }
        catch (Exception e) { Native.Log("mic chosen", e); }
        return null;
    }

    /// <summary>Called on the capture thread for every buffer.</summary>
    private void OnData(object? sender, WaveInEventArgs e)
    {
        lock (gate)
        {
            if (!taking || !ReferenceEquals(sender, capture) || take.Count >= rate * MostSeconds) return;
            var loud = AudioMath.AppendMono(e.Buffer.AsSpan(0, e.BytesRecorded), kind, channels, take);
            if (loud > loudest) loudest = loud;
            if (take.Count < rate * MostSeconds) return;
        }
        Lost?.Invoke("That was longer than two minutes, so I stopped listening. Let go of the key and try again.");
    }

    /// <summary>The stream ended. Unless Murmur asked for it, the device was unplugged or taken away.</summary>
    private void Stopped(object? sender, Exception? e)
    {
        if (e is not null) Native.Log("mic stopped", e);
        lock (gate) if (!taking || ending || !ReferenceEquals(sender, capture)) return;
        Lost?.Invoke("The microphone stopped while you spoke. Check it and try again.");
    }

    /// <summary>Stops the stream and waits for the last buffer (at most half a second, so a stuck device cannot hang).</summary>
    private async Task StopDevice()
    {
        WasapiCapture? c; TaskCompletionSource? done;
        lock (gate) { c = capture; done = stopped; }
        if (c is null || done is null) return;
        try { c.StopRecording(); } catch (Exception e) { Native.Log("mic stop", e); return; }
        await Task.WhenAny(done.Task, Task.Delay(500));
    }

    /// <summary>Closes the device unless a new take already uses it.</summary>
    private void CloseIdle() { lock (door) if (!Taking) Close(); }

    /// <summary>
    /// Must hold the door, not the gate. Detaches the stream under the gate, then frees it outside: disposing waits for the
    /// capture thread, and that thread may be waiting for the gate in <see cref="OnData"/>.
    /// </summary>
    private void Close()
    {
        WasapiCapture? c; MMDevice? d;
        lock (gate) { (c, d) = (capture, device); capture = null; device = null; stopped = null; }
        Free(c, d);
    }

    private static void Free(WasapiCapture? c, MMDevice? d)
    {
        try { c?.StopRecording(); } catch (Exception e) { Native.Log("mic stop", e); }
        try { c?.Dispose(); } catch (Exception e) { Native.Log("mic dispose", e); }
        try { d?.Dispose(); } catch (Exception e) { Native.Log("mic dispose", e); }
    }

    private static readonly Guid FloatFormat = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid PcmFormat = new("00000001-0000-0010-8000-00aa00389b71");

    private static SampleKind? Kind(WaveFormat f)
    {
        var encoding = f.Encoding;
        if (f is WaveFormatExtensible x) encoding = x.SubFormat == FloatFormat ? WaveFormatEncoding.IeeeFloat : x.SubFormat == PcmFormat ? WaveFormatEncoding.Pcm : encoding;
        return (encoding, f.BitsPerSample) switch
        {
            (WaveFormatEncoding.IeeeFloat, 32) => SampleKind.Float32,
            (WaveFormatEncoding.Pcm, 16) => SampleKind.Int16,
            (WaveFormatEncoding.Pcm, 24) => SampleKind.Int24,
            (WaveFormatEncoding.Pcm, 32) => SampleKind.Int32,
            _ => null,
        };
    }

    public void Dispose() { Abort(); Task.Run(CloseIdle).Wait(1500); }
}
