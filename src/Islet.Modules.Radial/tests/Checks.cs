// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;

namespace Islet.Modules.Radial.Tests;

/// <summary>
/// Headless checks for the radial menu.
///
/// Same shape as tests\Checks.cs in Islet.Core and in the Display module: a
/// console program, no framework, no packages. Nothing here opens a window, takes
/// a shortcut, writes to %APPDATA% or goes near the network — the settings round
/// trip works inside a throwaway folder under %TEMP% and deletes it again. Safe to
/// run while Islet is live.
///
/// What it is really for is the geometry. The entire argument for a radial menu is
/// that pointing in a direction is faster than reading a list, and that argument
/// is only true if the slot under the pointer is decided by the angle and nothing
/// else. Every way of getting that wrong — the sign on y, the half-wedge shift
/// that centres the first slot, the wrap at twelve o'clock, a slot count that does
/// not divide 360 — produces a menu that still looks perfectly fine in a
/// screenshot and feels wrong in the hand. None of it is visible to a person
/// driving the thing by hand, because the pointer is never exactly on a boundary
/// when a human is moving it. So it is checked here instead.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        AngleChecks();
        SlotChecks();
        WrapChecks();
        AwkwardCountChecks();
        DeadZoneChecks();
        FlickChecks();
        RoundTripChecks();
        OptionsChecks();
        PaletteChecks();
        DirectionNameChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Up is zero and the angle grows clockwise, in screen coordinates where y
    /// grows downwards. Get the sign on y wrong and the menu runs anticlockwise —
    /// which looks entirely plausible until you try to use it.
    /// </summary>
    private static void AngleChecks()
    {
        Section("Angles: clockwise from twelve o'clock, y downwards");

        Close("straight up is 0", 0, RadialGeometry.AngleOf(0, -100));
        Close("three o'clock is 90", 90, RadialGeometry.AngleOf(100, 0));
        Close("straight down is 180", 180, RadialGeometry.AngleOf(0, 100));
        Close("nine o'clock is 270", 270, RadialGeometry.AngleOf(-100, 0));

        Close("up and right is 45", 45, RadialGeometry.AngleOf(70, -70));
        Close("down and right is 135", 135, RadialGeometry.AngleOf(70, 70));
        Close("down and left is 225", 225, RadialGeometry.AngleOf(-70, 70));
        Close("up and left is 315", 315, RadialGeometry.AngleOf(-70, -70));

        // Distance must not change the angle at all. This is the property the whole
        // interaction rests on: a flick of 30 pixels aims exactly where a sweep of
        // 600 does.
        Close("30 px up-right and 600 px up-right are the same angle",
            RadialGeometry.AngleOf(21, -21), RadialGeometry.AngleOf(424, -424));

        Eq("360 folds to 0", 0.0, RadialGeometry.Normalise(360));
        Eq("-90 folds to 270", 270.0, RadialGeometry.Normalise(-90));
        Eq("720 folds to 0", 0.0, RadialGeometry.Normalise(720));
        Check("a hair under zero never folds to 360", RadialGeometry.Normalise(-0.0000001) < 360);
        Check("every fold lands in [0, 360)", FoldsStayInRange());

        PointAtIsTheInverse();
    }

    private static bool FoldsStayInRange()
    {
        for (var i = -2000; i <= 2000; i++)
        {
            var folded = RadialGeometry.Normalise(i * 0.37);
            if (folded < 0 || folded >= 360) return false;
        }

        return true;
    }

    /// <summary>
    /// PointAt is what the drawing uses and AngleOf is what the hit-testing uses.
    /// If they ever disagree, the wedge you are pointing at and the wedge that
    /// lights up are different ones — the single worst bug this module can have,
    /// and the hardest to see, because both halves look right on their own.
    /// </summary>
    private static void PointAtIsTheInverse()
    {
        var worst = 0.0;

        for (var angle = 0; angle < 360; angle++)
        {
            var (x, y) = RadialGeometry.PointAt(500, 400, 120, angle);
            var back = RadialGeometry.AngleOf(x - 500, y - 400);

            var error = Math.Abs(back - angle);
            if (error > 180) error = 360 - error;
            worst = Math.Max(worst, error);
        }

        Check($"drawing and hit-testing agree at every degree (worst {worst:0.######}°)", worst < 1e-9);
    }

    // ------------------------------------------------------------------

    private static void SlotChecks()
    {
        Section("Slots: eight of them, slot 0 centred on twelve o'clock");

        Eq("straight up is slot 0", 0, RadialGeometry.SlotAt(0, 8));
        Eq("45° is slot 1", 1, RadialGeometry.SlotAt(45, 8));
        Eq("90° is slot 2", 2, RadialGeometry.SlotAt(90, 8));
        Eq("180° is slot 4", 4, RadialGeometry.SlotAt(180, 8));
        Eq("270° is slot 6", 6, RadialGeometry.SlotAt(270, 8));
        Eq("315° is slot 7", 7, RadialGeometry.SlotAt(315, 8));

        // Slot 0 is *centred* on twelve, not started there, so it reaches 22.5° in
        // both directions. A ring whose first wedge began at twelve would put a
        // boundary exactly where the pointer most often is.
        Eq("22.4° is still slot 0", 0, RadialGeometry.SlotAt(22.4, 8));
        Eq("22.6° has crossed into slot 1", 1, RadialGeometry.SlotAt(22.6, 8));
        Eq("the boundary itself belongs to the higher slot", 1, RadialGeometry.SlotAt(22.5, 8));

        Eq("337.4° is slot 7", 7, RadialGeometry.SlotAt(337.4, 8));
        Eq("337.6° has wrapped into slot 0", 0, RadialGeometry.SlotAt(337.6, 8));

        Check("every angle maps into range for 3..12 slots", EveryAngleInRange());
        Check("every slot is reachable for 3..12 slots", EverySlotReachable());
    }

    private static bool EveryAngleInRange()
    {
        for (var count = RadialGeometry.MinimumSlots; count <= RadialGeometry.MaximumSlots; count++)
        {
            for (var step = 0; step < 36000; step++)
            {
                var slot = RadialGeometry.SlotAt(step / 100.0, count);
                if (slot < 0 || slot >= count) return false;
            }
        }

        return true;
    }

    private static bool EverySlotReachable()
    {
        for (var count = RadialGeometry.MinimumSlots; count <= RadialGeometry.MaximumSlots; count++)
        {
            var seen = new bool[count];
            for (var step = 0; step < 36000; step++) seen[RadialGeometry.SlotAt(step / 100.0, count)] = true;

            foreach (var hit in seen)
            {
                if (!hit) return false;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Twelve o'clock is where the wrap is, and it is also the direction people
    /// flick in most, so it gets its own section.
    /// </summary>
    private static void WrapChecks()
    {
        Section("The wrap at twelve o'clock");

        Eq("359.9° is slot 0, not slot 7", 0, RadialGeometry.SlotAt(359.9, 8));
        Eq("0.1° is slot 0", 0, RadialGeometry.SlotAt(0.1, 8));
        Eq("exactly 360 is slot 0", 0, RadialGeometry.SlotAt(360, 8));
        Eq("a negative angle wraps the right way", 0, RadialGeometry.SlotAt(-1, 8));
        Eq("-30° is slot 7", 7, RadialGeometry.SlotAt(-30, 8));

        // Through the pointer offsets rather than the angles, which is how it is
        // actually reached: a pointer one pixel to the left of straight up.
        var justLeftOfUp = RadialGeometry.HitTest(-1, -200, 8, 44);
        var justRightOfUp = RadialGeometry.HitTest(1, -200, 8, 44);
        Eq("one pixel left of straight up is slot 0", 0, justLeftOfUp.Slot);
        Eq("one pixel right of straight up is slot 0", 0, justRightOfUp.Slot);
        Check("the two sides of twelve o'clock agree", justLeftOfUp.Slot == justRightOfUp.Slot);

        // A sweep from the middle of slot 7 to the middle of slot 0 crosses one
        // boundary and must change slot once. The failure this catches is a wedge
        // that gets split in two by the wrap, which shows up as a second change.
        Eq("a sweep from slot 7's middle to slot 0's middle changes slot once",
            1, ChangesBetween(315, 360));

        // Over a whole revolution there are exactly as many changes as slots, and
        // no more. One too many means a slot is being broken in half at the wrap;
        // one too few means two slots have been merged.
        Eq("a full revolution changes slot exactly eight times", 8, ChangesBetween(0, 360));
        Eq("eleven slots, a full revolution, eleven changes", 11, ChangesBetween(0, 360, 11));

        // Slot 0 is the only one that is split by the start of the sweep, because
        // it straddles it. Every other slot must be one unbroken arc — a slot you
        // can flick at twice from the same direction is not a slot.
        Check("every slot but the one at twelve o'clock is a single unbroken arc", SlotsAreContiguous());
    }

    /// <summary>How many times the slot changes while sweeping an arc.</summary>
    private static int ChangesBetween(double from, double to, int slots = 8)
    {
        var changes = 0;
        var previous = RadialGeometry.SlotAt(from, slots);

        for (var angle = from; angle <= to; angle += 0.01)
        {
            var slot = RadialGeometry.SlotAt(angle, slots);
            if (slot != previous) changes++;
            previous = slot;
        }

        return changes;
    }

    private static bool SlotsAreContiguous()
    {
        for (var count = RadialGeometry.MinimumSlots; count <= RadialGeometry.MaximumSlots; count++)
        {
            var runs = new int[count];
            var previous = -1;

            for (var step = 0; step < 36000; step++)
            {
                var slot = RadialGeometry.SlotAt(step / 100.0, count);
                if (slot != previous) runs[slot]++;
                previous = slot;
            }

            for (var slot = 0; slot < count; slot++)
            {
                // Slot 0 gets two runs because the sweep starts in the middle of it.
                var expected = slot == 0 ? 2 : 1;
                if (runs[slot] != expected) return false;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Counts that do not divide 360 evenly. Seven slots is 51.428571…° each, and
    /// the repeating decimal is exactly where a floor can fall off the end of the
    /// array.
    /// </summary>
    private static void AwkwardCountChecks()
    {
        Section("Slot counts that do not divide 360 evenly");

        foreach (var count in new[] { 7, 11, 9 })
        {
            var wedge = 360.0 / count;

            Eq($"{count} slots: up is slot 0", 0, RadialGeometry.SlotAt(0, count));
            Eq($"{count} slots: one wedge round is slot 1", 1, RadialGeometry.SlotAt(wedge, count));
            Eq($"{count} slots: the last wedge is slot {count - 1}",
                count - 1, RadialGeometry.SlotAt(wedge * (count - 1), count));

            // Just inside the far edge of the last wedge — the value that lands on
            // the count itself if the clamp is missing.
            Eq($"{count} slots: a hair before the wrap is still the last slot",
                count - 1, RadialGeometry.SlotAt(360 - (wedge / 2) - 0.0001, count));
            Eq($"{count} slots: a hair after the wrap is slot 0",
                0, RadialGeometry.SlotAt(360 - (wedge / 2) + 0.0001, count));

            // Every wedge's own centre must map to itself. With 7 slots the centres
            // are 0, 51.43, 102.86 … and the accumulated error is the whole risk.
            var centresOk = true;
            for (var i = 0; i < count; i++)
            {
                if (RadialGeometry.SlotAt(RadialGeometry.CentreAngle(i, count), count) != i) centresOk = false;
            }

            Check($"{count} slots: every wedge centre maps back to its own slot", centresOk);

            // And every boundary must be shared by exactly two neighbouring slots,
            // with nothing falling between them.
            var boundariesOk = true;
            for (var i = 0; i < count; i++)
            {
                var (start, _) = RadialGeometry.Wedge(i, count);
                var below = RadialGeometry.SlotAt(RadialGeometry.Normalise(start - 0.001), count);
                var above = RadialGeometry.SlotAt(RadialGeometry.Normalise(start + 0.001), count);

                if (above != i) boundariesOk = false;
                if (below != (i + count - 1) % count) boundariesOk = false;
            }

            Check($"{count} slots: every boundary divides two neighbours and nothing else", boundariesOk);
        }

        Eq("fewer than three slots is clamped up", RadialGeometry.MinimumSlots, RadialGeometry.ClampSlots(1));
        Eq("more than twelve is clamped down", RadialGeometry.MaximumSlots, RadialGeometry.ClampSlots(40));
        Eq("zero slots is clamped up", RadialGeometry.MinimumSlots, RadialGeometry.ClampSlots(0));
        Eq("a negative count is clamped up", RadialGeometry.MinimumSlots, RadialGeometry.ClampSlots(-5));
    }

    // ------------------------------------------------------------------

    private static void DeadZoneChecks()
    {
        Section("The dead zone");

        const double dead = 44;

        Check("dead centre selects nothing", !RadialGeometry.HitTest(0, 0, 8, dead).IsSelection);
        Check("one pixel out selects nothing", !RadialGeometry.HitTest(0, -1, 8, dead).IsSelection);
        Check("just inside the edge selects nothing", !RadialGeometry.HitTest(0, -43.9, 8, dead).IsSelection);
        Check("just outside the edge selects", RadialGeometry.HitTest(0, -44.1, 8, dead).IsSelection);

        // The boundary is a circle, not a square. A dead zone compared against x and
        // y separately would let the diagonals through early, and the diagonals are
        // four of the eight slots.
        Check("the diagonal at 43 px is still inside",
            !RadialGeometry.HitTest(30.4, -30.4, 8, dead).IsSelection);
        Check("the diagonal at 45 px is outside",
            RadialGeometry.HitTest(31.9, -31.9, 8, dead).IsSelection);

        var inside = RadialGeometry.HitTest(0, -10, 8, dead);
        Eq("a hit inside the dead zone reports slot -1", -1, inside.Slot);
        Close("but still reports the angle, for the drawing", 0, inside.Angle);

        Eq("a NaN dead zone falls back to the default",
            RadialGeometry.DefaultDeadZone, RadialGeometry.ClampDeadZone(double.NaN));
        Eq("a dead zone of zero is clamped up",
            RadialGeometry.MinimumDeadZone, RadialGeometry.ClampDeadZone(0));
        Eq("an enormous dead zone is clamped down",
            RadialGeometry.MaximumDeadZone, RadialGeometry.ClampDeadZone(5000));

        // A dead zone bigger than the flick is the cancel: let go without moving
        // far enough and nothing runs.
        Check("a 20 px flick inside a 44 px dead zone commits nothing",
            !RadialGeometry.HitTest(14, -14, 8, dead).IsSelection);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The property the module exists for, stated as a check: past the dead zone,
    /// distance is irrelevant and only direction counts.
    /// </summary>
    private static void FlickChecks()
    {
        Section("A flick selects the same thing as a sweep");

        var mismatches = 0;

        for (var angle = 0.0; angle < 360; angle += 0.25)
        {
            var near = RadialGeometry.PointAt(0, 0, 50, angle);
            var far = RadialGeometry.PointAt(0, 0, 2000, angle);

            var nearHit = RadialGeometry.HitTest(near.X, near.Y, 8, 44);
            var farHit = RadialGeometry.HitTest(far.X, far.Y, 8, 44);

            if (nearHit.Slot != farHit.Slot) mismatches++;
        }

        Eq("50 px out and 2000 px out always choose the same slot", 0, mismatches);

        // Including right off the edge of the screen, which is where the pointer
        // ends up when the ring opens near a corner.
        var offScreen = RadialGeometry.HitTest(-4000, -2500, 8, 44);
        Eq("a pointer far off the screen still selects by direction", 7, offScreen.Slot);
    }

    // ------------------------------------------------------------------

    private static void RoundTripChecks()
    {
        Section("Settings round trip");

        var folder = Path.Combine(Path.GetTempPath(), "islet-radial-checks-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "radial-settings.json");

        try
        {
            Directory.CreateDirectory(folder);

            var written = new RadialOptions
            {
                Slots = 6,
                DeadZone = 61,
                CommitOnRelease = false,
                Items =
                [
                    new RadialSlot { CommandId = "theme", Label = "Light / dark", Glyph = "\uE793" },
                    new RadialSlot { CommandId = "lock", Label = "Lock", Glyph = "\uE72E" },
                    new RadialSlot(),
                    new RadialSlot
                    {
                        Label = "Settings",
                        Glyph = "\uE713",
                        Children =
                        [
                            new RadialSlot { CommandId = "settings-sound", Label = "Sound" },
                            new RadialSlot { CommandId = "settings-power", Label = "Power" },
                        ],
                    },
                    new RadialSlot { CommandId = "keep-awake", Label = "Keep awake" },
                    new RadialSlot(),
                ],
            };

            written.Save(file);
            Check("the file was written", File.Exists(file));

            var read = RadialOptions.Load(file);

            Eq("slot count survives", 6, read.Slots);
            Eq("dead zone survives", 61.0, read.DeadZone);
            Eq("commit-on-release survives", false, read.CommitOnRelease);
            Eq("the slot list keeps its length", 6, read.Items.Count);
            Eq("a command id survives", "theme", read.Items[0].CommandId);
            Eq("a cached label survives", "Light / dark", read.Items[0].Label);
            Eq("a cached glyph survives", "\uE793", read.Items[0].Glyph);
            Check("an empty slot stays empty", read.Items[2].IsEmpty);
            Check("a sub-ring survives", read.Items[3].IsSubMenu);
            Eq("with its children", 2, read.Items[3].Children!.Count);
            Eq("and their ids", "settings-power", read.Items[3].Children![1].CommandId);

            // The file on disk must not carry the nulls: a settings file people are
            // expected to be able to read by hand should not be two thirds "null".
            var text = File.ReadAllText(file);
            Check("the file does not write out nulls", !text.Contains("null", StringComparison.Ordinal));
            Check("the file is indented, so it can be read by hand",
                text.Contains("\n  ", StringComparison.Ordinal));
        }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (IOException) { /* a checker that cannot tidy up is not a failure */ }
        }
    }

    // ------------------------------------------------------------------

    private static void OptionsChecks()
    {
        Section("What a bad settings file turns into");

        var folder = Path.Combine(Path.GetTempPath(), "islet-radial-checks-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(folder);

            Check("a missing file gives the defaults",
                RadialOptions.Load(Path.Combine(folder, "absent.json")).Items.Count == RadialGeometry.DefaultSlots);

            var corrupt = Path.Combine(folder, "corrupt.json");
            File.WriteAllText(corrupt, "{ this is not json");
            Eq("a corrupt file gives the defaults rather than throwing",
                RadialGeometry.DefaultSlots, RadialOptions.Load(corrupt).Slots);

            // The three ways a file can hold nothing. All give the defaults, and
            // the first two are deliberately not treated as damage: an empty or
            // half-written file means what no file means, and saying otherwise
            // put six lines reading "settings unreadable" into a live app's log
            // over a zero-byte file that nothing was wrong with.
            var empty = Path.Combine(folder, "empty.json");
            File.WriteAllText(empty, "");
            Eq("an empty file gives the defaults", RadialGeometry.DefaultSlots, RadialOptions.Load(empty).Slots);

            var blank = Path.Combine(folder, "blank.json");
            File.WriteAllText(blank, "   \r\n\t ");
            Eq("so does one with only whitespace in it",
                RadialGeometry.DefaultSlots, RadialOptions.Load(blank).Slots);

            var literalNull = Path.Combine(folder, "null.json");
            File.WriteAllText(literalNull, "null");
            Eq("and so does the literal null, which is valid JSON and no settings",
                RadialGeometry.DefaultSlots, RadialOptions.Load(literalNull).Slots);

            var newer = Path.Combine(folder, "newer.json");
            File.WriteAllText(newer, """
                { "slots": 8, "deadZone": 44, "somethingFromTheFuture": { "a": 1 }, "items": [] }
                """);
            var fromTheFuture = RadialOptions.Load(newer);
            Eq("a file from a later version still loads", 8, fromTheFuture.Slots);
            Eq("and is padded out to its slot count", 8, fromTheFuture.Items.Count);

            // Normalise is the contract the rest of the module leans on, so the
            // ways a hand-edited file can break it get checked one at a time.
            Section("Normalising");

            var tooFew = new RadialOptions { Slots = 8, Items = [new RadialSlot { CommandId = "lock" }] }.Normalise();
            Eq("too few slots are padded with empties", 8, tooFew.Items.Count);
            Check("and the padding is empty", tooFew.Items[7].IsEmpty);
            Eq("without disturbing what was there", "lock", tooFew.Items[0].CommandId);

            var tooMany = new RadialOptions
            {
                Slots = 4,
                Items = [new(), new(), new(), new(), new(), new(), new(), new()],
            }.Normalise();
            Eq("too many slots are cut to the count", 4, tooMany.Items.Count);

            var silly = new RadialOptions { Slots = 99, DeadZone = -4 }.Normalise();
            Eq("an impossible slot count is clamped", RadialGeometry.MaximumSlots, silly.Slots);
            Eq("and the list is resized to match", RadialGeometry.MaximumSlots, silly.Items.Count);
            Eq("a negative dead zone is clamped", RadialGeometry.MinimumDeadZone, silly.DeadZone);

            // One level of nesting, and the file is not trusted to respect it.
            var tooDeep = new RadialOptions
            {
                Slots = 3,
                Items =
                [
                    new RadialSlot
                    {
                        Label = "Level one",
                        Children =
                        [
                            new RadialSlot
                            {
                                CommandId = "lock",
                                Label = "Level two",
                                Children = [new RadialSlot { CommandId = "sleep", Label = "Level three" }],
                            },
                        ],
                    },
                    new(),
                    new(),
                ],
            }.Normalise();

            Check("a sub-ring survives", tooDeep.Items[0].IsSubMenu);
            Check("but its children have no children of their own",
                tooDeep.Items[0].Children![0].Children is null);
            Eq("and the child's own command is untouched", "lock", tooDeep.Items[0].Children![0].CommandId);

            var both = new RadialOptions
            {
                Slots = 3,
                Items =
                [
                    new RadialSlot { CommandId = "lock", Children = [new RadialSlot { CommandId = "sleep" }] },
                    new(),
                    new(),
                ],
            }.Normalise();

            Check("a slot that is both an action and a sub-ring becomes a sub-ring",
                both.Items[0].IsSubMenu);
            Check("and loses the action", both.Items[0].CommandId is null);

            var hollow = new RadialOptions
            {
                Slots = 3,
                Items = [new RadialSlot { Label = "Nothing in it", Children = [new RadialSlot()] }, new(), new()],
            }.Normalise();

            Check("a sub-ring with nothing in it is not a sub-ring", !hollow.Items[0].IsSubMenu);

            Section("The shipped ring");

            var defaults = RadialOptions.Defaults();
            Eq("ships with eight slots", RadialGeometry.DefaultSlots, defaults.Slots);
            Eq("and eight entries", RadialGeometry.DefaultSlots, defaults.Items.Count);
            Check("every one of them has a label to draw", AllLabelled(defaults));
            Check("one of them is a sub-ring", AnySubMenu(defaults));
            Check("nothing in it sleeps the machine or empties the bin", NothingDestructive(defaults));
        }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (IOException) { /* ignore */ }
        }
    }

    private static bool AllLabelled(RadialOptions options)
    {
        foreach (var slot in options.Items)
        {
            if (string.IsNullOrWhiteSpace(slot.Label)) return false;

            if (slot.Children is null) continue;
            foreach (var child in slot.Children)
            {
                if (string.IsNullOrWhiteSpace(child.Label)) return false;
            }
        }

        return true;
    }

    private static bool AnySubMenu(RadialOptions options)
    {
        foreach (var slot in options.Items)
        {
            if (slot.IsSubMenu) return true;
        }

        return false;
    }

    /// <summary>
    /// A flick is easy to make by accident while you are still learning the ring,
    /// so the first mistake must not cost anything worse than a settings page
    /// opening. These are the palette commands that would.
    /// </summary>
    /// <summary>
    /// The coupling, checked rather than argued about.
    ///
    /// The whole reason this module reaches into the palette's list instead of
    /// keeping one of its own is that two lists drift. But a shipped default ring
    /// is itself a second list — of ids — and nothing was checking it. A palette
    /// command renamed or dropped would leave a slot on the default ring that
    /// draws, flicks, commits, logs "no palette command called 'x' any more" and
    /// does nothing at all, and every check here would still pass.
    ///
    /// Note what is NOT checked: that a slot's cached label matches the palette's
    /// wording. The ring deliberately says "Light / dark" where the palette says
    /// "Switch to the light theme", because a wedge is not a list row. The id is
    /// the contract; the wording is not.
    ///
    /// This also answers a question about the coupling that was otherwise only
    /// reasoning: these run in a process where PaletteModule is never constructed
    /// and never started, so they are evidence that the ring reaches the list
    /// whether or not the palette module is switched on.
    /// </summary>
    private static void PaletteChecks()
    {
        Section("The ring and the palette do not drift");

        var actions = RadialActions.All();

        Check("the palette's list is reachable with its module never started", actions.Count > 0);

        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in actions) known.Add(action.Id);

        Check("the two entries that only refill a search box are left out",
            !known.Contains("ports") && !known.Contains("ports-all"));

        var defaults = RadialOptions.Defaults();
        var missing = new List<string>();

        foreach (var slot in defaults.Items)
        {
            if (slot.CommandId is { Length: > 0 } id && !known.Contains(id)) missing.Add(id);

            if (slot.Children is null) continue;
            foreach (var child in slot.Children)
            {
                if (child.CommandId is { Length: > 0 } childId && !known.Contains(childId))
                {
                    missing.Add(childId);
                }
            }
        }

        Check(
            missing.Count == 0
                ? "every command on the shipped ring is still in the palette"
                : "every command on the shipped ring is still in the palette — missing: "
                    + string.Join(", ", missing),
            missing.Count == 0);

        // And the same for the ring a user ends up with, since Normalise() pads a
        // short list with empty slots rather than inventing ids.
        var padded = new RadialOptions { Slots = 12, Items = defaults.Items };
        padded.Normalise();

        var invented = false;
        foreach (var slot in padded.Items)
        {
            if (slot.CommandId is { Length: > 0 } id && !known.Contains(id)) invented = true;
        }

        Check("growing the ring adds empty slots, not ids that do not exist", !invented);
    }

    private static bool NothingDestructive(RadialOptions options)
    {
        string[] destructive = ["sleep", "recycle-bin", "lock"];

        foreach (var slot in options.Items)
        {
            if (slot.CommandId is not null && Array.IndexOf(destructive, slot.CommandId) >= 0) return false;

            if (slot.Children is null) continue;
            foreach (var child in slot.Children)
            {
                if (child.CommandId is not null && Array.IndexOf(destructive, child.CommandId) >= 0) return false;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------

    private static void DirectionNameChecks()
    {
        Section("Naming the directions on the settings page");

        Eq("eight slots: 0 is Up", "Up", RadialSettingsView.DirectionName(0, 8));
        Eq("eight slots: 2 is Right", "Right", RadialSettingsView.DirectionName(2, 8));
        Eq("eight slots: 4 is Down", "Down", RadialSettingsView.DirectionName(4, 8));
        Eq("eight slots: 6 is Left", "Left", RadialSettingsView.DirectionName(6, 8));
        Eq("four slots: 1 is Right", "Right", RadialSettingsView.DirectionName(1, 4));
        Eq("twelve slots: 3 is 3 o'clock", "3 o'clock", RadialSettingsView.DirectionName(3, 12));

        // Seven slots has no honest compass name for slot 3, so it says the angle
        // rather than inventing one.
        Eq("seven slots: the angle, rather than a made-up name",
            "154°", RadialSettingsView.DirectionName(3, 7));
    }

    // ---- helpers ----

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }

    private static void Close(string what, double expected, double actual)
    {
        if (Math.Abs(expected - actual) < 1e-9)
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }

}
