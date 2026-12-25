using System.Formats.Tar;
using System.Net;
using System.Security.Cryptography;

namespace Murmur.Core.Tests;

/// <summary>Setting up speech with a pretend server and a small archive, in a real folder.</summary>
public sealed class SpeechInstallTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("murmur-").FullName;
    private readonly List<SpeechProgress> steps = [];
    private readonly List<long?> asked = [];
    public void Dispose() => Directory.Delete(folder, true);

    private static byte[] Archive(char letter, params string[] names)
    {
        using var to = new MemoryStream();
        using (var tar = new TarWriter(to, TarEntryFormat.Pax, true))
            foreach (var n in names) tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "top/" + n) { DataStream = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(new string(letter, 40_000))) });
        return to.ToArray();
    }

    private static SpeechModel Model(byte[] archive) => new("m", "https://example.com/m", archive.Length, Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant(), true, "top", ["a.onnx", "tokens.txt"]);
    private static readonly byte[] Good = Archive('a', "a.onnx", "tokens.txt", "README.md");

    private sealed class Server(Func<long?, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t) => answer(r.Headers.Range?.Ranges.First().From, t);
    }

    /// <summary>Gives <paramref name="count"/> bytes, then fails or just ends.</summary>
    private sealed class Cut(byte[] all, int count, bool fails) : MemoryStream(all, 0, count)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> to, CancellationToken token = default) => await base.ReadAsync(to, token) is > 0 and var n ? n : fails ? throw new HttpIOException(HttpRequestError.ResponseEnded) : 0;
    }

    private static HttpResponseMessage Send(byte[] all, long? from, Stream? body = null)
    {
        var at = (int)(from ?? 0);
        var r = new HttpResponseMessage(from is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = new StreamContent(body ?? new MemoryStream(all, at, all.Length - at)) };
        r.Content.Headers.ContentLength = body is null ? all.Length - at : null;
        if (from is not null) r.Content.Headers.ContentRange = new(at, all.Length - 1, all.Length);
        return r;
    }

    private SpeechInstall Install(SpeechModel m, Func<long?, HttpResponseMessage> answer, long? free = null, Func<Stream, Stream>? unzip = null) =>
        new(m, folder, new HttpClient(new Server((from, _) => { asked.Add(from); return Task.FromResult(answer(from)); })), unzip ?? (s => s), () => free, steps.Add);
    private static async Task<string> Fails(SpeechInstall i) => SpeechInstall.Why(await Assert.ThrowsAnyAsync<Exception>(() => i.Run(default)));
    private string[] Left => Directory.GetFileSystemEntries(folder).Select(f => Path.GetFileName(f)!).Order().ToArray();

    [Fact] public async Task ItInstallsAndLeavesNothingElse()
    {
        var i = Install(Model(Good), from => Send(Good, from)); Assert.False(i.Installed);
        await i.Run(default);
        Assert.True(i.Installed); Assert.Equal(["m"], Left); Assert.Equal(["a.onnx", "installed.txt", "tokens.txt"], Directory.GetFiles(Path.Combine(folder, "m")).Select(Path.GetFileName).Order());
    }

    [Theory, InlineData(true), InlineData(false)] public async Task ACutConnectionGoesOnWhereItStopped(bool fails)
    {
        var first = true;
        var i = Install(Model(Good), from => { if (!first) return Send(Good, from); first = false; return Send(Good, from, new Cut(Good, 30_000, fails)); });
        Assert.Contains("internet", await Fails(i)); Assert.False(i.Installed);
        await i.Run(default);
        Assert.True(i.Installed); Assert.Equal([null, 30_000], asked);
    }

    [Fact] public async Task AWifiSignInPageIsNotTheModel()
    {
        var page = false;
        var i = Install(Model(Good), from =>
        {
            if (!page) { page = true; return Send(Good, from, new Cut(Good, 30_000, true)); }
            if (asked.Count > 2) return Send(Good, from);
            return new(HttpStatusCode.OK) { Content = new StringContent("<html>Sign in", null, "text/html") };
        });
        await Fails(i);
        Assert.Contains("internet", await Fails(i));
        await i.Run(default); Assert.True(i.Installed); Assert.Equal(30_000, asked[2]);
    }

    [Fact] public async Task ANewFingerprintNeverGoesOnWithAnOldDownload()
    {
        await Fails(Install(Model(Good), from => Send(Good, from, new Cut(Good, 30_000, true))));
        var newer = Archive('b', "a.onnx", "tokens.txt", "README.md"); Assert.Equal(Good.Length, newer.Length);
        var i = Install(Model(newer), from => Send(newer, from));
        await i.Run(default); Assert.True(i.Installed); Assert.Equal(["m"], Left);
    }

    [Fact] public async Task AWrongFingerprintIsNeverUsed()
    {
        var i = Install(Model(Good), from => Send(Archive('b', "a.onnx", "tokens.txt", "README.md"), from));
        Assert.Equal(SpeechModels.Replaced, await Fails(i)); Assert.False(i.Installed); Assert.Empty(Left);
        var other = Install(Model(Good), from => Send(Archive('b', "a.onnx"), from));
        Assert.Equal(SpeechModels.Replaced, await Fails(other)); Assert.Empty(Left);
    }

    [Fact] public async Task AServerThatNeverAnswersIsGivenUp()
    {
        var i = new SpeechInstall(Model(Good), folder, new HttpClient(new Server(async (_, t) => { await Task.Delay(Timeout.Infinite, t); return new(); })) { Timeout = Timeout.InfiniteTimeSpan }, s => s, () => null, steps.Add) { Patience = TimeSpan.FromMilliseconds(100) };
        Assert.Contains("internet", SpeechInstall.Why(await Assert.ThrowsAnyAsync<Exception>(() => i.Run(default).WaitAsync(TimeSpan.FromSeconds(5)))));
        Assert.False(i.Installed);
    }

    [Fact] public async Task UnpackingCutOffIsDoneAgainWithoutADownload()
    {
        using var stop = new CancellationTokenSource();
        var i = Install(Model(Good), from => Send(Good, from), unzip: s => { if (asked.Count == 1 && !stop.IsCancellationRequested) stop.Cancel(); return s; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => i.Run(stop.Token));
        Assert.False(i.Installed); Assert.DoesNotContain(Left, f => f.EndsWith(".unpack"));
        await i.Run(default); Assert.True(i.Installed); Assert.Single(asked);
    }

    [Fact] public async Task AFullDiskIsCalledThat()
    {
        Assert.Contains("disk space", await Fails(Install(Model(Good), from => Send(Good, from), free: 1000))); Assert.Empty(asked);
        var full = Install(Model(Good), from => Send(Good, from), unzip: _ => throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)));
        Assert.Contains("disk is full", await Fails(full));
        var held = Install(Model(Good), from => Send(Good, from), unzip: _ => throw new IOException("The process cannot access the file.", unchecked((int)0x80070020)));
        Assert.DoesNotContain("internet", await Fails(held));
    }

    [Fact] public async Task ADamagedModelIsReplacedOnlyWhenTheNewOneIsThere()
    {
        var down = false;
        var i = Install(Model(Good), from => down ? new(HttpStatusCode.ServiceUnavailable) : Send(Good, from));
        await i.Run(default); File.WriteAllText(Path.Combine(folder, "m", "a.onnx"), "damaged");
        down = true; await Fails(i); Assert.True(i.Installed);
        down = false; await i.Run(default); Assert.Equal(40_000, new FileInfo(Path.Combine(folder, "m", "a.onnx")).Length);
    }
}
