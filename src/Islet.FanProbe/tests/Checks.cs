// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.


using Islet.FanProbe;

namespace Islet.FanProbe.Tests;

/// <summary>
/// Everything about fan control that can be checked without a laptop in the room.
///
/// The one thing these checks must never do is send a write opcode. Several of
/// them call <see cref="BiosCalls.Write"/> on purpose — but only with opcodes the
/// allowlist refuses, where the throw happens before any WMI connection is opened.
/// If one of those ever stopped throwing, it would reach the firmware, so each is
/// written to fail loudly rather than quietly pass.
///
/// This runs unelevated. That is part of the test: an elevated runner could reach
/// the BIOS by accident, and this one cannot.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.WriteLine("Islet fan control checks");
        Console.WriteLine("========================");
        Console.WriteLine();

        AllowlistRefusesEverythingElse();
        PercentageConversion();
        ThermalOverride();
        Watchdog();
        FloorNeverUndercutsTheFirmware();
        MaxFanAlwaysAvailable();
        SleepAndBlindness();
        RestorePointSurvivesACrash();
        AHungProgramIsGivenUpOn();

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// nvidia-smi is the program this exists for, and one that hangs with its output
    /// open cannot be arranged. PowerShell asleep is the same thing to the caller.
    /// </summary>
    private static void AHungProgramIsGivenUpOn()
    {
        Section("A program that never finishes");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var hung = BoundedProcess.Run("powershell.exe",
            "-NoProfile -Command \"Start-Sleep -Seconds 20\"", TimeSpan.FromSeconds(1), out var why);

        Check("it is given up on, not waited for", hung is null && clock.Elapsed < TimeSpan.FromSeconds(10));
        Check("and the reason says it did not answer", why?.Contains("did not answer", StringComparison.Ordinal) == true);

        var fine = BoundedProcess.Run("cmd.exe", "/c echo 47", TimeSpan.FromSeconds(10), out var none);
        Check("one that answers is read in full", fine?.Trim() == "47" && none is null);

        // More than a pipe holds, on the stream nobody used to read.
        var noisy = BoundedProcess.Run("cmd.exe",
            "/c \"(for /L %i in (1,1,3000) do @echo a line of complaint 1>&2) & echo 48\"",
            TimeSpan.FromSeconds(20), out _);
        Check("one that floods its error output still finishes", noisy?.Trim() == "48");

        _ = BoundedProcess.Run("no-such-program-here.exe", "", TimeSpan.FromSeconds(1), out var missing);
        Check("one that is not there is an error, not a crash", !string.IsNullOrEmpty(missing));
    }

    // ------------------------------------------------------------- the allowlist

    /// <summary>
    /// The gate, swept across every byte. This is the check that matters most: it
    /// is the one that would catch somebody widening the allowlist by one digit.
    /// </summary>
    private static void AllowlistRefusesEverythingElse()
    {
        Section("The write allowlist");

        // The two that are deliberately enabled, named here so that this file
        // has to be edited too if the set ever changes.
        var permitted = new HashSet<uint> { 0x27, 0x2E };

        var leaked = new List<string>();

        for (uint opcode = 0; opcode <= 0xFF; opcode++)
        {
            if (permitted.Contains(opcode)) continue;

            try
            {
                // Four zero bytes: if this ever reached firmware it would be a
                // set-something-to-nothing, so it must not reach firmware.
                BiosCalls.Write(opcode, [0x00, 0x00, 0x00, 0x00]);
                leaked.Add($"0x{opcode:X2}");
            }
            catch (InvalidOperationException)
            {
                // Refused by the gate, before any WMI call. Correct.
            }
            catch (Exception ex)
            {
                leaked.Add($"0x{opcode:X2} ({ex.GetType().Name})");
            }
        }

        Check("every opcode outside the two permitted writes is refused",
            leaked.Count == 0,
            leaked.Count == 0 ? null : "these got through: " + string.Join(", ", leaked));

        // The specific ones the comments promise are refused.
        Check("0x32 set fan table is refused", Refuses(() => BiosCalls.Write(0x32, [0, 0, 0, 0])));
        Check("0x1A set fan mode is refused — nothing proved this board needs it",
            Refuses(() => BiosCalls.Write(0x1A, [0, 0, 0, 0])));
        Check("0x29 set CPU power limit is refused", Refuses(() => BiosCalls.Write(0x29, [0, 0, 0, 0])));
        Check("0x2D — the read — is refused as a write", Refuses(() => BiosCalls.Write(0x2D, [0, 0, 0, 0])));

        Section("The read allowlist");

        var permittedReads = new HashSet<uint> { 0x10, 0x23, 0x26, 0x28, 0x2C, 0x2D, 0x2F, 0x35 };
        var readLeaks = new List<string>();

        for (uint opcode = 0; opcode <= 0xFF; opcode++)
        {
            if (permittedReads.Contains(opcode)) continue;

            try
            {
                BiosCalls.Read(opcode, [0x00, 0x00, 0x00, 0x00], 4);
                readLeaks.Add($"0x{opcode:X2}");
            }
            catch (InvalidOperationException)
            {
            }
            catch (Exception ex)
            {
                readLeaks.Add($"0x{opcode:X2} ({ex.GetType().Name})");
            }
        }

        Check("every opcode outside the eight permitted reads is refused",
            readLeaks.Count == 0,
            readLeaks.Count == 0 ? null : "these got through: " + string.Join(", ", readLeaks));

        Check("0x2E — the write — is refused as a read", Refuses(() => BiosCalls.Read(0x2E, [0, 0, 0, 0], 4)));

        Section("Write payloads");

        // A short buffer would have the firmware reading past the end of it.
        Check("a three-byte payload is refused", Refuses(() => BiosCalls.Write(0x2E, [0, 0, 0])));
        Check("a five-byte payload is refused", Refuses(() => BiosCalls.Write(0x2E, [0, 0, 0, 0, 0])));
        Check("an empty payload is refused", Refuses(() => BiosCalls.Write(0x2E, [])));
    }

    // -------------------------------------------------------- percent to a level

    private static void PercentageConversion()
    {
        Section("Percentage to fan level");

        // The four the brief names, plus the two that bracket them.
        Check("0 % clamps up to the minimum level 20", FanPlan.LevelForPercent(0) == 20,
            $"got {FanPlan.LevelForPercent(0)}");

        Check("1 % clamps up to the minimum level 20", FanPlan.LevelForPercent(1) == 20,
            $"got {FanPlan.LevelForPercent(1)}");

        Check("99 % is level 54", FanPlan.LevelForPercent(99) == 54,
            $"got {FanPlan.LevelForPercent(99)}");

        Check("100 % is level 55", FanPlan.LevelForPercent(100) == 55,
            $"got {FanPlan.LevelForPercent(100)}");

        Check("50 % is level 28", FanPlan.LevelForPercent(50) == 28,
            $"got {FanPlan.LevelForPercent(50)}");

        // Out of range in both directions, because a pipe is an untrusted input even
        // when the only thing on the other end is supposed to be Islet.
        Check("-50 % is clamped, not negative", FanPlan.LevelForPercent(-50) == 20,
            $"got {FanPlan.LevelForPercent(-50)}");

        Check("1000 % is clamped to the maximum", FanPlan.LevelForPercent(1000) == 55,
            $"got {FanPlan.LevelForPercent(1000)}");

        var everyPercent = Enumerable.Range(0, 101).Select(FanPlan.LevelForPercent).ToArray();

        Check("no percentage anywhere produces a level below 20",
            everyPercent.All(level => level >= 20),
            "lowest was " + everyPercent.Min());

        Check("no percentage anywhere produces a level above 55",
            everyPercent.All(level => level <= 55),
            "highest was " + everyPercent.Max());

        Check("the mapping never goes down as the percentage goes up",
            everyPercent.Zip(everyPercent.Skip(1)).All(pair => pair.Second >= pair.First));
    }

    // ----------------------------------------------------- the thermal override

    private static void ThermalOverride()
    {
        Section("The temperature override");

        var limits = ThermalLimits.Hardware;
        var floor = new FloorTable();

        // One degree under the GPU limit: the user still gets what they asked for.
        var cool = Decide(limits, floor, gpu: limits.GpuLimitC - 1, zone: 40);
        Check("one degree below the GPU limit, the percentage still applies",
            cool.TakeControl, cool.Describe());

        // Exactly on it. "At" has to count, or the limit is not a limit.
        var exactly = Decide(limits, floor, gpu: limits.GpuLimitC, zone: 40);
        Check("exactly at the GPU limit, the percentage is abandoned",
            !exactly.TakeControl && exactly.Reason == FanReason.ThermalOverride, exactly.Describe());

        var over = Decide(limits, floor, gpu: limits.GpuLimitC + 5, zone: 40);
        Check("above the GPU limit, the percentage is abandoned",
            !over.TakeControl && over.Reason == FanReason.ThermalOverride, over.Describe());

        var zoneExactly = Decide(limits, floor, gpu: 40, zone: limits.CpuZoneLimitC);
        Check("exactly at the CPU-zone limit, the percentage is abandoned",
            !zoneExactly.TakeControl && zoneExactly.Reason == FanReason.ThermalOverride, zoneExactly.Describe());

        var zoneOver = Decide(limits, floor, gpu: 40, zone: limits.CpuZoneLimitC + 3);
        Check("above the CPU-zone limit, the percentage is abandoned",
            !zoneOver.TakeControl && zoneOver.Reason == FanReason.ThermalOverride, zoneOver.Describe());

        // The override outranks max fans, which outranks everything else.
        var maxWhileHot = FanPlan.Decide(
            new FanPlan.Inputs(true, 30, true, new Temps(limits.GpuLimitC + 1, 40), 1000, 99_000, 0, 2),
            limits, floor);

        Check("even with max fans on, too hot hands the fans to the BIOS",
            !maxWhileHot.TakeControl && maxWhileHot.Reason == FanReason.ThermalOverride, maxWhileHot.Describe());

        // The latch.
        var latched = FanPlan.Decide(
            new FanPlan.Inputs(true, 30, false, new Temps(40, 40), Now: 1000, LeaseExpiresAt: 99_000,
                OverrideUntil: 20_000, SecondsSinceLastTick: 2),
            limits, floor);

        Check("while the override is latched, a cool reading does not give control back",
            !latched.TakeControl && latched.Reason == FanReason.ThermalCooldown, latched.Describe());

        var unlatched = FanPlan.Decide(
            new FanPlan.Inputs(true, 30, false, new Temps(40, 40), Now: 25_000, LeaseExpiresAt: 99_000,
                OverrideUntil: 20_000, SecondsSinceLastTick: 2),
            limits, floor);

        Check("once the latch expires and things are cool, the percentage applies again",
            unlatched.TakeControl, unlatched.Describe());

        Section("The hysteresis on the way back");

        Check("one degree under the limit is not cool enough to resume",
            !FanPlan.HasCooledEnough(new Temps(limits.GpuLimitC - 1, 40), limits));

        Check("a full hysteresis margin under the limit is cool enough",
            FanPlan.HasCooledEnough(new Temps(limits.GpuLimitC - limits.ReleaseHysteresisC - 0.1, 40), limits));

        Section("The limits themselves");

        // Not a style check. These are the numbers justified against what the
        // hardware reports, and a silent edit to either is the kind of change this
        // whole file exists to catch.
        Check("the GPU limit is 87 °C, NVIDIA's own target specification for this part",
            Math.Abs(limits.GpuLimitC - 87.0) < 0.001, $"it is {limits.GpuLimitC}");

        Check("the CPU-zone limit is 95 °C",
            Math.Abs(limits.CpuZoneLimitC - 95.0) < 0.001, $"it is {limits.CpuZoneLimitC}");

        Check("both limits are below the GPU slowdown temperature of 97 °C",
            limits.GpuLimitC < 97 && limits.CpuZoneLimitC < 97);
    }

    // ------------------------------------------------------------- the watchdog

    private static void Watchdog()
    {
        Section("The watchdog");

        var limits = ThermalLimits.Hardware;
        var floor = new FloorTable();
        var temps = new Temps(45, 50);

        var live = FanPlan.Decide(
            new FanPlan.Inputs(true, 40, false, temps, Now: 10_000, LeaseExpiresAt: 25_000,
                OverrideUntil: 0, SecondsSinceLastTick: 2),
            limits, floor);

        Check("with five seconds of lease left, the fans are still held", live.TakeControl, live.Describe());

        var onTheDot = FanPlan.Decide(
            new FanPlan.Inputs(true, 40, false, temps, Now: 25_000, LeaseExpiresAt: 25_000,
                OverrideUntil: 0, SecondsSinceLastTick: 2),
            limits, floor);

        Check("the moment the lease expires, the fans go back to the BIOS",
            !onTheDot.TakeControl && onTheDot.Reason == FanReason.LeaseExpired, onTheDot.Describe());

        var longGone = FanPlan.Decide(
            new FanPlan.Inputs(true, 40, false, temps, Now: 600_000, LeaseExpiresAt: 25_000,
                OverrideUntil: 0, SecondsSinceLastTick: 2),
            limits, floor);

        Check("long after the lease expires, they are still back with the BIOS",
            !longGone.TakeControl && longGone.Reason == FanReason.LeaseExpired, longGone.Describe());

        var maxFanExpired = FanPlan.Decide(
            new FanPlan.Inputs(false, 0, true, temps, Now: 25_000, LeaseExpiresAt: 25_000,
                OverrideUntil: 0, SecondsSinceLastTick: 2),
            limits, floor);

        Check("max fans expires with the lease too — nothing is held for ever",
            !maxFanExpired.TakeControl && maxFanExpired.Reason == FanReason.LeaseExpired, maxFanExpired.Describe());

        Check("the lease is short enough that a person would still be at the machine",
            FanController.LeaseSeconds == 15, $"it is {FanController.LeaseSeconds} s, not the 15 this check expects");
    }

    // ----------------------------------------------------------------- the floor

    private static void FloorNeverUndercutsTheFirmware()
    {
        Section("The floor at load");

        var limits = ThermalLimits.Hardware;

        // A firmware that was actually watched behaving like a fan controller:
        // quiet when cool, louder when hot, across a wide span.
        var floor = Curve();

        var held = Decide(limits, floor, gpu: 78, zone: 60, percent: 30);

        Check("a 30 % request at 78 °C is raised to the level the firmware chose there",
            held.TakeControl && held.Level == 44 && held.Reason == FanReason.RaisedToFloor,
            held.Describe());

        var cooler = Decide(limits, floor, gpu: 45, zone: 45, percent: 60);

        Check("the same request when cool is not raised — the floor only bites at load",
            cooler.TakeControl && cooler.Level == FanPlan.LevelForPercent(60), cooler.Describe());

        Check("a floor observed at 78 °C still applies at 84 °C, where nothing was observed",
            floor.FloorFor(84) >= 44, $"floor at 84 is {floor.FloorFor(84)}");

        Check("the floor never falls as the temperature rises",
            Enumerable.Range(20, 80)
                .Select(c => floor.FloorFor(c))
                .Zip(Enumerable.Range(21, 80).Select(c => floor.FloorFor(c)))
                .All(pair => pair.Second >= pair.First));

        Check("the seed floor is already non-trivial before anything has been observed",
            new FloorTable().FloorFor(88) > FanPlan.MinLevel,
            $"seed floor at 88 °C is {new FloorTable().FloorFor(88)}");

        Check("a user's higher request is honoured when it is above the floor",
            Decide(limits, floor, gpu: 78, zone: 60, percent: 100).Level == 55);

        // A single low sample taken while the fans were spinning up must not become
        // the floor for that bucket.
        var learning = Curve();
        learning.Observe(78, 22);

        Check("the floor keeps the highest level the firmware was seen to choose",
            learning.FloorFor(78) == 44, $"got {learning.FloorFor(78)}");

        Check("a reset level of 0xFF is not learned as a floor",
            Observed(0xFF) <= 46, "0xFF was taken as a real level");

        Check("a level of 0 is not learned as a floor", Observed(0) <= 46);

        // Round-tripping through the restore file must not lose the curve, and must
        // not lose the evidence that made it credible either.
        var (buckets, coldest, hottest, lowest, highest) = Curve().Capture();
        var reloaded = new FloorTable();
        reloaded.Restore(buckets, coldest, hottest, lowest, highest);

        Check("the learned floor survives being saved and reloaded",
            reloaded.FloorFor(78) == 44, $"got {reloaded.FloorFor(78)}");

        Check("and so does the evidence that made it credible", reloaded.IsCredible,
            reloaded.DescribeEvidence());

        Section("A fan reading that is not a fan reading");

        // This is board 8BB2, measured: across a 45 °C swing in the CPU zone the
        // reported level moved from 52 to 54 and no further. If observations like
        // these were trusted, every request a user made would be raised to 54 and
        // the percentage slider would do nothing while reporting that it had.
        var flat = new FloorTable();
        foreach (var (celsius, level) in new (double, byte)[]
                 { (52, 53), (62, 54), (71, 53), (97, 54), (79, 52), (55, 53) })
        {
            flat.Observe(celsius, level);
        }

        Check("a level that never moves across a 45 °C swing is not treated as a curve",
            !flat.IsCredible, flat.DescribeEvidence());

        Check("so the floor falls back to the seed rather than pinning everything at 54",
            flat.FloorFor(52) < 54, $"floor at 52 °C is {flat.FloorFor(52)}");

        var flatHeld = Decide(limits, flat, gpu: 45, zone: 52, percent: 30);

        // It may still be nudged up by the SEED floor — that is the floor doing its
        // job on a cool machine, and it is a couple of counts. What must not happen
        // is the 54 the flat observations would have produced, which is the whole
        // difference between a slider that works and one that only looks like it.
        Check("and a 30 % request is not silently raised to 98 %",
            flatHeld.Level <= 24, flatHeld.Describe());

        var wouldHaveBeen = Decide(limits, flat, gpu: 45, zone: 52, percent: 30).Level;
        Check("the gap between trusting that reading and not is most of the slider",
            54 - wouldHaveBeen > 25, $"level would have been {wouldHaveBeen}");

        Check("a real curve, by contrast, is credible", Curve().IsCredible, Curve().DescribeEvidence());

        // The span has to be wide AND the level has to move. Neither alone is enough.
        var wideButFlat = new FloorTable();
        wideButFlat.Observe(40, 30);
        wideButFlat.Observe(90, 31);
        Check("a wide temperature span with a level that barely moves is not a curve",
            !wideButFlat.IsCredible, wideButFlat.DescribeEvidence());

        var movingButNarrow = new FloorTable();
        movingButNarrow.Observe(70, 30);
        movingButNarrow.Observe(74, 50);
        Check("a big level change over a narrow span is not a curve either",
            !movingButNarrow.IsCredible, movingButNarrow.DescribeEvidence());
    }

    /// <summary>A floor table that has watched something behaving like a fan curve.</summary>
    private static FloorTable Curve()
    {
        var table = new FloorTable();
        table.Observe(42, 22);
        table.Observe(55, 26);
        table.Observe(66, 33);
        table.Observe(78, 44);
        return table;
    }

    private static byte Observed(byte level)
    {
        var table = Curve();
        table.Observe(78, level);
        return table.FloorFor(78);
    }

    // --------------------------------------------------------------- max fans

    private static void MaxFanAlwaysAvailable()
    {
        Section("Max fans");

        var limits = ThermalLimits.Hardware;
        var floor = new FloorTable();

        foreach (var percent in new[] { 0, 1, 30, 50, 100 })
        {
            var action = FanPlan.Decide(
                new FanPlan.Inputs(true, percent, true, new Temps(50, 50), 1000, 99_000, 0, 2),
                limits, floor);

            Check($"max fans beats a {percent} % setting",
                action.TakeControl && action.MaxFan && action.Level == FanPlan.MaxLevel, action.Describe());
        }

        var withoutPercent = FanPlan.Decide(
            new FanPlan.Inputs(false, 0, true, new Temps(50, 50), 1000, 99_000, 0, 2),
            limits, floor);

        Check("max fans works with no percentage set at all",
            withoutPercent.TakeControl && withoutPercent.MaxFan, withoutPercent.Describe());

        var hotFloor = new FloorTable();
        hotFloor.Observe(80, 50);

        var maxAtLoad = FanPlan.Decide(
            new FanPlan.Inputs(true, 10, true, new Temps(80, 60), 1000, 99_000, 0, 2),
            limits, hotFloor);

        Check("max fans is never pulled down by a low percentage at load",
            maxAtLoad.Level == FanPlan.MaxLevel, maxAtLoad.Describe());
    }

    // ------------------------------------------------- sleep, and having no data

    private static void SleepAndBlindness()
    {
        Section("Sleep, and no temperature at all");

        var limits = ThermalLimits.Hardware;
        var floor = new FloorTable();

        var jumped = FanPlan.Decide(
            new FanPlan.Inputs(true, 30, false, new Temps(45, 45), 1000, 99_000, 0,
                SecondsSinceLastTick: FanPlan.SleepJumpSeconds + 1),
            limits, floor);

        Check("a tick that overran by more than the sleep threshold hands the fans back",
            !jumped.TakeControl && jumped.Reason == FanReason.TimeJump, jumped.Describe());

        var normal = FanPlan.Decide(
            new FanPlan.Inputs(true, 30, false, new Temps(45, 45), 1000, 99_000, 0, SecondsSinceLastTick: 2.4),
            limits, floor);

        Check("an ordinary tick does not", normal.TakeControl, normal.Describe());

        var blind = FanPlan.Decide(
            new FanPlan.Inputs(true, 30, false, new Temps(null, null), 1000, 99_000, 0, 2),
            limits, floor);

        Check("with no temperature reading at all, the fans go back to the BIOS",
            !blind.TakeControl && blind.Reason == FanReason.NoTemperature, blind.Describe());

        var gpuOnly = FanPlan.Decide(
            new FanPlan.Inputs(true, 30, false, new Temps(50, null), 1000, 99_000, 0, 2),
            limits, floor);

        Check("one working sensor is enough to carry on", gpuOnly.TakeControl, gpuOnly.Describe());

        var blindAndHot = FanPlan.Decide(
            new FanPlan.Inputs(true, 30, false, new Temps(null, 99), 1000, 99_000, 0, 2),
            limits, floor);

        Check("a missing GPU reading does not hide a hot CPU zone",
            !blindAndHot.TakeControl && blindAndHot.Reason == FanReason.ThermalOverride, blindAndHot.Describe());

        var nothingAsked = FanPlan.Decide(
            new FanPlan.Inputs(false, 0, false, new Temps(45, 45), 1000, 99_000, 0, 2),
            limits, floor);

        Check("with nothing asked for, the BIOS has the fans",
            !nothingAsked.TakeControl && nothingAsked.Reason == FanReason.Automatic, nothingAsked.Describe());
    }

    // ------------------------------------------------------------ crash recovery

    private static void RestorePointSurvivesACrash()
    {
        Section("The restore point");

        var scratch = Path.Combine(Path.GetTempPath(), "islet-fan-checks-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            FanRestore.DirectoryOverride = scratch;

            Check("nothing is on disk before control is taken", !FanRestore.WasHolding);

            FanRestore.Write(level: 24, maxFan: false);

            // The simulated crash: no Clear(), no exit hook, nothing. This is
            // exactly the state a kill leaves behind, and the next start has only
            // the file to go on.
            Check("the restore point is on disk the moment control is taken", FanRestore.WasHolding);

            var read = FanRestore.Read();
            Check("the next start can read back what was being held",
                read is { Level: 24, MaxFan: false }, $"got {read?.Level}/{read?.MaxFan}");

            Check("and it records when, so the log can say what it is putting right",
                !string.IsNullOrWhiteSpace(read?.HeldSince));

            FanRestore.Clear();
            Check("handing control back removes it", !FanRestore.WasHolding);

            // A torn file still has to mean "it was holding", because that is the
            // only thing the next start actually needs to know.
            Directory.CreateDirectory(scratch);
            File.WriteAllText(FanRestore.RestoreFile, "{ \"level\": 24, \"maxFa");

            Check("a half-written restore point still means it was holding", FanRestore.WasHolding);
            Check("and reading it does not throw", FanRestore.Read() is not null);

            FanRestore.Clear();

            // No .tmp file may be left where a reader would find it.
            FanRestore.Write(level: 30, maxFan: true);
            Check("the atomic write leaves no stray temporary file behind",
                !File.Exists(FanRestore.RestoreFile + ".tmp"));

            var maxFanPoint = FanRestore.Read();
            Check("the max-fan flag round-trips too", maxFanPoint is { MaxFan: true });

            FanRestore.Clear();

            Section("The learned floor on disk");

            FanRestore.SaveFloor(
                new FanFloorSnapshot([20, 21, 22, 26, 33, 40, 48, 55], 42, 78, 22, 44));

            var loaded = FanRestore.LoadFloor();

            Check("the floor table round-trips through disk",
                loaded is not null && loaded.Buckets.Length == 8 && loaded.Buckets[4] == 33,
                loaded is null ? "it came back null" : string.Join(",", loaded.Buckets));

            Check("and carries the span it was learned over, not just the numbers",
                loaded is { Coldest: 42, Hottest: 78, Lowest: 22, Highest: 44 },
                loaded is null ? "null" : $"{loaded.Coldest}–{loaded.Hottest}, {loaded.Lowest}–{loaded.Highest}");

            File.WriteAllText(FanRestore.FloorFile, "not json at all");
            Check("a corrupt floor file comes back as nothing rather than throwing",
                FanRestore.LoadFloor() is null);
        }
        finally
        {
            FanRestore.DirectoryOverride = null;
            try { Directory.Delete(scratch, recursive: true); } catch (IOException) { }
        }
    }

    // ------------------------------------------------------------------ plumbing

    private static FanAction Decide(
        ThermalLimits limits, FloorTable floor, double gpu, double zone, int percent = 30) =>
        FanPlan.Decide(
            new FanPlan.Inputs(
                WantsControl: true,
                Percent: percent,
                MaxFanRequested: false,
                Temps: new Temps(gpu, zone),
                Now: 1000,
                LeaseExpiresAt: 99_000,
                OverrideUntil: 0,
                SecondsSinceLastTick: 2),
            limits, floor);

    private static bool Refuses(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok, string? detail = null)
    {
        if (ok)
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
            return;
        }

        _failed++;
        Console.WriteLine($"  FAIL  {what}");
        if (detail is not null) Console.WriteLine($"          {detail}");
    }
}
