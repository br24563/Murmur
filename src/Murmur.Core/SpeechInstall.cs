// Taken from SpeechSetup.cs, adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Formats.Tar;
using System.Net;
using System.Security.Cryptography;

namespace Murmur.Core;

public enum SpeechStage { Downloading, Checking, Unpacking, Loading, Ready, Failed }

/// <summary>Where an install is. <see cref="Fraction"/> is 0 to 1 within the stage; bytes are for downloads.</summary>
public sealed record SpeechProgress(SpeechStage Stage, double Fraction, long Done = 0, long Total = 0);

/// <summary>
/// Puts one speech model in a folder. Downloads resume (HTTP Range on a .part file), are checked against the pinned size and
/// SHA-256, and are unpacked there. Whatever stops it half way, the model only counts as installed when all of it is there.
/// </summary>
/// <param name="unzip">Opens the archive's compression. The app gives bzip2.</param>
/// <param name="free">Free bytes on the folder's disk, or null when unknown.</param>
public sealed class SpeechInstall(SpeechModel m, string folder, HttpClient http, Func<Stream, Stream> unzip, Func<long?> free, Action<SpeechProgress> report)
{
    /// <summary>How long a server may be silent.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);

    public bool Installed => SpeechModels.Installed(m,
        rel => { var f = new FileInfo(Path.Combine(folder, rel)); return f.Exists ? f.Length : null; },
        rel => { try { var p = Path.Combine(folder, rel); return File.Exists(p) ? File.ReadAllText(p) : null; } catch (IOException) { return null; } });

    /// <summary>Downloads, checks and unpacks. Stopping it keeps the .part file, so the next run goes on from there.</summary>
    public async Task Run(CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        // The fingerprint is in the name, so a newer Murmur never goes on with the download of an older one.
        var name = $"{m.Id}-{m.Sha256[..8]}.tar.bz2";
        foreach (var old in Directory.GetFiles(folder, m.Id + "*.tar.bz2*")) if (!Path.GetFileName(old).StartsWith(name, StringComparison.Ordinal)) File.Delete(old);
        var download = Path.Combine(folder, name);
        var part = download + ".part";
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (!File.Exists(download)) CheckSpace(have);
        if (!File.Exists(download) || new FileInfo(download).Length != m.Size)
            await Download(part, token);
        else File.Move(download, part, true);   // A finished archive whose unpack stopped: check it again first.
        await Check(part, token);
        File.Move(part, download, true);
        Unpack(download, token);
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

    /// <summary>Downloads to the .part file, going on from its end when the server allows it.</summary>
    private async Task Download(string part, CancellationToken token)
    {
        var have = SpeechModels.ResumeFrom(File.Exists(part) ? new FileInfo(part).Length : 0, m.Size);
        if (have == m.Size) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, m.Url);
        if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
        using var response = await Patiently(t => http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, t), token);
        // A sign-in page of a hotel or a company answers in place of the real server. Keep what came before.
        if (response.Content.Headers.ContentType?.MediaType == "text/html") throw new Halt("This network sent a web page instead of the speech model. If it wants you to sign in to use the internet, do that in a browser and try again.");
        var next = have == 0
            ? response.StatusCode == HttpStatusCode.OK ? SpeechModels.Next.Restart : SpeechModels.Next.Fail
            : SpeechModels.AfterRange((int)response.StatusCode, have, response.Content.Headers.ContentRange?.From, have, m.Size);
        switch (next)
        {
            case SpeechModels.Next.Complete: return;
            case SpeechModels.Next.Fail: throw new Halt($"The speech model cannot be downloaded right now (error {(int)response.StatusCode} from its source). Try again later.");
            case SpeechModels.Next.Restart: have = 0; break;
        }
        // Another size than expected means another file. Say so now, not after the whole download.
        if (response.Content.Headers.ContentLength is { } length && have + length != m.Size)
        {
            File.Delete(part);
            throw new Halt(SpeechModels.Replaced);
        }
        await using var output = new FileStream(part, have == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.None, 1 << 20, true);
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[1 << 20];
        long got = have, lastShown = -1;
        while (true)
        {
            int read;
            try { read = await Patiently(t => input.ReadAsync(buffer, t).AsTask(), token); }
            catch (IOException e) { throw new HttpRequestException("The speech model download was cut off.", e); }
            if (read == 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            got += read;
            if (got > m.Size) throw new Halt(SpeechModels.Replaced);
            if (got - lastShown >= m.Size / 400 || got == m.Size)
            {
                lastShown = got;
                report(new SpeechProgress(SpeechStage.Downloading, (double)got / m.Size, got, m.Size));
            }
        }
        // Without this the check would call it wrong and throw away all that came.
        if (got < m.Size) throw new HttpRequestException("The speech model download ended early.");
    }

    /// <summary>A silent server fails after a minute instead of hanging. The .part file keeps what came.</summary>
    private async Task<T> Patiently<T>(Func<CancellationToken, Task<T>> ask, CancellationToken token)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
        stall.CancelAfter(Patience);
        try { return await ask(stall.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new HttpRequestException("The speech model download stalled."); }
    }

    /// <summary>Size and SHA-256 of the whole file against the pinned values. A bad file is deleted, so the next try starts clean.</summary>
    private async Task Check(string part, CancellationToken token)
    {
        report(new SpeechProgress(SpeechStage.Checking, 0));
        string hex; long size;
        await using (var input = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true))
        {
            size = input.Length;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            long done = 0; int read, n = 0;
            while ((read = await input.ReadAsync(buffer, token)) > 0)
            {
                sha.AppendData(buffer, 0, read);
                done += read;
                if (++n % 32 == 0) report(new SpeechProgress(SpeechStage.Checking, (double)done / Math.Max(1, size)));
            }
            hex = Convert.ToHexString(sha.GetHashAndReset());
        }
        if (SpeechModels.Check(m, size, hex) is { } why)
        {
            File.Delete(part);
            throw new Halt(why);
        }
    }

    /// <summary>
    /// Unpacks only the expected files of the archive into a temporary folder, then moves the folder into place and
    /// writes the marker last. .NET reads tar itself.
    /// </summary>
    private void Unpack(string archive, CancellationToken token)
    {
        var final = Path.Combine(folder, SpeechModels.Home(m));
        var temp = final + ".unpack";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        try
        {
            using (var file = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            using (var bz = unzip(file))
            using (var tar = new TarReader(bz))
            {
                var written = new HashSet<string>();
                var buffer = new byte[1 << 20];
                var shown = -1;
                while (tar.GetNextEntry() is { } entry)
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null) continue;
                    if (SpeechModels.Entry(m, entry.Name) is not { } name) continue;
                    using (var output = File.Create(Path.Combine(temp, name)))
                    {
                        int read;
                        while ((read = entry.DataStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            output.Write(buffer, 0, read);
                            var pct = (int)(100 * file.Position / Math.Max(1, file.Length));
                            if (pct != shown) { shown = pct; report(new SpeechProgress(SpeechStage.Unpacking, pct / 100.0)); }
                        }
                        // To the disk itself: after a power cut a file could be full of zeros, and such a model hears rubbish.
                        output.Flush(true);
                    }
                    written.Add(name);
                }
                if (m.Files.Any(f => !written.Contains(f))) throw new Halt("The speech model archive is missing files. Try again.");
            }
            if (Directory.Exists(final)) Directory.Delete(final, true);
            Directory.Move(temp, final);
            File.WriteAllText(Path.Combine(final, SpeechModels.Marker), m.Sha256);
        }
        catch
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (Exception) { /* The next try clears it. */ }
            throw;
        }
    }
}
