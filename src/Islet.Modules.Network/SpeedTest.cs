// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Islet.Core;

namespace Islet.Modules.Network;

/// <summary>One finished test. Megabits per second, the way every other speed test says it.</summary>
/// <param name="TakenUtc">When it ran. Stored in UTC, shown in local time.</param>
/// <param name="DownMbps">Null when that half did not finish.</param>
/// <param name="LatencyMs">The smallest round trip seen, not the average: the average measures the queue.</param>
/// <param name="JitterMs">How far the round trips spread. Null when fewer than two were had.</param>
/// <param name="BytesSent">What this run actually cost, counted rather than estimated.</param>
internal sealed record SpeedResult(
    DateTime TakenUtc,
    double? DownMbps,
    double? UpMbps,
    double? LatencyMs,
    double? JitterMs,
    long BytesReceived,
    long BytesSent)
{
    internal long BytesUsed => BytesReceived + BytesSent;
}

/// <summary>What the test is doing right now, for the line under the button.</summary>
internal enum SpeedStage
{
    Idle = 0,
    Latency = 1,
    Download = 2,
    Upload = 3,
    Done = 4,
}

/// <summary>
/// The one thing in this module that sends anything, and the second thing in the whole of
/// Islet — the update check is the first.
///
/// <para><b>It runs when the button is pressed and at no other time.</b> There is no timer,
/// nothing at start-up, and no setting that can turn it on: a stored "run the speed test"
/// flag would be a thing that phones out without anybody watching, which is exactly what
/// rule 3 of CONTRIBUTING.md exists to prevent. The page names the host and the size before
/// the first press.</para>
///
/// <para><b>What leaves this machine.</b> An HTTPS GET of
/// <c>speed.cloudflare.com/__down?bytes=N</c> and an HTTPS POST of N zero bytes to
/// <c>/__up</c>, carrying a User-Agent of the bare word "Islet" — the same one the update
/// check sends, identical for every copy of Islet, with no version in it. No account, no
/// key, no token, no cookie, no identifier, no query string beyond the byte count, and
/// nothing about this computer. Cloudflare sees what it would see from any HTTP client: an
/// IP address and a request. Islet keeps no record of the test anywhere but on this machine.</para>
///
/// <para><b>Why Cloudflare.</b> It is the one host checked that passes all three of the
/// tests this feature was held to: it does not publish the client's IP address, it needs no
/// key, and its terms do not forbid a desktop client. The reasoning, the clauses and the
/// alternatives ruled out are in README.md beside this file.</para>
/// </summary>
internal static class SpeedTest
{
    /// <summary>The host, in one place, so the page can name exactly what it will contact.</summary>
    internal const string Host = "speed.cloudflare.com";

    /// <summary>
    /// Where the requests go. Settable only so the checks can point it at a pretend server
    /// on this computer; nothing in the app ever changes it, and the page always names
    /// <see cref="Host"/> rather than this.
    /// </summary>
    internal static string BaseAddress { get; set; } = "https://" + Host;

    // The plan, fixed rather than adaptive, so that the number the page promises beforehand
    // is the number the run actually costs. Adaptive sizing would be a better measurement
    // and a worse promise.
    // Nine, of which eight are measured. An empty download costs no measurable data, and
    // a single stalled round trip — which happens — moves the jitter far less over eight
    // samples than it did over five.
    private const int LatencyRuns = 9;
    private const int DownloadRuns = 4;
    private const long DownloadBytes = 5 * 1024 * 1024;
    private const int UploadRuns = 3;
    private const long UploadBytes = 2 * 1024 * 1024;

    /// <summary>
    /// How long one leg may take. A download that is still going then is measured by what
    /// did arrive, so a slow line gets a figure too; anything else counts as not finished.
    /// Settable only for the checks.
    /// </summary>
    internal static TimeSpan LegLimit { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>What a run costs at most, for the sentence above the button.</summary>
    internal static long BudgetBytes => (DownloadRuns * DownloadBytes) + (UploadRuns * UploadBytes);

    /// <summary>
    /// Runs the test. <paramref name="report"/> is called on the thread that called in, so
    /// the page marshals it itself.
    /// </summary>
    internal static async Task<SpeedResult> RunAsync(
        Action<SpeedStage>? report,
        CancellationToken cancellationToken)
    {
        Guard();

        using var http = NewClient();

        long received = 0;
        long sent = 0;
        double? down = null;
        double? up = null;

        report?.Invoke(SpeedStage.Latency);
        var trips = await LatencyAsync(http, cancellationToken).ConfigureAwait(false);
        if (trips.Count == 0) throw new HttpRequestException($"{Host} did not answer.");

        report?.Invoke(SpeedStage.Download);
        var downSpan = TimeSpan.Zero;
        long downMeasured = 0;
        for (var i = 0; i < DownloadRuns; i++)
        {
            var (bytes, elapsed) = await DownloadAsync(http, DownloadBytes, cancellationToken).ConfigureAwait(false);
            received += bytes;
            if (bytes == 0) break;

            // The first run is thrown away: it pays for the TLS handshake and for TCP's
            // slow start, neither of which is the line's speed. It still counts towards
            // the bytes used, because it did use them.
            if (i == 0 || elapsed <= TimeSpan.Zero) continue;

            downSpan += elapsed;
            downMeasured += bytes;
        }

        if (downMeasured > 0) down = Megabits(downMeasured, downSpan);

        report?.Invoke(SpeedStage.Upload);
        var upSpan = TimeSpan.Zero;
        long upMeasured = 0;
        for (var i = 0; i < UploadRuns; i++)
        {
            var (bytes, elapsed) = await UploadAsync(http, UploadBytes, cancellationToken).ConfigureAwait(false);
            sent += bytes;
            if (bytes == 0) break;
            if (i == 0 || elapsed <= TimeSpan.Zero) continue;

            upSpan += elapsed;
            upMeasured += bytes;
        }

        if (upMeasured > 0) up = Megabits(upMeasured, upSpan);

        report?.Invoke(SpeedStage.Done);

        return new SpeedResult(
            TakenUtc: DateTime.UtcNow,
            DownMbps: down,
            UpMbps: up,
            LatencyMs: Lowest(trips),
            JitterMs: Spread(trips),
            BytesReceived: received,
            BytesSent: sent);
    }

    /// <summary>
    /// A client with nothing on it but the bare word "Islet". Deliberately not
    /// <c>Updater.NewClient</c>, which is internal to Core; the header is kept the same by
    /// hand, and README.md says so.
    /// </summary>
    private static HttpClient NewClient()
    {
        // No cookies, which .NET otherwise keeps and sends back, and no following a redirect:
        // the page has named the one host this talks to. The time limit is on each leg,
        // because this one stops counting once the headers are in.
        var http = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Islet", null));
        return http;
    }

    /// <summary>
    /// Where the test is allowed to go: HTTPS, or this computer.
    ///
    /// <para>Plain HTTP would put the measurement, and the fact that one was taken, in front
    /// of every hop in between. The loopback exception is for the pretend server the checks
    /// run against, which never leaves the machine — and it is written as a rule rather than
    /// left to whoever sets <see cref="BaseAddress"/>, so that a future careless default
    /// fails loudly instead of quietly downgrading.</para>
    /// </summary>
    internal static bool IsAllowed(string? baseAddress) =>
        Uri.TryCreate(baseAddress, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    private static void Guard()
    {
        if (!IsAllowed(BaseAddress))
        {
            throw new InvalidOperationException(
                $"The speed test will only talk to an https address or to this computer, not to {BaseAddress}.");
        }
    }

    private static CancellationTokenSource Leg(CancellationToken cancellationToken)
    {
        var leg = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        leg.CancelAfter(LegLimit);
        return leg;
    }

    /// <summary>The line or the limit, and not somebody pressing Stop.</summary>
    private static bool IsUnfinished(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException or IOException
        || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static Uri Down(long bytes) =>
        new($"{BaseAddress}/__down?bytes={bytes.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

    private static Uri Up() => new($"{BaseAddress}/__up");

    /// <summary>
    /// Round trips, from an empty download. Each is the whole request, so it includes
    /// Cloudflare's own handling — which is what the user feels, and is honest about being
    /// a web round trip rather than an ICMP ping.
    /// </summary>
    private static async Task<List<double>> LatencyAsync(HttpClient http, CancellationToken cancellationToken)
    {
        var trips = new List<double>(LatencyRuns);

        for (var i = 0; i < LatencyRuns; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var leg = Leg(cancellationToken);
            var clock = Stopwatch.StartNew();
            try
            {
                using var response = await http.GetAsync(Down(0), leg.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                _ = await response.Content.ReadAsByteArrayAsync(leg.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsUnfinished(ex, cancellationToken))
            {
                Log.Write($"network: a latency request failed: {ex.Message}");

                // Nine waits for a host that is not there would be three minutes.
                if (ex is OperationCanceledException) break;
                continue;
            }

            clock.Stop();

            // The first one carries the handshake. Keep it out of the figure, not out of
            // the time the user waited.
            if (i > 0) trips.Add(clock.Elapsed.TotalMilliseconds);
        }

        return trips;
    }

    private static async Task<(long Bytes, TimeSpan Elapsed)> DownloadAsync(
        HttpClient http, long bytes, CancellationToken cancellationToken)
    {
        using var leg = Leg(cancellationToken);
        var clock = Stopwatch.StartNew();
        long read = 0;

        try
        {
            using var response = await http
                .GetAsync(Down(bytes), HttpCompletionOption.ResponseHeadersRead, leg.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(leg.Token).ConfigureAwait(false);
            var buffer = new byte[64 * 1024];

            int got;
            while ((got = await stream.ReadAsync(buffer, leg.Token).ConfigureAwait(false)) > 0)
            {
                read += got;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Log.Write($"network: a download leg reached its limit after {read:N0} bytes");
        }
        catch (Exception ex) when (IsUnfinished(ex, cancellationToken))
        {
            Log.Write($"network: a download leg failed: {ex.Message}");
            return (read, TimeSpan.Zero);
        }

        clock.Stop();
        return (read, clock.Elapsed);
    }

    private static async Task<(long Bytes, TimeSpan Elapsed)> UploadAsync(
        HttpClient http, long bytes, CancellationToken cancellationToken)
    {
        // Zero bytes, not random ones: there is nothing from this machine in the body, and
        // a compressing proxy in the middle would show up as an absurd figure rather than
        // quietly flattering the result.
        var payload = new byte[bytes];
        using var leg = Leg(cancellationToken);
        var clock = Stopwatch.StartNew();

        try
        {
            using var content = new ByteArrayContent(payload);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            using var response = await http.PostAsync(Up(), content, leg.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            _ = await response.Content.ReadAsByteArrayAsync(leg.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsUnfinished(ex, cancellationToken))
        {
            Log.Write($"network: an upload leg failed: {ex.Message}");
            return (0, TimeSpan.Zero);
        }

        clock.Stop();
        return (bytes, clock.Elapsed);
    }

    // ---- the arithmetic, kept pure so it can be checked without a network ----

    /// <summary>Megabits per second, decimal mega as every link is sold in.</summary>
    internal static double Megabits(long bytes, TimeSpan elapsed) =>
        elapsed <= TimeSpan.Zero ? 0 : bytes * 8.0 / elapsed.TotalSeconds / 1_000_000.0;

    /// <summary>The smallest round trip, or null when none was had.</summary>
    internal static double? Lowest(IReadOnlyList<double> trips) => trips.Count == 0 ? null : trips.Min();

    /// <summary>
    /// Jitter, as the mean gap between one round trip and the next — not the standard
    /// deviation. It is what RFC 3550 means by the word and what a user means by "the
    /// connection is unsteady".
    /// </summary>
    internal static double? Spread(IReadOnlyList<double> trips)
    {
        if (trips.Count < 2) return null;

        var total = 0.0;
        for (var i = 1; i < trips.Count; i++) total += Math.Abs(trips[i] - trips[i - 1]);

        return total / (trips.Count - 1);
    }
}
