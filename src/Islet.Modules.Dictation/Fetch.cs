// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Islet.Core;

namespace Islet.Modules.Dictation;

/// <summary>Something to download: where from, and the only contents of it that will be kept.</summary>
internal sealed record Parcel(string Name, Uri Url, long Size, string Sha256);

internal enum FetchResult
{
    Done,

    /// <summary>The line went, or the server would not. What came so far is kept.</summary>
    Interrupted,

    /// <summary>What came is not what was asked for. Nothing of it is kept.</summary>
    Wrong,

    /// <summary>It could not be written down.</summary>
    Disk,
}

/// <summary>
/// Brings one file, over HTTPS only, and keeps it only if its SHA-256 is the one written in
/// this program. That is worth more than a checksum from the same server: whoever could
/// change the file there could not change what is written here.
/// </summary>
internal sealed class Fetch(Func<HttpMessageHandler> open)
{
    /// <summary>With nothing coming for this long, the line has gone.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(45);

    internal static string PartOf(string target) => target + ".part";

    internal async Task<FetchResult> GetAsync(Parcel parcel, string target, Action<long> progress, CancellationToken stop)
    {
        if (parcel.Url.Scheme != Uri.UriSchemeHttps) return FetchResult.Wrong;

        var part = PartOf(target);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var http = new HttpClient(open()) { Timeout = Timeout.InfiniteTimeSpan };

            // The bare name, as everywhere in Islet: nothing about this computer.
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(new ProductHeaderValue("Islet")));

            var result = await CopyAsync(http, parcel, part, progress, stop).ConfigureAwait(false);
            if (result != FetchResult.Done) return result;

            string hash;
            await using (var file = File.OpenRead(part))
                hash = Convert.ToHexString(await SHA256.HashDataAsync(file, stop).ConfigureAwait(false));

            if (!string.Equals(hash, parcel.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(part);
                Log.Write($"dictation: {parcel.Name} was not what it should be, and was deleted");
                return FetchResult.Wrong;
            }

            File.Move(part, target, overwrite: true);
            return FetchResult.Done;
        }
        catch (Exception ex) when (ex is HttpRequestException or HttpIOException)
        {
            Log.Write($"dictation: a download stopped ({ex.GetType().Name})");
            return FetchResult.Interrupted;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            Log.Write("dictation: a download stopped (nothing was coming)");
            return FetchResult.Interrupted;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"dictation: a download could not be written ({ex.GetType().Name})");
            return FetchResult.Disk;
        }
    }

    private async Task<FetchResult> CopyAsync(HttpClient http, Parcel parcel, string part, Action<long> progress, CancellationToken stop)
    {
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > parcel.Size)
        {
            File.Delete(part);
            have = 0;
        }

        progress(have);
        if (have == parcel.Size) return FetchResult.Done;

        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop);
        quiet.CancelAfter(Patience);

        using var request = new HttpRequestMessage(HttpMethod.Get, parcel.Url);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, quiet.Token).ConfigureAwait(false);

        // Both servers hand the request on to another. .NET does not follow one to plain HTTP;
        // this is so that it stays true if that ever changes.
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) return FetchResult.Wrong;

        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent))
        {
            Log.Write($"dictation: a server answered {(int)response.StatusCode}");
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) File.Delete(part);
            return FetchResult.Interrupted;
        }

        // A server may send all of it again. Then all of it is written again.
        var goesOn = have > 0 && response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == have;
        if (response.StatusCode == HttpStatusCode.PartialContent && !goesOn)
        {
            File.Delete(part);
            return FetchResult.Interrupted;
        }

        if (!goesOn) have = 0;
        await using var from = await response.Content.ReadAsStreamAsync(quiet.Token).ConfigureAwait(false);
        await using var to = new FileStream(part, goesOn ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);

        var buffer = new byte[1 << 16];
        int read;
        while ((read = await from.ReadAsync(buffer, quiet.Token).ConfigureAwait(false)) > 0)
        {
            have += read;
            if (have > parcel.Size)
            {
                // It is not the file, and there may be no end to it.
                to.Close();
                File.Delete(part);
                return FetchResult.Wrong;
            }

            await to.WriteAsync(buffer.AsMemory(0, read), stop).ConfigureAwait(false);
            progress(have);
            quiet.CancelAfter(Patience);
        }

        return have == parcel.Size ? FetchResult.Done : FetchResult.Interrupted;
    }
}
