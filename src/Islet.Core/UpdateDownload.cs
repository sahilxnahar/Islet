// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Islet.Core;

/// <summary>How far a download has got. Total is null when the server sent no length.</summary>
public readonly record struct DownloadProgress(long Bytes, long? Total)
{
    /// <summary>0 to 100, or null when the total is unknown.</summary>
    public int? Percent => Total is > 0 ? (int)Math.Min(100, Bytes * 100 / Total.Value) : null;

    /// <summary>"12.4 MB of 59.1 MB", or "12.4 MB" when there is nothing to count towards.</summary>
    public string Describe() =>
        Total is > 0
            ? $"{Megabytes(Bytes)} of {Megabytes(Total.Value)}"
            : Megabytes(Bytes);

    private static string Megabytes(long bytes) =>
        (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.CurrentCulture) + " MB";
}

/// <summary>
/// Fetching a release file and checking it against the checksum published beside it.
///
/// <para>
/// <b>What the checksum is worth, exactly.</b> The <c>.sha256</c> comes from the same
/// server, over the same TLS connection, as the file it describes. So it proves the
/// download arrived intact — a truncated response, a proxy that rewrote it, a disk
/// that wrote half of it — and it proves nothing else. It is <i>not</i> evidence that
/// the release is genuine: anyone who could serve a tampered installer could serve a
/// matching hash alongside it just as easily.
/// </para>
/// <para>
/// The thing that would be evidence is an Authenticode signature, and Islet does not
/// have one: there is no code-signing certificate for this project, so every binary
/// it ships is unsigned, and Windows says so with a SmartScreen warning on first run.
/// Nothing in this file or in the dialogs above it should be read as saying the
/// update has been verified in any stronger sense than "it is the file the server
/// sent, whole". <c>winget upgrade</c> is genuinely stronger, because winget checks a
/// hash recorded in microsoft/winget-pkgs — a different origin, reviewed by different
/// people — and the README says so.
/// </para>
/// <para>
/// The check is still worth doing. A half-downloaded 59 MB installer that gets run
/// anyway is a broken install with no explanation, and that is the failure this
/// prevents.
/// </para>
/// </summary>
public static class UpdateDownload
{
    /// <summary>
    /// Pulls out the hash from a <c>.sha256</c> file.
    ///
    /// <para>
    /// The conventional format is "&lt;hash&gt;  &lt;filename&gt;" — what
    /// <c>sha256sum</c> writes and reads — but a bare hash, a BSD-style
    /// "SHA256 (file) = hash", and whatever trailing newline a text editor added are
    /// all things that turn up in the wild. Anything that does not resolve to exactly
    /// 64 hex characters is rejected rather than guessed at: a checksum that is almost
    /// right is not a checksum.
    /// </para>
    /// </summary>
    public static bool TryParseChecksum(string? text, out string hash)
    {
        hash = "";
        if (string.IsNullOrWhiteSpace(text)) return false;

        // BSD style puts the hash last; sha256sum style puts it first. Taking the one
        // token of the right shape covers both without parsing either format.
        var candidate = text
            .Split([' ', '\t', '\r', '\n', '*'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(IsSha256Hex);

        if (candidate is null) return false;

        hash = candidate.ToUpperInvariant();
        return true;
    }

    private static bool IsSha256Hex(string token) =>
        token.Length == 64 && token.All(Uri.IsHexDigit);

    /// <summary>Whether the file on disk hashes to <paramref name="expected"/>.</summary>
    public static async Task<bool> MatchesAsync(
        string path, string expected, CancellationToken cancellationToken = default)
    {
        if (!TryParseChecksum(expected, out var wanted)) return false;

        await using var file = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false);

        // Ordinal, not a timing-safe comparison. There is no secret here to leak: the
        // expected hash was just downloaded from a public URL.
        return string.Equals(Convert.ToHexString(hash), wanted, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Downloads <paramref name="asset"/> into <paramref name="folder"/> and verifies
    /// it. Returns the path to the verified file, or null — and on null, nothing has
    /// been left behind that anything else could decide to run.
    ///
    /// <para>
    /// A release with no <c>.sha256</c> beside the file is refused outright rather
    /// than installed unverified. Skipping the check "just this once" is how a
    /// mechanism that exists to catch a corrupt download stops catching anything.
    /// </para>
    /// </summary>
    public static async Task<string?> FetchAsync(
        UpdateAsset asset,
        string folder,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (asset.ChecksumUrl is null)
        {
            Log.Write($"Update refused: the release publishes no checksum for {asset.Name}.");
            return null;
        }

        var target = Path.Combine(folder, asset.Name);

        try
        {
            Directory.CreateDirectory(folder);

            // Ten minutes is for the whole transfer on a slow line, not for one
            // response: a 200 MB zip over a hotel connection is a real case.
            using var http = Updater.NewClient(TimeSpan.FromMinutes(20));

            var published = await ReadTextAsync(http, asset.ChecksumUrl, cancellationToken).ConfigureAwait(false);
            if (!TryParseChecksum(published, out var expected))
            {
                Log.Write($"Update refused: {asset.Name}.sha256 does not contain a SHA-256.");
                return null;
            }

            await CopyAsync(http, asset.Url, target, progress, cancellationToken).ConfigureAwait(false);

            if (!await MatchesAsync(target, expected, cancellationToken).ConfigureAwait(false))
            {
                Log.Write($"Update refused: {asset.Name} does not match its published checksum. " +
                          "The downloaded file has been deleted.");
                TryDelete(target);
                return null;
            }

            Log.Write($"Downloaded and checked {asset.Name} ({expected[..8]}…).");
            return target;
        }
        catch (OperationCanceledException)
        {
            TryDelete(target);
            throw;
        }
        catch (Exception ex)
        {
            Log.Write($"Update download failed: {ex.Message}");
            TryDelete(target);
            return null;
        }
    }

    /// <summary>
    /// file:// and http(s) in one call, so the test seam exercises the same code path
    /// as a real release rather than a simplified stand-in of it.
    /// </summary>
    private static async Task<string> ReadTextAsync(HttpClient http, Uri url, CancellationToken cancellationToken) =>
        url.IsFile
            ? await File.ReadAllTextAsync(url.LocalPath, cancellationToken).ConfigureAwait(false)
            : await http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);

    private static async Task CopyAsync(
        HttpClient http, Uri url, string target, IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        Stream source;
        long? total;

        HttpResponseMessage? response = null;
        if (url.IsFile)
        {
            var file = new FileInfo(url.LocalPath);
            total = file.Length;
            source = file.OpenRead();
        }
        else
        {
            response = await http
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            total = response.Content.Headers.ContentLength;
            source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await using var destination = new FileStream(
                target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);

            var buffer = new byte[1 << 16];
            var copied = 0L;

            // Reported on every chunk rather than on a timer. A 64 KB chunk on a slow
            // line can be seconds apart, and the whole reason this exists is that a
            // silent thirty-second pause reads as a hang.
            progress?.Report(new DownloadProgress(0, total));

            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                copied += read;
                progress?.Report(new DownloadProgress(copied, total));
            }
        }
        finally
        {
            await source.DisposeAsync().ConfigureAwait(false);
            response?.Dispose();
        }
    }

    internal static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            Log.Write($"Could not clean up '{path}': {ex.Message}");
        }
    }
}
