// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;

namespace Islet.FanProbe;

/// <summary>
/// The first conversation with this board's fan controller, done one sentence at a
/// time with a person reading between each one.
///
/// This is not part of Islet and nothing calls it at runtime. It exists because
/// the alternative to it is shipping a fan controller whose first real test is on
/// a user's machine. Every stage writes what it did and what came back to
/// %APPDATA%\Islet\fan-bringup.txt, and every stage stops the moment a reply is
/// not one it expected — a non-zero return code, an rpm that did not move when it
/// should have, or a temperature going the wrong way.
///
/// Run one stage at a time:
///
///   Islet.Sensors.exe --fan-bringup 1   read everything, write nothing
///   Islet.Sensors.exe --fan-bringup 2   set the level the fans are already at
///   Islet.Sensors.exe --fan-bringup 3   a real change, upward, then back
///   Islet.Sensors.exe --fan-bringup 4   a real change, downward, with a guard
///   Islet.Sensors.exe --fan-bringup 5   let go and confirm the BIOS takes over
///   Islet.Sensors.exe --fan-bringup 6   hold, then stop talking: does the
///                                       firmware take the fans back on its own?
///
/// Stage 6 is the important one. If the embedded controller restores automatic
/// control by itself when it stops hearing from us, then requirement one is
/// enforced by the firmware rather than by this program being correct, and that is
/// a much better place for it to live.
/// </summary>
internal static class FanBringUp
{
    private static readonly StringBuilder Report = new();

    internal static string ReportPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet", "fan-bringup.txt");

    /// <summary>
    /// Anything hotter than this and the bring-up does not start, or stops where it
    /// is. Deliberately well under the running limits: a first conversation with
    /// unknown firmware belongs on a cool machine.
    /// </summary>
    private const double BringUpCeilingC = 75.0;

    internal static int Run(int stage)
    {
        using var thermals = new Thermals();
        thermals.Start();

        // Give the pollers one cycle to produce a reading before anything is decided
        // on the basis of not having one.
        Thread.Sleep(2500);

        Line($"Islet fan bring-up — stage {stage}");
        Line(new string('=', 32));
        Line($"Run at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Line("");

        try
        {
            var ok = stage switch
            {
                0 => StageZeroWatch(thermals),
                1 => StageOneRead(thermals),
                2 => StageTwoMatchCurrent(thermals),
                3 => StageThreeUp(thermals),
                4 => StageFourDown(thermals),
                5 => StageFiveLetGo(thermals),
                6 => StageSixCountdown(thermals),
                _ => Fail($"There is no stage {stage}."),
            };

            Line("");
            Line(ok ? "STAGE OK" : "STAGE STOPPED — read the lines above before going further.");
            Flush();
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            Line("");
            Line($"THREW: {ex.GetType().Name}: {ex.Message}");
            Line("Stopping. A call that fails below the BIOS is not a 'no' from the BIOS.");

            // Whatever went wrong, do not walk away from a machine with its fans held.
            TryLetGo();
            Flush();
            return 2;
        }
    }

    // --------------------------------------------------------------- stage zero

    /// <summary>
    /// Watch, for three minutes, and write nothing at all.
    ///
    /// Stage one turned up something that has to be understood before a single
    /// write opcode is sent: this board answers "get fan level" with 54 while the
    /// machine is idle at 51 °C, and answers "max fan status" with 1. Taken at face
    /// value — OmenMon's units, hundreds of rpm — that is 5400 rpm at idle with the
    /// firmware's maximum-fan flag set, which is not what this laptop sounds like.
    ///
    /// So one of three things is true, and they want different code:
    ///   · the number is not rpm/100, and the existing readout is mislabelled;
    ///   · it is rpm/100 and the fans really are near maximum, in which case a
    ///     percentage slider has almost nothing to offer; or
    ///   · 0x2D reports something other than the live automatic level.
    ///
    /// The way to tell them apart is to watch the number against temperature for
    /// long enough for the load on the machine to change. A number that tracks a
    /// curve is a curve. A number that does not move is not a reading.
    /// </summary>
    private static bool StageZeroWatch(Thermals thermals)
    {
        Line("Read-only. Three minutes of watching the level against temperature.");
        Line("No write opcode is sent in this stage either.");
        Line("");
        Line("   time   level     maxfan   GPU      CPU zone");

        var start = Environment.TickCount64;
        var seen = new SortedSet<byte>();

        while (Environment.TickCount64 - start < 180_000)
        {
            var levels = ReadLevels();
            var maxFan = BiosCalls.Read(0x26, [0x00, 0x00, 0x00, 0x00], 4);
            var temps = thermals.Current();
            var elapsed = (Environment.TickCount64 - start) / 1000;

            if (levels is not null) seen.Add(levels.Value.Fan1);

            Line($"  +{elapsed,4}s  {levels?.Fan1,3}/{levels?.Fan2,-3}  "
                + $"{(maxFan.Ok && maxFan.Data is { Length: > 0 } ? maxFan.Data[0] : (object?)"?"),-6}  "
                + $"{FanPlan.Format(temps.GpuC),-8} {FanPlan.Format(temps.CpuZoneC)}");

            Thread.Sleep(5000);
        }

        Line("");
        Line($"Distinct levels seen on fan 1: {string.Join(", ", seen)}");
        Line(seen.Count > 1
            ? "The level moves on its own, so it is reporting something live."
            : "The level never moved. Treat it as a static number, not a reading, until that is explained.");

        return true;
    }

    // ---------------------------------------------------------------- stage one

    private static bool StageOneRead(Thermals thermals)
    {
        Line("Reading only. No write opcode is sent in this stage.");
        Line("");

        Line("What the hardware says about its own limits:");
        Line($"  ACPI passive trip point   {Fmt(thermals.PassiveTripC)}");
        Line($"  ACPI critical trip point  {Fmt(thermals.CriticalTripC)}");
        Line($"  GPU target specification  {Fmt(thermals.GpuTargetSpecC)}");
        Line($"  GPU slowdown              {Fmt(thermals.GpuSlowdownC)}");
        if (thermals.GpuError is { } gpuError) Line($"  nvidia-smi: {gpuError}");
        Line("");

        var temps = thermals.Current();
        Line($"Right now: GPU {FanPlan.Format(temps.GpuC)}, CPU zone {FanPlan.Format(temps.CpuZoneC)}");
        Line("");

        foreach (var (type, what, data, size) in Reads)
        {
            var reply = BiosCalls.Read(type, data, size);
            Line($"  0x{type:X2} {what,-22} {reply.Describe(),-28} {BiosCalls.Hex(reply.Data, 8)}");
        }

        Line("");
        Line("Note: there is no read opcode for the fan MODE. OmenMon reads it from an");
        Line("embedded-controller register, which needs a ring-0 driver, and this program");
        Line("does not have one and is not getting one. So the mode cannot be read before");
        Line("it is written, and cannot be put back to what it was afterwards — which is");
        Line("the reason the controller does not write it at all unless stage 2 shows a");
        Line("bare level does not stick.");

        return true;
    }

    // ---------------------------------------------------------------- stage two

    /// <summary>
    /// The smallest possible real write: tell the fans to do what they are already
    /// doing. If this is refused, nothing further is attempted. If it is accepted
    /// but the rpm moves a long way, the units are not what they are assumed to be
    /// and that also stops things here.
    /// </summary>
    private static bool StageTwoMatchCurrent(Thermals thermals)
    {
        if (!CoolEnough(thermals)) return false;

        var before = ReadLevels();
        if (before is null) return Fail("Could not read the current fan level, so there is nothing to match.");

        Line($"Fans are at level {before.Value.Fan1} / {before.Value.Fan2} "
            + $"(≈ {before.Value.Fan1 * 100} / {before.Value.Fan2 * 100} rpm).");

        var target = before.Value.Fan1;
        if (target is 0 or 0xFF) return Fail($"Level {target} is not a sensible thing to echo back.");

        Line($"Writing 0x2E set fan level with [{target:X2} {target:X2} 00 00] — the same number back.");

        var reply = BiosCalls.Write(0x2E, [target, target, 0x00, 0x00]);
        Line($"  reply: {reply.Describe()}");

        if (!reply.Ok) return Fail("The firmware refused a level equal to the current one. Stop here.");

        Thread.Sleep(4000);

        var after = ReadLevels();
        if (after is null) return Fail("Could not read the level back.");

        Line($"Four seconds later: level {after.Value.Fan1} / {after.Value.Fan2}.");

        // Fans drift a little on their own; a big move means the write meant
        // something other than what it was taken to mean.
        var drift = Math.Abs(after.Value.Fan1 - target);
        if (drift > 8)
            return Fail($"The level moved by {drift} after echoing it back. The units are not understood. Stop.");

        Line("The level held. 0x2E is understood by this board and its units are as assumed.");
        TryLetGo();
        return true;
    }

    // -------------------------------------------------------------- stage three

    /// <summary>A real change, upward. Up is the safe direction to be wrong in.</summary>
    private static bool StageThreeUp(Thermals thermals)
    {
        if (!CoolEnough(thermals)) return false;

        var before = ReadLevels();
        if (before is null) return Fail("Could not read the current level.");

        var target = (byte)Math.Min(FanPlan.MaxLevel, before.Value.Fan1 + 8);
        Line($"Level now {before.Value.Fan1}; asking for {target} — a change of "
            + $"{target - before.Value.Fan1}, upward.");

        var reply = BiosCalls.Write(0x2E, [target, target, 0x00, 0x00]);
        Line($"  reply: {reply.Describe()}");
        if (!reply.Ok) return Fail("Refused.");

        var moved = WatchFor(target, seconds: 10);
        TryLetGo();

        return moved
            ? true
            : Fail("The rpm did not follow the level upward. Something other than what was assumed is happening.");
    }

    // --------------------------------------------------------------- stage four

    /// <summary>
    /// A real change, downward — the direction that actually matters and the one
    /// with a thermal guard around it.
    /// </summary>
    private static bool StageFourDown(Thermals thermals)
    {
        if (!CoolEnough(thermals)) return false;

        var before = ReadLevels();
        if (before is null) return Fail("Could not read the current level.");

        var target = (byte)Math.Max(FanPlan.MinLevel, before.Value.Fan1 - 10);
        Line($"Level now {before.Value.Fan1}; asking for {target} — downward, with a guard.");

        var reply = BiosCalls.Write(0x2E, [target, target, 0x00, 0x00]);
        Line($"  reply: {reply.Describe()}");
        if (!reply.Ok) return Fail("Refused.");

        // Re-assert while watching, because the point of holding is holding.
        var start = Environment.TickCount64;
        var held = true;

        while (Environment.TickCount64 - start < 30_000)
        {
            Thread.Sleep(3000);

            _ = BiosCalls.Write(0x2E, [target, target, 0x00, 0x00]);

            var temps = thermals.Current();
            var levels = ReadLevels();

            Line($"  +{(Environment.TickCount64 - start) / 1000,2}s  level {levels?.Fan1}/{levels?.Fan2}  "
                + $"GPU {FanPlan.Format(temps.GpuC)}  zone {FanPlan.Format(temps.CpuZoneC)}");

            if (!CoolEnough(thermals, quiet: true))
            {
                Line("  Temperature rose past the bring-up ceiling. Letting go now.");
                held = false;
                break;
            }
        }

        TryLetGo();
        return held;
    }

    // --------------------------------------------------------------- stage five

    private static bool StageFiveLetGo(Thermals thermals)
    {
        var before = ReadLevels();
        Line($"Level before letting go: {before?.Fan1}/{before?.Fan2}");

        Line("Writing 0x2E with [FF FF 00 00] — OmenMon's own reset.");
        var reply = BiosCalls.Write(0x2E, [0xFF, 0xFF, 0x00, 0x00]);
        Line($"  reply: {reply.Describe()}");
        if (!reply.Ok) return Fail("The reset was refused, which is the one write that must always work.");

        for (var i = 0; i < 6; i++)
        {
            Thread.Sleep(3000);
            var levels = ReadLevels();
            var temps = thermals.Current();
            Line($"  +{(i + 1) * 3,2}s  level {levels?.Fan1}/{levels?.Fan2}  "
                + $"GPU {FanPlan.Format(temps.GpuC)}  zone {FanPlan.Format(temps.CpuZoneC)}");
        }

        Line("");
        Line("If the level above is now tracking temperature rather than sitting where it");
        Line("was put, the BIOS has the fans back.");
        return true;
    }

    // ---------------------------------------------------------------- stage six

    /// <summary>
    /// Requirement one, tested against the firmware rather than against this
    /// program: hold a level, then stop talking, and see whether the embedded
    /// controller takes the fans back on its own.
    ///
    /// This stage deliberately does not clean up until the end. Walking away from a
    /// held level is the whole experiment.
    /// </summary>
    private static bool StageSixCountdown(Thermals thermals)
    {
        if (!CoolEnough(thermals)) return false;

        var before = ReadLevels();
        if (before is null) return Fail("Could not read the current level.");

        var target = (byte)Math.Max(FanPlan.MinLevel, before.Value.Fan1 - 10);

        Line($"Holding level {target} for 20 seconds, then going silent and watching.");

        for (var i = 0; i < 7; i++)
        {
            _ = BiosCalls.Write(0x2E, [target, target, 0x00, 0x00]);
            Thread.Sleep(3000);
        }

        var settled = ReadLevels();
        Line($"Held at {settled?.Fan1}/{settled?.Fan2}. Now sending nothing at all.");
        Line("");

        var start = Environment.TickCount64;
        var recoveredAt = -1L;

        // Three minutes is longer than any countdown OmenMon's configuration
        // contemplates (it extends to 120 s), so if nothing has happened by then,
        // nothing is going to.
        while (Environment.TickCount64 - start < 185_000)
        {
            Thread.Sleep(5000);

            var levels = ReadLevels();
            var temps = thermals.Current();
            var elapsed = (Environment.TickCount64 - start) / 1000;

            Line($"  +{elapsed,3}s  level {levels?.Fan1}/{levels?.Fan2}  "
                + $"GPU {FanPlan.Format(temps.GpuC)}  zone {FanPlan.Format(temps.CpuZoneC)}");

            if (recoveredAt < 0 && levels is not null && Math.Abs(levels.Value.Fan1 - target) > 6)
            {
                recoveredAt = elapsed;
                Line($"  ^ the level moved away from {target} on its own after {elapsed} s.");
            }

            if (!CoolEnough(thermals, quiet: true))
            {
                Line("  Too hot to keep waiting. Letting go.");
                break;
            }
        }

        Line("");
        Line(recoveredAt >= 0
            ? $"The firmware took the fans back by itself after about {recoveredAt} s of silence."
            : "The firmware did NOT take the fans back within three minutes of silence. "
              + "The embedded controller countdown cannot be relied on here, and the helper's "
              + "own lease, restore point and exit hook are the only things giving the fans back.");

        TryLetGo();
        return true;
    }

    // ------------------------------------------------------------------ helpers

    private static readonly (uint Type, string What, byte[]? Data, int Size)[] Reads =
    [
        (0x10, "fan count",          [0x00, 0x00, 0x00, 0x00], 4),
        (0x2C, "fan type",           [0x00, 0x00, 0x00, 0x00], 128),
        (0x2D, "fan level (get)",    [0x00, 0x00, 0x00, 0x00], 128),
        (0x2F, "fan table (get)",    [0x00, 0x00, 0x00, 0x00], 128),
        (0x26, "max fan status",     [0x00, 0x00, 0x00, 0x00], 4),
        (0x23, "temperature",        [0x01, 0x00, 0x00, 0x00], 4),
        (0x35, "thermal throttling", [0x00, 0x04, 0x00, 0x00], 128),
    ];

    private static (byte Fan1, byte Fan2)? ReadLevels()
    {
        var reply = BiosCalls.Read(0x2D, [0x00, 0x00, 0x00, 0x00], 128);
        return reply.Ok && reply.Data is { Length: >= 2 } ? (reply.Data[0], reply.Data[1]) : null;
    }

    private static bool WatchFor(byte target, int seconds)
    {
        var reached = false;

        for (var i = 0; i < seconds / 2; i++)
        {
            Thread.Sleep(2000);
            _ = BiosCalls.Write(0x2E, [target, target, 0x00, 0x00]);

            var levels = ReadLevels();
            Line($"  +{(i + 1) * 2,2}s  level {levels?.Fan1}/{levels?.Fan2}");

            if (levels is not null && Math.Abs(levels.Value.Fan1 - target) <= 4) reached = true;
        }

        return reached;
    }

    private static bool CoolEnough(Thermals thermals, bool quiet = false)
    {
        var temps = thermals.Current();

        if (!temps.Any)
        {
            if (!quiet) Fail("No temperature reading at all. Not writing anything to the fans while blind.");
            return false;
        }

        if (temps.Hottest >= BringUpCeilingC)
        {
            if (!quiet)
                Fail($"Hottest reading is {temps.Hottest:F1} °C, over the {BringUpCeilingC:F0} °C bring-up ceiling. "
                    + "Let the machine cool and run this again.");
            return false;
        }

        return true;
    }

    private static void TryLetGo()
    {
        try
        {
            var reply = BiosCalls.Write(0x2E, [0xFF, 0xFF, 0x00, 0x00]);
            _ = BiosCalls.Write(0x27, [0x00, 0x00, 0x00, 0x00]);
            Line($"Let go (0x2E FF FF): {reply.Describe()}");
        }
        catch (Exception ex)
        {
            Line($"COULD NOT LET GO: {ex.Message}");
        }
    }

    private static bool Fail(string message)
    {
        Line($"STOP: {message}");
        return false;
    }

    private static string Fmt(double? celsius) =>
        celsius is { } c ? c.ToString("F1", CultureInfo.InvariantCulture) + " °C" : "not reported";

    private static void Line(string text) => Report.AppendLine(text);

    private static void Flush()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
            File.AppendAllText(ReportPath, Report.ToString() + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing to be done about it from a process with no console.
        }
    }
}
