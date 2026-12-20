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
///   - It reads. <see cref="BiosCalls"/> refuses any command type outside its two
///     allowlists, so nothing arriving down the pipe can reach an arbitrary opcode.
///   - It accepts a very short list of commands, and they are all about fans:
///     "read", "status", "hold &lt;percent&gt;", "max on|off", "auto". Anything else
///     gets an error back. A pipe into an elevated process is a door, so what is
///     behind this one is kept to a thermometer and a fan slider.
///   - Nothing down the pipe can turn off the temperature override, lengthen the
///     lease or widen the allowlist. Those are not commands, by construction:
///     there is no message that reaches them.
///   - It dies with Islet. Given the parent's process id it watches it and exits,
///     so quitting Islet cannot leave an elevated process behind — and the
///     controller's exit hook hands the fans back on the way out.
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

    /// <summary>
    /// The one controller for the process. Created whether or not writes are
    /// enabled: with them off it still runs the loop, still decides, still writes
    /// and clears the restore point, and still logs — it simply does not speak to
    /// the firmware. See the constructor for why that is the default here.
    /// </summary>
    private static FanController? _fans;

    internal static int Serve(int parentPid, bool allowFanWrites = false)
    {
        WatchParent(parentPid);

        _fans = new FanController(writesEnabled: allowFanWrites);
        _fans.Start();

        // Not a using: this loop never returns, and the hand-back on the way out is
        // the controller's own ProcessExit hook, which fires however the process
        // ends short of being killed outright.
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
                    writer.WriteLine(Handle(line));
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
    /// The whole protocol. Five verbs, and every one of them is about fans.
    ///
    /// Note what is NOT here and cannot be added by sending a cleverer string:
    /// there is no command that sets a temperature limit, none that extends the
    /// lease beyond <see cref="FanController.LeaseSeconds"/>, none that takes an
    /// opcode, and none that turns off the override. The limits are compiled in.
    ///
    /// "hold" is also the lease renewal: Islet must keep sending it, every few
    /// seconds, for the fans to stay held. That is not an accident of the design,
    /// it is the watchdog — a client that stops talking loses the fans.
    /// </summary>
    private static string Handle(string request)
    {
        // The leading U+FEFF is not hypothetical: a StreamWriter created without an
        // explicit encoding emits a UTF-8 byte order mark before its first line, so
        // a perfectly ordinary client sends "\uFEFFstatus" and gets told its
        // request is unknown. Found by writing exactly such a client. Trimmed here
        // rather than documented as a client requirement, because a protocol that
        // one reasonable client gets wrong will be got wrong again.
        var text = request.Trim().TrimStart('\uFEFF').Trim();

        if (text.Equals("read", StringComparison.OrdinalIgnoreCase))
            return JsonSerializer.Serialize(Sample(), ReadingsJson.Default.Readings);

        if (text.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            return _fans is null
                ? JsonSerializer.Serialize(Unavailable("fan control is not running"), FanStatusJson.Default.FanStatus)
                : JsonSerializer.Serialize(_fans.Status(), FanStatusJson.Default.FanStatus);
        }

        if (text.StartsWith("hold ", StringComparison.OrdinalIgnoreCase))
        {
            if (_fans is null) return Error("fan control is not running");

            // Parsed, clamped, and clamped again in LevelForPercent. A pipe is an
            // untrusted input even when the only thing meant to be on the far end
            // is Islet.
            if (!int.TryParse(text.AsSpan(5).Trim(), CultureInfo.InvariantCulture, out var percent))
                return Error("hold needs a whole number of percent");

            _fans.Hold(percent);
            return JsonSerializer.Serialize(_fans.Status(), FanStatusJson.Default.FanStatus);
        }

        if (text.StartsWith("max ", StringComparison.OrdinalIgnoreCase))
        {
            if (_fans is null) return Error("fan control is not running");

            var on = text.AsSpan(4).Trim();
            if (!on.Equals("on", StringComparison.OrdinalIgnoreCase)
                && !on.Equals("off", StringComparison.OrdinalIgnoreCase))
                return Error("max takes on or off");

            _fans.SetMaxFan(on.Equals("on", StringComparison.OrdinalIgnoreCase));
            return JsonSerializer.Serialize(_fans.Status(), FanStatusJson.Default.FanStatus);
        }

        if (text.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            if (_fans is null) return Error("fan control is not running");

            _fans.Automatic();
            return JsonSerializer.Serialize(_fans.Status(), FanStatusJson.Default.FanStatus);
        }

        return JsonSerializer.Serialize(
            new Readings(null, null, null, null, null, "unknown request"), ReadingsJson.Default.Readings);
    }

    private static FanStatus Unavailable(string why) =>
        new(false, false, 0, 0, false, false, why, null, null, 0, 0, 0, "none", why);

    private static string Error(string why) =>
        JsonSerializer.Serialize(Unavailable(why), FanStatusJson.Default.FanStatus);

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
