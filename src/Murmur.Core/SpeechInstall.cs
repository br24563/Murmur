// Taken from SpeechSetup.cs, adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Formats.Tar;
using System.Net;
using System.Security.Cryptography;

namespace Murmur.Core;

public enum SpeechStage { Downloading, Unpacking, Loading, Ready, Failed }

/// <summary>Where an install is. <see cref="Fraction"/> is 0 to 1 within the stage; bytes are for downloads.</summary>
public sealed record SpeechProgress(SpeechStage Stage, double Fraction, long Done = 0, long Total = 0);

/// <summary>
/// Puts one speech model in a folder. Downloads resume (HTTP Range on a .part file). Every file is checked against its pinned
/// size and SHA-256 while it is unpacked in a temporary folder, and only a whole and right set is moved into place.
/// </summary>
/// <param name="unzip">Opens the archive's compression. The app gives bzip2.</param>
/// <param name="free">Free bytes on the folder's disk, or null when unknown.</param>
public sealed class SpeechInstall(SpeechModel m, string folder, HttpClient http, Func<Stream, Stream> unzip, Func<long?> free, Action<SpeechProgress> report)
{
    /// <summary>How long a server may be silent.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);

    private string Home => Path.Combine(folder, m.Id);

    public bool Installed
    {
        get
        {
            string? mark = null;
            try { var p = Path.Combine(Home, SpeechModels.Marker); if (File.Exists(p)) mark = File.ReadAllText(p); } catch (IOException) { }
            return SpeechModels.Installed(m, n => { var f = new FileInfo(Path.Combine(Home, n)); return f.Exists ? f.Length : null; }, mark);
        }
    }

    /// <summary>Downloads, unpacks and checks. Stopping it keeps the .part file, so the next run goes on from there.</summary>
    public async Task Run(CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        // The mark is in the name, so a newer Murmur never goes on with the download of an older one.
        var name = $"{m.Id}-{m.Mark[..8]}.tar.bz2";
        foreach (var old in Directory.GetFiles(folder, m.Id + "*.tar.bz2*")) if (!Path.GetFileName(old).StartsWith(name, StringComparison.Ordinal)) File.Delete(old);
        // It has this name only when all of it came. Then an unpack that stopped needs no new download.
        var download = Path.Combine(folder, name);
        if (!File.Exists(download))
        {
            var part = download + ".part";
            CheckSpace(File.Exists(part) ? new FileInfo(part).Length : 0);
            await Download(part, token);
            File.Move(part, download, true);
            File.Delete(Tag(part));
        }
        try { Unpack(download, token); }
        // Not this model, or damaged on the way: the next try starts clean. A stop or a full disk says nothing against it.
        catch (Exception e) when (e is EndOfStreamException or not (OperationCanceledException or IOException or UnauthorizedAccessException)) { File.Delete(download); throw; }
        File.Delete(download);
    }

    /// <summary>What to tell the owner when it did not work.</summary>
    public static string Why(Exception e) => e switch
    {
        Halt d => d.Message,
        HttpRequestException => "Could not download the speech model. Check the internet connection and try again; it goes on where it stopped.",
        IOException when (e.HResult & 0xFFFF) is 0x70 or 0x27 => "The disk is full. Make room for the speech model and try again; it goes on where it stopped.",
        IOException or UnauthorizedAccessException => "Could not save the speech model. Another program may be using its files. Try again.",
        _ => "Could not install the speech model. Try again.",
    };

    private void CheckSpace(long have)
    {
        var need = SpeechModels.SpaceNeeded(m) - have;
        if (free() < need) throw new Halt($"Not enough free disk space for the speech model. It needs about {need / 1_000_000} MB on {Path.GetPathRoot(Path.GetFullPath(folder))}. Make room and try again.");
    }

    /// <summary>Which version of the file at the source a .part file belongs to.</summary>
    private static string Tag(string part) => part + ".tag";

    /// <summary>Downloads to the .part file, going on from its end when the source still has the same file.</summary>
    private async Task Download(string part, CancellationToken token)
    {
        var tag = File.Exists(part) && File.Exists(Tag(part)) ? File.ReadAllText(Tag(part)) : "";
        var have = tag.Length > 0 ? new FileInfo(part).Length : 0;
        if (have > 0 && !await Fetch(part, have, tag, token)) have = 0;
        if (have == 0) await Fetch(part, 0, "", token);
    }

    /// <summary>False when the source cannot go on from there.</summary>
    private async Task<bool> Fetch(string part, long have, string tag, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, m.Url);
        if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
        using var response = await Patiently(t => http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, t), token);
        var (status, content) = (response.StatusCode, response.Content.Headers);
        // A sign-in page of a hotel or a company answers in place of the real server. Keep what came before.
        if (content.ContentType?.MediaType == "text/html") throw new Halt("This network sent a web page instead of the speech model. If it wants you to sign in to use the internet, do that in a browser and try again.");
        var now = response.Headers.ETag?.ToString() ?? "";
        long? total;
        if (status == HttpStatusCode.RequestedRangeNotSatisfiable && have > 0) return content.ContentRange?.Length == have && now == tag;
        if (status == HttpStatusCode.PartialContent && have > 0)
        {
            if (now != tag || content.ContentRange?.From != have) return false;
            total = content.ContentRange.Length;
        }
        else if (status == HttpStatusCode.OK) { have = 0; total = content.ContentLength; }
        else throw new Halt($"The speech model cannot be downloaded right now (error {(int)status} from its source). Try again later.");
        if (total is not { } all) throw new HttpRequestException("The source does not say how long the speech model is.");
        if (all > SpeechModels.MostDownload(m)) throw new Halt(SpeechModels.Replaced);
        if (have == 0) { File.Delete(part); File.WriteAllText(Tag(part), now); }

        await using var output = new FileStream(part, FileMode.Append, FileAccess.Write, FileShare.None, 1 << 20, true);
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[1 << 20];
        long got = have, lastShown = -1;
        while (got < all)
        {
            int read;
            try { read = await Patiently(t => input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, all - got)), t).AsTask(), token); }
            catch (IOException e) { throw new HttpRequestException("The speech model download was cut off.", e); }
            if (read == 0) throw new HttpRequestException("The speech model download ended early.");
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            got += read;
            if (got - lastShown >= all / 400 || got == all)
            {
                lastShown = got;
                report(new SpeechProgress(SpeechStage.Downloading, (double)got / all, got, all));
            }
        }
        return true;
    }

    /// <summary>A silent server fails after a minute instead of hanging. The .part file keeps what came.</summary>
    private async Task<T> Patiently<T>(Func<CancellationToken, Task<T>> ask, CancellationToken token)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
        stall.CancelAfter(Patience);
        try { return await ask(stall.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new HttpRequestException("The speech model download stalled."); }
    }

    /// <summary>Reads on only as long as the archive is not larger than this model can be.</summary>
    private sealed class Limited(Stream from, long most) : Stream
    {
        private long left = most;
        public override int Read(Span<byte> to) { var n = from.Read(to); return (left -= n) < 0 ? throw new Halt(SpeechModels.Replaced) : n; }
        public override int Read(byte[] to, int at, int count) => Read(to.AsSpan(at, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// Unpacks the pinned files into a temporary folder and checks each one on the way. Only when all are there and right does
    /// the folder move into place, and the mark is written last.
    /// </summary>
    private void Unpack(string archive, CancellationToken token)
    {
        var temp = Home + ".unpack";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        try
        {
            using (var file = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            using (var zip = unzip(file))
            using (var tar = new TarReader(new Limited(zip, SpeechModels.MostUnpacked(m))))
            {
                var right = new HashSet<string>();
                var buffer = new byte[1 << 20];
                var shown = -1;
                while (right.Count < m.Files.Count && tar.GetNextEntry() is { } entry)
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null) continue;
                    if (SpeechModels.Entry(m, entry.Name) is not { } want) continue;
                    if (entry.Length != want.Size) throw new Halt(SpeechModels.Replaced);
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    using (var output = File.Create(Path.Combine(temp, want.Name)))
                    {
                        int read;
                        while ((read = entry.DataStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            sha.AppendData(buffer, 0, read);
                            output.Write(buffer, 0, read);
                            var pct = (int)(100 * file.Position / Math.Max(1, file.Length));
                            if (pct != shown) { shown = pct; report(new SpeechProgress(SpeechStage.Unpacking, pct / 100.0)); }
                        }
                        // To the disk itself: after a power cut a file could be full of zeros, and such a model hears rubbish.
                        output.Flush(true);
                    }
                    if (Convert.ToHexStringLower(sha.GetHashAndReset()) != want.Sha256) throw new Halt(SpeechModels.Replaced);
                    right.Add(want.Name);
                }
                if (right.Count < m.Files.Count) throw new Halt(SpeechModels.Replaced);
            }
            if (Directory.Exists(Home)) Directory.Delete(Home, true);
            Directory.Move(temp, Home);
            File.WriteAllText(Path.Combine(Home, SpeechModels.Marker), m.Mark);
        }
        catch
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (Exception) { /* The next try clears it. */ }
            throw;
        }
    }
}
