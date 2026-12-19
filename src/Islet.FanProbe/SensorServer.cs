// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Management;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace Islet.FanProbe;

/// <summary>
/// The elevated half of fan reading: sits in the background, talks to the BIOS,
/// and hands plain numbers to Islet over a named pipe.
///
/// This exists only because Windows will not let an ordinary program read a fan
/// speed. Islet itself stays unelevated for ever; this is the one process that
/// holds administrator, and it is deliberately as small and as dull as possible:
///
///   - It reads. <see cref="BiosCalls"/> refuses any command type that is not one
///     of eight reads, so there is no code path here that can write to firmware,
///     whatever arrives down the pipe.
///   - It accepts no commands. The protocol is one word, "read". Anything else
///     gets an error back. A pipe into an elevated process is a door, so this one
///     has nothing behind it but a thermometer.
///   - It dies with Islet. Given the parent's process id it watches it and exits,
///     so quitting Islet cannot leave an elevated process behind.
/// </summary>
internal static class SensorServer
{
    /// <summary>
    /// Per-user, so two people signed in at once do not collide — and so one
    /// person's helper is not reachable from the other's session.
    /// </summary>
    /// <summary>
    /// NOT string.GetHashCode: .NET randomises that per process, so the server and
    /// the client would each invent a different pipe name and never meet. SHA-256
    /// of the user name gives the same answer in both processes, every run.
    /// </summary>
    internal static string PipeName => PipeNaming.For(Environment.UserName);

    /// <summary>
    /// Readings are cached briefly. A UI timer ticking once a second must not turn
    /// into a WMI round trip to the BIOS once a second: those calls are slow and
    /// there is no reason to lean on firmware that hard.
    /// </summary>
    private static readonly TimeSpan CacheFor = TimeSpan.FromMilliseconds(1800);

    private static Readings? _cached;
    private static DateTime _cachedAt = DateTime.MinValue;

    internal static int Serve(int parentPid)
    {
        WatchParent(parentPid);

        while (true)
        {
            try
            {
                // One client at a time is plenty: the only client is Islet.
                using var pipe = CreatePipe();

                pipe.WaitForConnection();

                using var reader = new StreamReader(pipe, leaveOpen: true);
                using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };

                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    var reply = line.Trim().Equals("read", StringComparison.OrdinalIgnoreCase)
                        ? JsonSerializer.Serialize(Sample(), ReadingsJson.Default.Readings)
                        : JsonSerializer.Serialize(
                            new Readings(null, null, null, null, null, "unknown request"),
                            ReadingsJson.Default.Readings);

                    writer.WriteLine(reply);
                }
            }
            catch (IOException)
            {
                // Client vanished mid-conversation. Loop round and wait for the next.
            }
            catch (Exception)
            {
                // Never die noisily in a background process nobody is looking at.
                Thread.Sleep(1000);
            }
        }
    }

    /// <summary>
    /// Creates the pipe with an access list that lets the ordinary, unelevated
    /// Islet actually reach it.
    ///
    /// Without this the pipe is unreachable, which is not obvious and cost a test
    /// run to discover: a pipe made by an elevated process inherits its token's
    /// default DACL, and an elevated token's default grants Administrators rather
    /// than the plain user. Islet runs as the user at medium integrity, so it was
    /// refused by its own helper.
    ///
    /// The grant is to this user's SID alone — not Everyone, not Users, not
    /// Authenticated Users. Another account on the machine cannot open it.
    /// </summary>
    private static NamedPipeServerStream CreatePipe()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User;

        if (user is null)
        {
            // No SID to grant to; fall back rather than fail outright.
            return new NamedPipeServerStream(
                PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        }

        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            user, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));

        // The elevated side still needs full control to keep creating instances.
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, security);
    }

    /// <summary>
    /// Exits when Islet does. Without this, saying "quit" in Islet's tray menu
    /// would leave an administrator process running with no window and no way to
    /// notice it.
    /// </summary>
    private static void WatchParent(int pid)
    {
        if (pid <= 0) return;

        try
        {
            var parent = Process.GetProcessById(pid);
            parent.EnableRaisingEvents = true;
            parent.Exited += (_, _) => Environment.Exit(0);

            // A belt-and-braces poll: EnableRaisingEvents has been known to miss an
            // exit if the handle is closed at an awkward moment, and an orphaned
            // elevated process is exactly the failure worth being paranoid about.
            var poll = new Thread(() =>
            {
                while (true)
                {
                    Thread.Sleep(2000);
                    try
                    {
                        if (Process.GetProcessById(pid).HasExited) Environment.Exit(0);
                    }
                    catch (ArgumentException)
                    {
                        Environment.Exit(0);
                    }
                }
            })
            { IsBackground = true };

            poll.Start();
        }
        catch (ArgumentException)
        {
            // Parent already gone.
            Environment.Exit(0);
        }
    }

    private static Readings Sample()
    {
        if (_cached is not null && DateTime.UtcNow - _cachedAt < CacheFor) return _cached;

        int? count = null, rpm1 = null, rpm2 = null;
        bool? maxFan = null;
        string? error = null;

        try
        {
            var countReply = BiosCalls.Read(0x10, [0x00, 0x00, 0x00, 0x00], 4);
            if (countReply.Ok && countReply.Data is { Length: > 0 }) count = countReply.Data[0];

            var levelReply = BiosCalls.Read(0x2D, [0x00, 0x00, 0x00, 0x00], 128);
            if (levelReply.Ok && levelReply.Data is { Length: >= 2 })
            {
                // OmenMon reads these as hundreds of rpm. Unverified on this board
                // against a second source, so it is an interpretation, not a fact.
                rpm1 = levelReply.Data[0] * 100;
                rpm2 = levelReply.Data[1] * 100;
            }

            var maxReply = BiosCalls.Read(0x26, [0x00, 0x00, 0x00, 0x00], 4);
            if (maxReply.Ok && maxReply.Data is { Length: > 0 }) maxFan = maxReply.Data[0] != 0;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        _cached = new Readings(count, rpm1, rpm2, ThermalZone(), maxFan, error);
        _cachedAt = DateTime.UtcNow;
        return _cached;
    }

    /// <summary>
    /// The ACPI thermal zone, which on this hardware is the trustworthy
    /// temperature: the BIOS command 0x23 returns zero while this reports a real
    /// figure, matching OmenMon's own warning about that reading.
    /// </summary>
    private static double? ThermalZone()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi", "SELECT * FROM MSAcpi_ThermalZoneTemperature");

            foreach (var zone in searcher.Get().Cast<ManagementObject>())
            {
                using (zone)
                {
                    var raw = Convert.ToDouble(zone["CurrentTemperature"], CultureInfo.InvariantCulture);
                    return Math.Round(raw / 10 - 273.15, 1);
                }
            }
        }
        catch (ManagementException)
        {
            // Not every board exposes one.
        }

        return null;
    }
}
