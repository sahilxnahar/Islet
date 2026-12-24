// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using Islet.Core;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation;

internal enum StoreProblem
{
    None,
    Interrupted,
    Wrong,
    Disk,
    NoRoom,
    InUse,
}

/// <summary>
/// The engine and the model on disk. Neither comes with Islet: both are downloaded when the
/// user presses the button that says so, and at no other time.
/// </summary>
internal sealed class EngineStore
{
    private const string EngineFolderName = "engine-0.6.0";

    /// <summary>The release, and one exact version of the model. Neither address can start to mean something else.</summary>
    internal static readonly Parcel EngineParcel = new(
        "transcribe-0.6.0.tar.gz",
        new Uri("https://github.com/handy-computer/transcribe.cpp/releases/download/v0.6.0/transcribe-native-0.6.0-windows-x86_64-cpu-vulkan.tar.gz"),
        18_044_508,
        "d30604227513b5b6545544940806379b5d4e2349efd47265d4db6611cdab453f");

    internal static readonly Parcel ModelParcel = new(
        "nemotron-3.5-asr-streaming-0.6b-Q4_K_M.gguf",
        new Uri("https://huggingface.co/handy-computer/nemotron-3.5-asr-streaming-0.6b-gguf/resolve/53ce288f69326b415aeef030cfcb02a08a8096dd/nemotron-3.5-asr-streaming-0.6b-Q4_K_M.gguf"),
        495_831_520,
        "41c99fa5fb6f3d35f68e79adc3e755eca2232a8d921178bd647b71194792b8fd");

    private readonly string _folder;
    private CancellationTokenSource? _stop;

    internal EngineStore(string? folder = null) => _folder = folder ?? Path.Combine(Log.Directory, "dictation");

    // ---- replaced by the checks ----

    internal Func<HttpMessageHandler> Open { get; init; } = static () => new SocketsHttpHandler();

    internal Parcel Engine { get; init; } = EngineParcel;

    internal Parcel Model { get; init; } = ModelParcel;

    internal EngineFile[] Programs { get; init; } = EngineFiles.All;

    internal Func<string, long> FreeSpace { get; init; } = static folder => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;

    // ---- what there is ----

    internal string EngineFolder => Path.Combine(_folder, EngineFolderName);

    internal string ModelPath => Path.Combine(_folder, Model.Name);

    private string EngineArchive => Path.Combine(_folder, Engine.Name);

    internal long DownloadSize => Engine.Size + Model.Size;

    /// <summary>By name and size. The programs are checked properly each time they are loaded.</summary>
    internal bool IsReady => WasReady = HasEngine && Has(ModelPath, Model.Size);

    /// <summary>The last answer, for the command palette, which must not wait for a disk.</summary>
    internal bool WasReady { get; private set; }

    private bool HasEngine => Array.TrueForAll(Programs, f => Has(Path.Combine(EngineFolder, f.Name), f.Size));

    private static bool Has(string path, long size) => new FileInfo(path) is { Exists: true } file && file.Length == size;

    /// <summary>Whether there is anything to remove.</summary>
    internal bool HasAnything => Directory.Exists(_folder);

    /// <summary>What an interrupted download left, so that the button can say "Go on".</summary>
    internal bool HasPart => !IsReady && (File.Exists(Fetch.PartOf(ModelPath)) || File.Exists(Fetch.PartOf(EngineArchive)) || HasEngine);

    internal bool IsDownloading => _stop is not null;

    internal long Downloaded { get; private set; }

    internal StoreProblem Problem { get; private set; }

    /// <summary>From any thread.</summary>
    internal event Action? Changed;

    // ---- the button ----

    internal async Task DownloadAsync()
    {
        if (_stop is not null || IsReady) return;

        using var stop = new CancellationTokenSource();
        _stop = stop;
        (Problem, Downloaded) = (StoreProblem.None, 0);
        Changed?.Invoke();
        try
        {
            Problem = await Task.Run(() => BringAsync(stop.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // What came so far stays, and the page says so.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"dictation: the download could not be put away ({ex.GetType().Name})");
            Problem = StoreProblem.Disk;
        }
        finally
        {
            _stop = null;
        }

        Log.Write($"dictation: download {(IsReady ? "finished" : "ended: " + Problem)}");
        Changed?.Invoke();
    }

    internal void StopDownload() => _stop?.Cancel();

    private async Task<StoreProblem> BringAsync(CancellationToken stop)
    {
        Directory.CreateDirectory(_folder);

        // With a little over, for the engine to be unpacked and Windows to go on working.
        var part = new FileInfo(Fetch.PartOf(ModelPath));
        var needed = DownloadSize - (part.Exists ? part.Length : 0) + (200L << 20);
        if (FreeSpace(_folder) < needed) return StoreProblem.NoRoom;

        var fetch = new Fetch(Open);
        if (!HasEngine)
        {
            var got = await fetch.GetAsync(Engine, EngineArchive, bytes => Report(bytes), stop).ConfigureAwait(false);
            if (got != FetchResult.Done) return Say(got);
            Unpack(EngineArchive, EngineFolder, Programs);
            File.Delete(EngineArchive);
            if (!HasEngine) return StoreProblem.Wrong;
        }

        return Has(ModelPath, Model.Size)
            ? StoreProblem.None
            : Say(await fetch.GetAsync(Model, ModelPath, bytes => Report(Engine.Size + bytes), stop).ConfigureAwait(false));

        static StoreProblem Say(FetchResult result) => result switch
        {
            FetchResult.Done => StoreProblem.None,
            FetchResult.Wrong => StoreProblem.Wrong,
            FetchResult.Disk => StoreProblem.Disk,
            _ => StoreProblem.Interrupted,
        };
    }

    private void Report(long bytes)
    {
        // Every half megabyte. The page needs no more, and there are eight thousand pieces.
        if (bytes - Downloaded is >= 0 and < 1 << 19 && bytes != DownloadSize) return;
        Downloaded = bytes;
        Changed?.Invoke();
    }

    /// <summary>
    /// Takes the programs that are in the list and the licences, and nothing else. A name out
    /// of the archive is only ever compared, never used as a place to write to.
    /// </summary>
    internal static void Unpack(string archive, string folder, EngineFile[] programs)
    {
        Directory.CreateDirectory(folder);
        using var file = File.OpenRead(archive);
        using var plain = new GZipStream(file, CompressionMode.Decompress);
        using var tar = new TarReader(plain);

        var licences = 0;
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null) continue;

            var name = entry.Name[(entry.Name.LastIndexOf('/') + 1)..];
            var program = Array.Find(programs, p => p.Name == name);
            if (program is not null) entry.ExtractToFile(Path.Combine(folder, program.Name), overwrite: true);
            else if (name == "LICENSE") entry.ExtractToFile(Path.Combine(folder, $"LICENSE-{++licences}.txt"), overwrite: true);
        }
    }

    /// <summary>Everything, including half a download. The speech process has to have ended first.</summary>
    internal void Remove()
    {
        if (_stop is not null) return;
        Problem = StoreProblem.None;
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
            Log.Write("dictation: engine and model removed");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"dictation: not everything could be removed ({ex.GetType().Name})");
            Problem = StoreProblem.InUse;
        }

        _ = IsReady;

        Changed?.Invoke();
    }
}
