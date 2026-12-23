// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Core;

public sealed record FanReadings(
    int? FanCount,
    int? Fan1Rpm,
    int? Fan2Rpm,
    double? ThermalZoneC,
    bool? MaxFan,
    string? Error)
{
    public bool HasFans => Fan1Rpm is > 0 || Fan2Rpm is > 0;

    /// <summary>
    /// Whether there is a speed worth showing to somebody. Not the same question as
    /// <see cref="HasFans"/>: at least one board answers with a number that was
    /// measured not to follow its fans, and "5300 rpm" there is simply wrong.
    /// </summary>
    public bool HasFanSpeeds => HasFans && MachineQuestions.FanSpeedIsReliableHere;
}

[JsonSerializable(typeof(FanReadings))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class FanReadingsJson : JsonSerializerContext;

/// <summary>
/// Islet's side of the conversation with the elevated sensor helper.
///
/// Islet never elevates. When fan readings are switched on, this starts
/// Islet.Sensors.exe — which raises exactly one UAC prompt — and then talks to it
/// over a named pipe. If the user declines the prompt, that is the end of it: no
/// retry loop, no nagging, the feature simply reports itself unavailable.
/// </summary>
public static class Sensors
{
    private static Process? _helper;
    private static readonly Lock Gate = new();

    private static bool _reachable;
    private static DateTime _nextProbe = DateTime.MinValue;

    /// <summary>
    /// Whether readings are actually obtainable — which is not the same as "we
    /// started a process". Islet may have been restarted while the helper lives
    /// on, or the helper may have died without telling anyone. The only honest
    /// test is whether the pipe answers, so that is the test.
    /// </summary>
    public static bool IsRunning
    {
        get
        {
            lock (Gate)
            {
                if (_helper is { HasExited: false }) return true;
            }

            // Probing costs a connect timeout, so when there is nothing there,
            // back off rather than stalling a once-a-second UI timer every tick.
            if (DateTime.UtcNow < _nextProbe) return _reachable;

            _reachable = Probe();
            _nextProbe = DateTime.UtcNow.AddSeconds(_reachable ? 2 : 10);
            return _reachable;
        }
    }

    private static bool Probe()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            pipe.Connect(250);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Set when the user declines elevation, so we stop asking.</summary>
    public static bool Declined { get; private set; }

    public static string? LastError { get; private set; }

    /// <summary>
    /// Must match Islet.FanProbe/PipeNaming.cs exactly. NOT string.GetHashCode:
    /// .NET randomises that per process, so the two sides would each invent a
    /// different name and never find one another.
    /// </summary>
    private static string PipeName
    {
        get
        {
            var digest = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(Environment.UserName));
            var suffix = string.Concat(digest[..4].Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
            return "Islet.Sensors." + suffix;
        }
    }

    /// <summary>
    /// Starts the helper if it is not already running. Returns false if it could
    /// not be started — including when the user said no, which is not a failure.
    /// </summary>
    public static bool Start()
    {
        lock (Gate)
        {
            if (_helper is { HasExited: false }) return true;
            if (Declined) return false;

            var exe = FanProbe.Locate();
            if (exe is null)
            {
                LastError = "Islet.Sensors.exe is not next to Islet.exe.";
                return false;
            }

            try
            {
                // The helper is told our process id so it can exit when we do.
                var info = new ProcessStartInfo(exe)
                {
                    UseShellExecute = true,
                    Arguments = "--serve " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
                    WindowStyle = ProcessWindowStyle.Hidden,
                };

                _helper = Process.Start(info);
                if (_helper is null)
                {
                    LastError = "Windows did not start the sensor helper.";
                    return false;
                }

                Log.Write("Sensor helper started");
                LastError = null;
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                Declined = true;
                LastError = "You declined the administrator prompt, so fan readings are off.";
                Log.Write("Sensor helper: elevation declined");
                return false;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Log.Write($"Sensor helper failed to start: {ex.Message}");
                return false;
            }
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            // The helper watches our process id and exits on its own, but asking
            // politely first means it goes away immediately rather than within its
            // two-second poll.
            try
            {
                if (_helper is { HasExited: false }) _helper.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Already gone.
            }

            _helper = null;
            Declined = false;
            Log.Write("Sensor helper stopped");
        }
    }

    /// <summary>
    /// One request, one reply. Deliberately short-lived: holding a pipe open to an
    /// elevated process for the lifetime of the app is a liability for no gain,
    /// and the helper caches its readings so the round trip is cheap.
    /// </summary>
    public static FanReadings? Read()
    {
        if (!IsRunning) return null;

        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            pipe.Connect(400);

            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, leaveOpen: true);

            writer.WriteLine("read");
            var line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line)) return null;

            return JsonSerializer.Deserialize(line, FanReadingsJson.Default.FanReadings);
        }
        catch (TimeoutException)
        {
            // The helper is still starting, or busy talking to the BIOS.
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LastError = ex.Message;
            return null;
        }
    }
}
