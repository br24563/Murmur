// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Security.Cryptography;
using System.Text;

namespace Murmur.Core;

/// <summary>One file that must be there after an install, exactly as it was looked at.</summary>
public sealed record SpeechFile(string Name, long Size, string Sha256);

/// <summary>An earlier Murmur's install that is still good: the mark it left and the files it has.</summary>
public sealed record EarlierSpeech(string Mark, IReadOnlyList<string> Files);

/// <summary>
/// One downloadable speech model: an archive with one folder in it. Not the archive is pinned but every file taken out of it, so
/// the source may pack the same files anew. <see cref="Size"/> is about what is downloaded, to show and to set a limit.
/// </summary>
public sealed record SpeechModel(string Id, string Url, long Size, string Folder, IReadOnlyList<SpeechFile> Files, IReadOnlyList<EarlierSpeech> Earlier)
{
    public string SizeText => $"{Size / 1_000_000} MB";

    /// <summary>Changes when any pinned file does. It names the download, and marks a finished install.</summary>
    public string Mark { get; } = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(Files.Select(f => $"{f.Name} {f.Size} {f.Sha256}\n")))));
}

/// <summary>The pinned model and the rules for installing it. No file or network calls, so they are tested anywhere.</summary>
public static class SpeechModels
{
    public const string Replaced = "The speech model was replaced at its source since this Murmur was made, so I did not use it. Get the newest Murmur and try again.";

    /// <summary>
    /// NVIDIA Parakeet TDT 0.6B v2 (English), the official sherpa-onnx int8 export. Release "asr-models" of k2-fsa/sherpa-onnx.
    /// The files were read on 2026-12-25. The encoder is in two files since that day; its weights and operations are the ones
    /// from before, compared piece by piece, so an earlier install stays good.
    /// </summary>
    public static readonly SpeechModel Parakeet = new(
        "parakeet-tdt-0.6b-v2-int8",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8.tar.bz2",
        482_424_266, "sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8",
        [
            new("encoder.int8.onnx", 42_502_569, "742e2e690c0e3c4196a7563c78152828e6c11a8c91f8c9152844ea8541355837"),
            new("encoder.int8.weights", 609_820_416, "b6678f0e972a038eb45f0f891c3a6be4a810131570e1d4b4702112a7b5aacfbb"),
            new("decoder.int8.onnx", 7_257_753, "4d097bae3bac5c96018d5293ba39f1b657296102b142affda40378f38b020f41"),
            new("joiner.int8.onnx", 1_739_080, "77a29f3e5ac7d37074e0af465391b80f314015d5b97f0f90c6c7767f1d56f428"),
            new("tokens.txt", 9_384, "ec182b70dd42113aff6c5372c75cac58c952443eb22322f57bbd7f53977d497d"),
        ],
        [new("a9f4d77966a4e739464084347424dbaf284f905534cf9864b76bdeb684de4bcc", ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"])]);

    /// <summary>Written last, so a half-unpacked folder never counts. It holds <see cref="SpeechModel.Mark"/>.</summary>
    public const string Marker = "installed.txt";

    /// <summary>Every file is there in its pinned size and the mark is right, or it is a whole install of an earlier Murmur.</summary>
    /// <param name="sizeOf">Size of a file in the model's folder, or null when missing.</param>
    /// <param name="mark">What the marker says, or null.</param>
    public static bool Installed(SpeechModel m, Func<string, long?> sizeOf, string? mark) =>
        mark?.Trim() is { } was && (was == m.Mark ? m.Files.All(f => sizeOf(f.Name) == f.Size) : m.Earlier.Any(e => e.Mark == was && e.Files.All(f => sizeOf(f) > 0)));

    /// <summary>
    /// The pinned file to unpack an archive entry to, or null to skip it. Only the expected files inside the expected top
    /// folder count, so an entry can never write outside the model folder ("../", absolute paths, extra files).
    /// </summary>
    public static SpeechFile? Entry(SpeechModel m, string name)
    {
        var n = name.Replace('\\', '/');
        if (n.StartsWith("./", StringComparison.Ordinal)) n = n[2..];
        var parts = n.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 && parts[0] == m.Folder ? m.Files.FirstOrDefault(f => f.Name == parts[1]) : null;
    }

    /// <summary>The most a repacked archive may have to download.</summary>
    public static long MostDownload(SpeechModel m) => m.Size * 3 / 2;
    /// <summary>The most it may hold once unpacked, with what Murmur skips. More is not this model.</summary>
    public static long MostUnpacked(SpeechModel m) => Unpacked(m) * 11 / 10 + 50_000_000;
    private static long Unpacked(SpeechModel m) => m.Files.Sum(f => f.Size);
    public static long SpaceNeeded(SpeechModel m) => m.Size + Unpacked(m);
}
