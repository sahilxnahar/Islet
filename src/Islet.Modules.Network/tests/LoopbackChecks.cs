// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Islet.Modules.Network.Tests;

/// <summary>
/// The only checks that send anything, and they send it to this computer.
///
/// <para>A pretend <c>speed.cloudflare.com</c> is started on localhost: it answers
/// <c>/__down?bytes=N</c> with N bytes and swallows a POST to <c>/__up</c>. That is enough
/// to exercise the whole of <see cref="SpeedTest"/> — the legs, the byte counting, the
/// warm-up run that is paid for but not measured, and cancellation — without any of it
/// depending on a line being up or on a stranger's server being in a good mood.</para>
///
/// <para>If Windows refuses the listener (it needs no administrator for a localhost prefix,
/// but a locked-down machine can still say no) the checks say so and are skipped rather
/// than failing: a build machine without a loopback listener has not found a bug.</para>
/// </summary>
internal static partial class Checks
{
    private static void LoopbackChecks()
    {
        Section("The speed test, against a pretend server on this computer");

        var port = FreePort();
        var prefix = $"http://localhost:{port.ToString(System.Globalization.CultureInfo.InvariantCulture)}/";

        HttpListener listener;
        try
        {
            listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            listener.Start();
        }
        catch (HttpListenerException ex)
        {
            Console.WriteLine($"  skipped — Windows would not give this program a listener: {ex.Message}");
            return;
        }

        var was = SpeedTest.BaseAddress;

        try
        {
            using var stopping = new CancellationTokenSource();
            var serving = Task.Run(() => Serve(listener, stopping.Token));

            SpeedTest.BaseAddress = prefix.TrimEnd('/');

            var result = SpeedTest.RunAsync(null, CancellationToken.None).GetAwaiter().GetResult();

            Check("the download was measured", result.DownMbps is > 0);
            Check("the upload was measured", result.UpMbps is > 0);
            Check("the round trip was measured", result.LatencyMs is >= 0);
            Check("the jitter was measured", result.JitterMs is >= 0);

            // Every byte the run spends is counted, warm-up runs included, because the
            // number the page shows afterwards has to be the number that was actually used.
            Eq("every byte is counted, warm-up included", SpeedTest.BudgetBytes, result.BytesUsed);

            // Cancelling has to be felt at once, not at the end of the current leg.
            using var atOnce = new CancellationTokenSource();
            atOnce.Cancel();

            var clock = Stopwatch.StartNew();
            var stopped = false;
            try
            {
                SpeedTest.RunAsync(null, atOnce.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                stopped = true;
            }

            clock.Stop();
            Check("a cancelled run stops", stopped);
            Check("and stops at once", clock.Elapsed < TimeSpan.FromSeconds(2));

            Check("a cookie the server sets is not sent back", !_cookieCameBack);
            Awkward();

            // The scheme rule is a rule, not a convention: setting it somewhere it may not
            // go has to fail before a single byte moves.
            SpeedTest.BaseAddress = "http://example.com";
            var refused = false;
            try
            {
                SpeedTest.RunAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }

            Check("plain http to somewhere else is refused before anything is sent", refused);

            stopping.Cancel();
            listener.Stop();
            serving.Wait(TimeSpan.FromSeconds(2));
        }
        finally
        {
            SpeedTest.BaseAddress = was;
            ((IDisposable)listener).Dispose();
        }
    }

    private static volatile string _mood = "";
    private static volatile bool _cookieCameBack;
    private static volatile bool _redirectWasFollowed;

    /// <summary>A line that stalls, a server that sends elsewhere, and one that is not there.</summary>
    private static void Awkward()
    {
        static (SpeedResult? Result, Exception? Error, TimeSpan Took) Run()
        {
            var clock = Stopwatch.StartNew();
            try
            {
                return (SpeedTest.RunAsync(null, CancellationToken.None).GetAwaiter().GetResult(), null, clock.Elapsed);
            }
            catch (Exception ex)
            {
                return (null, ex, clock.Elapsed);
            }
        }

        var limit = SpeedTest.LegLimit;
        SpeedTest.LegLimit = TimeSpan.FromSeconds(1);
        try
        {
            _mood = "stall";
            var (slow, _, took) = Run();
            Check("a download that stalls is given up", took < TimeSpan.FromSeconds(8));
            Check("and measured by what did arrive", slow?.DownMbps is > 0 and < 1);
            Check("which is all that is counted", slow?.BytesReceived is > 0 and < 1024 * 1024);
            Check("the upload is still measured", slow?.UpMbps is > 0);

            _mood = "elsewhere";
            var (_, sentAway, _) = Run();
            Check("a redirect ends the test", sentAway is HttpRequestException);
            Check("and is not followed", !_redirectWasFollowed);

            _mood = "";
            var there = SpeedTest.BaseAddress;
            SpeedTest.BaseAddress = $"http://localhost:{FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            var (_, nobody, _) = Run();
            SpeedTest.BaseAddress = there;
            Check("no answer at all is a failure and not a result", nobody is HttpRequestException);
        }
        finally
        {
            _mood = "";
            SpeedTest.LegLimit = limit;
        }
    }

    /// <summary>A port nobody is on. Asked for and let go, which is the usual race nobody loses.</summary>
    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static void Serve(HttpListener listener, CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = listener.GetContext();
            }
            catch (HttpListenerException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            try
            {
                if (context.Request.Cookies.Count > 0) _cookieCameBack = true;
                context.Response.Headers["Set-Cookie"] = "who=somebody; Path=/";
                if (context.Request.Url?.AbsolutePath == "/elsewhere") _redirectWasFollowed = true;

                if (_mood == "elsewhere")
                {
                    context.Response.Redirect("/elsewhere");
                    context.Response.Close();
                    continue;
                }

                if (context.Request.Url?.AbsolutePath == "/__up")
                {
                    using var body = context.Request.InputStream;
                    var bin = new byte[64 * 1024];
                    while (body.Read(bin, 0, bin.Length) > 0) { }

                    context.Response.StatusCode = 200;
                    context.Response.Close();
                    continue;
                }

                var asked = context.Request.QueryString["bytes"];
                var wanted = long.TryParse(asked, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;

                context.Response.StatusCode = 200;
                context.Response.ContentLength64 = wanted;

                if (_mood == "stall" && wanted > 0)
                {
                    // Some of it, and then nothing more while the client waits.
                    context.Response.OutputStream.Write(new byte[32 * 1024], 0, 32 * 1024);
                    context.Response.OutputStream.Flush();
                    Thread.Sleep(1200);
                    context.Response.Abort();
                    continue;
                }

                var chunk = new byte[64 * 1024];
                var left = wanted;
                while (left > 0)
                {
                    var take = (int)Math.Min(left, chunk.Length);
                    context.Response.OutputStream.Write(chunk, 0, take);
                    left -= take;
                }

                context.Response.Close();
            }
            catch (HttpListenerException)
            {
                // The client went away mid-transfer, which is what cancellation looks like
                // from this side. Not a fault.
            }
        }
    }
}
