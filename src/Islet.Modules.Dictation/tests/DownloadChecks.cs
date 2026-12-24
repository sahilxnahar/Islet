// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation.Tests;

/// <summary>A server that is not there, and everything that was asked of it.</summary>
internal sealed class PretendServer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    internal static readonly List<HttpRequestMessage> Asked = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Asked) Asked.Add(request);
        cancellationToken.ThrowIfCancellationRequested();
        var response = answer(request);
        response.RequestMessage ??= request;
        return Task.FromResult(response);
    }

    /// <summary>All of it, or the rest of it, as a real one does.</summary>
    internal static HttpResponseMessage Serve(HttpRequestMessage request, byte[] file, int? stopAfter = null)
    {
        var from = (int)(request.Headers.Range?.Ranges.Single().From ?? 0);
        var rest = file[from..];
        var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(stopAfter is { } stop ? rest[..stop] : rest)),
        };
        if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, file.Length - 1, file.Length);
        return response;
    }
}

/// <summary>A line on which nothing more comes.</summary>
internal sealed class DeadStream : MemoryStream
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }
}

internal static partial class Checks
{
    private static readonly Uri Somewhere = new("https://example.test/file");

    private static byte[] Bytes(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static void FetchChecks()
    {
        Console.WriteLine("Downloading");
        var file = Bytes(300_000, 1);
        var parcel = new Parcel("file", Somewhere, file.Length, Hash(file));
        var target = Path.Combine(Scratch("fetch"), "file");
        var part = Fetch.PartOf(target);
        var last = 0L;

        Check("a whole file arrives", Get(r => PretendServer.Serve(r, file)) == FetchResult.Done && Same() && last == file.Length);
        Check("it says only \"Islet\"", PretendServer.Asked[^1].Headers.UserAgent.ToString() == "Islet" && PretendServer.Asked[^1].Headers.Count() == 1);
        Clear();

        Check("a line that goes keeps what came", Get(r => PretendServer.Serve(r, file, 100_000)) == FetchResult.Interrupted && new FileInfo(part).Length == 100_000 && !File.Exists(target));
        Check("and goes on from there", Get(r => PretendServer.Serve(r, file)) == FetchResult.Done && Same() && PretendServer.Asked[^1].Headers.Range?.ToString() == "bytes=100000-");
        Clear();

        File.WriteAllBytes(part, file[..100_000]);
        Check("a server that sends all of it again is not added to the end", Get(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) }) == FetchResult.Done && Same());
        Clear();

        File.WriteAllBytes(part, file[..100_000]);
        Check("a server that sends some other part starts it again", Get(_ => Partial(file[50_000..], 50_000)) == FetchResult.Interrupted && !File.Exists(part));
        File.WriteAllBytes(part, file[..100_000]);
        Check("so does one that will not go on", Get(_ => new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable)) == FetchResult.Interrupted && !File.Exists(part));

        var changed = (byte[])file.Clone();
        changed[200_000] ^= 1;
        Check("one bit different is refused and deleted", Get(r => PretendServer.Serve(r, changed)) == FetchResult.Wrong && Nothing());
        File.WriteAllBytes(part, changed);
        Check("also when the wrong bit was on the disk already", Get(r => PretendServer.Serve(r, file)) == FetchResult.Wrong && Nothing());
        Check("longer than it should be is refused before the end of it", Get(_ => new HttpResponseMessage { Content = new ByteArrayContent([.. file, .. Bytes(200_000, 2)]) }) == FetchResult.Wrong && Nothing());
        Check("a page that says no is not kept", Get(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent(file) }) == FetchResult.Interrupted && Nothing());

        var asked = PretendServer.Asked.Count;
        parcel = parcel with { Url = new Uri("http://example.test/file") };
        Check("plain HTTP is not even asked", Get(r => PretendServer.Serve(r, file)) == FetchResult.Wrong && PretendServer.Asked.Count == asked);
        parcel = parcel with { Url = Somewhere };
        Check("being handed on to plain HTTP is refused", Get(_ => new HttpResponseMessage { Content = new ByteArrayContent(file), RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://example.test/file") }) == FetchResult.Wrong && Nothing());
        Check("when nothing comes any more it gives up", Get(_ => new HttpResponseMessage { Content = new StreamContent(new DeadStream()) }) == FetchResult.Interrupted);
        Check("the real one is given up on after 45 seconds, not at once", new Fetch(static () => throw new InvalidOperationException()).Patience == TimeSpan.FromSeconds(45));
        Check("both real addresses are HTTPS and can only mean one file",
            EngineStore.EngineParcel.Url is { Scheme: "https", Host: "github.com" } e && e.AbsolutePath.Contains("/v0.6.0/", StringComparison.Ordinal) &&
            EngineStore.ModelParcel.Url is { Scheme: "https", Host: "huggingface.co" } m && m.AbsolutePath.Contains("/resolve/53ce288f69326b415aeef030cfcb02a08a8096dd/", StringComparison.Ordinal) &&
            EngineStore.EngineParcel.Sha256.Length == 64 && EngineStore.ModelParcel.Sha256.Length == 64);

        FetchResult Get(Func<HttpRequestMessage, HttpResponseMessage> answer) =>
            new Fetch(() => new PretendServer(answer)) { Patience = TimeSpan.FromMilliseconds(300) }.GetAsync(parcel, target, bytes => last = bytes, CancellationToken.None).GetAwaiter().GetResult();
        bool Same() => File.ReadAllBytes(target).AsSpan().SequenceEqual(file) && !File.Exists(part);
        bool Nothing() => !File.Exists(target) && !File.Exists(part);
        void Clear() => File.Delete(target);
        static HttpResponseMessage Partial(byte[] body, long from)
        {
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(body) };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, from + body.Length - 1);
            return response;
        }
    }

    private static readonly byte[] PretendDll = Bytes(5000, 3);

    private static readonly EngineFile[] PretendPrograms = [new("transcribe.dll", 5000, Hash(PretendDll)), new("ggml.dll", 5000, Hash(PretendDll))];

    private static byte[] Archive(params string[] names)
    {
        var bytes = new MemoryStream();
        using (var zip = new GZipStream(bytes, CompressionLevel.Fastest))
        using (var tar = new TarWriter(zip))
        {
            foreach (var name in names) tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(PretendDll) });
        }

        return bytes.ToArray();
    }

    /// <summary>A store that a pretend server fills, in a folder of its own.</summary>
    private static EngineStore Store(string name, Func<HttpRequestMessage, HttpResponseMessage>? answer = null, byte[]? archive = null, long free = long.MaxValue)
    {
        archive ??= Archive("engine/transcribe.dll", "engine/ggml.dll", "engine/ggml-vulkan.dll", "engine/licenses/LICENSE", "engine/licenses/ggml/LICENSE");
        var model = Bytes(900_000, 5);
        return new EngineStore(Path.Combine(Scratch("stores"), name))
        {
            Engine = new Parcel("engine.tar.gz", new Uri("https://example.test/engine"), archive.Length, Hash(archive)),
            Model = new Parcel("model.gguf", new Uri("https://example.test/model"), model.Length, Hash(model)),
            Programs = PretendPrograms,
            FreeSpace = _ => free,
            Open = () => new PretendServer(answer ?? (r => PretendServer.Serve(r, r.RequestUri!.AbsolutePath == "/engine" ? archive : model))),
        };
    }

    private static void StoreChecks()
    {
        Console.WriteLine("The engine and the model on disk");
        var asked = PretendServer.Asked.Count;
        var store = Store("plain");
        Check("to begin with there is nothing, and nobody is asked for it", store is { IsReady: false, HasAnything: false, HasPart: false } && PretendServer.Asked.Count == asked);
        store.DownloadAsync().GetAwaiter().GetResult();
        Check("the button brings both", store is { IsReady: true, Problem: StoreProblem.None, IsDownloading: false } && PretendServer.Asked.Count == asked + 2);
        var there = Directory.GetFiles(store.EngineFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Check("the engine is unpacked without its Vulkan part and with its licences", there.SequenceEqual(["LICENSE-1.txt", "LICENSE-2.txt", "ggml.dll", "transcribe.dll"]), string.Join(' ', there));
        Check("and the archive is not kept", Directory.GetFiles(Path.GetDirectoryName(store.ModelPath)!).Length == 1);
        store.DownloadAsync().GetAwaiter().GetResult();
        Check("with both there, nobody is asked again", PretendServer.Asked.Count == asked + 2);
        File.AppendAllText(store.ModelPath, "x");
        Check("a model of another size does not count", !store.IsReady);
        store.Remove();
        Check("removing takes everything", store is { HasAnything: false, IsReady: false, Problem: StoreProblem.None });

        var evil = Store("evil", archive: Archive("../../../evil.dll", "engine/../../transcribe.dll", "C:/ggml.dll", "engine/extra.dll"));
        evil.DownloadAsync().GetAwaiter().GetResult();
        Check("names in an archive cannot choose where a file goes",
            Directory.GetFiles(evil.EngineFolder).Length == 2 && Directory.GetFiles(Log(), "evil.dll", SearchOption.AllDirectories).Length == 0);

        var full = Store("full", free: 1 << 20);
        asked = PretendServer.Asked.Count;
        full.DownloadAsync().GetAwaiter().GetResult();
        Check("with no room, it says so before it asks for anything", full.Problem == StoreProblem.NoRoom && PretendServer.Asked.Count == asked);

        var model = Bytes(900_000, 5);
        var tries = 0;
        var packed = Archive("engine/transcribe.dll", "engine/ggml.dll");
        var half = Store("half", r => r.RequestUri!.AbsolutePath == "/engine"
            ? PretendServer.Serve(r, packed)
            : PretendServer.Serve(r, model, tries++ == 0 ? 400_000 : null), packed);
        half.DownloadAsync().GetAwaiter().GetResult();
        Check("half a download is remembered", half is { IsReady: false, HasPart: true, Problem: StoreProblem.Interrupted });
        half.DownloadAsync().GetAwaiter().GetResult();
        Check("and the button goes on with it", half.IsReady && PretendServer.Asked[^1].Headers.Range?.ToString() == "bytes=400000-");

        var held = new ManualResetEventSlim();
        var slow = Store("slow", _ =>
        {
            held.Set();
            return new HttpResponseMessage { Content = new StreamContent(new DeadStream()) };
        });
        var going = slow.DownloadAsync();
        held.Wait(5000);
        asked = PretendServer.Asked.Count;
        slow.DownloadAsync().GetAwaiter().GetResult();
        slow.Remove();
        Check("a second press does nothing while it is under way", slow.IsDownloading && PretendServer.Asked.Count == asked);
        slow.StopDownload();
        Check("the stop button stops it", going.Wait(5000) && slow is { IsDownloading: false, IsReady: false, Problem: StoreProblem.None });

        Check("the size on the button is the size of both", EngineStoreSize() is "514 MB", EngineStoreSize());

        static string Log() => Islet.Core.Log.Directory;
        static string EngineStoreSize() => DictationSettingsView.Megabytes(new EngineStore().DownloadSize);
    }
}
