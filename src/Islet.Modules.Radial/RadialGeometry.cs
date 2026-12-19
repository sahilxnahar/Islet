// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Radial;

/// <summary>What the pointer is currently over.</summary>
/// <param name="Slot">The slot under the pointer, or -1 for none.</param>
/// <param name="Angle">Degrees clockwise from twelve o'clock, 0 &lt;= a &lt; 360.</param>
/// <param name="Distance">Pixels from the centre.</param>
internal readonly record struct RadialHit(int Slot, double Angle, double Distance)
{
    /// <summary>True when releasing now would run something.</summary>
    public bool IsSelection => Slot >= 0;

    public static RadialHit None(double angle, double distance) => new(-1, angle, distance);
}

/// <summary>
/// Where the pointer is pointing, in slots.
///
/// This is the whole argument for a radial menu, so it is the whole of what is
/// worth checking. A list makes you read, then aim; a ring makes you flick. That
/// only holds if the slot is decided by the *direction* from the centre and not by
/// the distance — so once you are past the dead zone, a flick of forty pixels
/// selects exactly what a sweep of four hundred would. Nothing here knows about
/// windows, pixels on a particular screen, or WPF.
///
/// Conventions, fixed once so the drawing and the hit-testing cannot disagree:
///
/// * Angles are degrees clockwise from twelve o'clock. Up is 0, three o'clock is
///   90, six o'clock is 180.
/// * Screen coordinates, so y grows *downwards*. That sign is the easiest thing in
///   the file to get wrong and the hardest to see when it is wrong: a menu that
///   runs anticlockwise still looks plausible in a screenshot.
/// * Slot 0 is *centred* on twelve o'clock, not started there. A ring whose first
///   wedge began at twelve would put the boundary between two actions exactly
///   where the pointer most often sits.
/// </summary>
internal static class RadialGeometry
{
    /// <summary>Fewer than three and it is not a ring, it is a pair of buttons.</summary>
    internal const int MinimumSlots = 3;

    /// <summary>
    /// Twelve slots is 30 degrees each, which is about as thin as a wedge can get
    /// before a flick starts landing on its neighbour. The default is eight.
    /// </summary>
    internal const int MaximumSlots = 12;

    internal const int DefaultSlots = 8;

    /// <summary>
    /// How far out, in pixels, you have to move before anything is selected.
    ///
    /// The dead zone is what makes releasing without committing possible, and it is
    /// the only cancel that costs nothing: the pointer is already there when the
    /// ring opens.
    /// </summary>
    internal const double DefaultDeadZone = 44;

    internal const double MinimumDeadZone = 16;
    internal const double MaximumDeadZone = 160;

    /// <summary>
    /// The angle of an offset from the centre, clockwise from twelve o'clock.
    ///
    /// <c>Atan2(dx, -dy)</c> rather than the usual <c>Atan2(dy, dx)</c>: that swap
    /// is what turns the mathematical convention (anticlockwise from three
    /// o'clock, y upwards) into the screen one in a single expression instead of a
    /// sequence of corrections.
    /// </summary>
    internal static double AngleOf(double dx, double dy)
    {
        var degrees = Math.Atan2(dx, -dy) * (180.0 / Math.PI);
        return Normalise(degrees);
    }

    /// <summary>Folds any angle into 0 &lt;= a &lt; 360.</summary>
    internal static double Normalise(double degrees)
    {
        var folded = degrees % 360.0;
        if (folded < 0) folded += 360.0;

        // -0.0000001 % 360 is -0.0000001, and += 360 makes it 360 exactly, which is
        // outside the half-open range every other method here assumes.
        return folded >= 360.0 ? 0.0 : folded;
    }

    internal static double DistanceOf(double dx, double dy) => Math.Sqrt((dx * dx) + (dy * dy));

    /// <summary>How wide one wedge is, in degrees.</summary>
    internal static double WedgeWidth(int slots) => 360.0 / ClampSlots(slots);

    /// <summary>
    /// Which slot an angle falls in.
    ///
    /// The half-wedge shift is what centres slot 0 on twelve o'clock, and it is
    /// also what creates the wrap: an angle of 350 degrees belongs to slot 0, not
    /// to the last slot. Everything comes back through the modulo for that reason
    /// rather than being special-cased, because a special case here is a bug that
    /// only shows up in the one direction people point most.
    /// </summary>
    internal static int SlotAt(double angle, int slots)
    {
        var count = ClampSlots(slots);
        var wedge = 360.0 / count;
        var shifted = Normalise(angle + (wedge / 2.0));

        var slot = (int)Math.Floor(shifted / wedge);

        // Floating point: 359.99999999999994 + 22.5 can normalise to a hair under
        // 360, divide to 7.9999999 and floor to 7, which is right — but the same
        // arithmetic on a count that does not divide 360 evenly can land on the
        // count itself. Clamping is cheaper than reasoning about which.
        if (slot >= count) slot = 0;
        if (slot < 0) slot = count - 1;
        return slot;
    }

    /// <summary>
    /// The slot a pointer at this offset selects, or none while it is still inside
    /// the dead zone.
    /// </summary>
    internal static RadialHit HitTest(double dx, double dy, int slots, double deadZone)
    {
        var distance = DistanceOf(dx, dy);
        var angle = AngleOf(dx, dy);

        // Exactly on the centre there is no direction at all, and Atan2(0, 0) is 0
        // rather than undefined, which would silently select whatever sits at
        // twelve o'clock.
        if (distance < ClampDeadZone(deadZone) || distance <= 0) return RadialHit.None(angle, distance);

        return new RadialHit(SlotAt(angle, slots), angle, distance);
    }

    /// <summary>The angle at the middle of a slot — where its label goes.</summary>
    internal static double CentreAngle(int slot, int slots)
    {
        var count = ClampSlots(slots);
        var wedge = 360.0 / count;
        return Normalise(slot * wedge);
    }

    /// <summary>
    /// Where a slot's wedge starts and how far it sweeps, for drawing. The start is
    /// half a wedge anticlockwise of the centre angle, which is the same shift
    /// <see cref="SlotAt"/> undoes.
    /// </summary>
    internal static (double Start, double Sweep) Wedge(int slot, int slots)
    {
        var count = ClampSlots(slots);
        var wedge = 360.0 / count;
        return (Normalise(CentreAngle(slot, count) - (wedge / 2.0)), wedge);
    }

    /// <summary>
    /// A point on a circle about the centre, in screen coordinates. The inverse of
    /// <see cref="AngleOf"/>, and written so that it visibly is: the same swap, the
    /// same sign on y.
    /// </summary>
    internal static (double X, double Y) PointAt(double centreX, double centreY, double radius, double angle)
    {
        var radians = angle * (Math.PI / 180.0);
        return (centreX + (radius * Math.Sin(radians)), centreY - (radius * Math.Cos(radians)));
    }

    internal static int ClampSlots(int slots) => Math.Clamp(slots, MinimumSlots, MaximumSlots);

    internal static double ClampDeadZone(double deadZone) =>
        double.IsNaN(deadZone) ? DefaultDeadZone : Math.Clamp(deadZone, MinimumDeadZone, MaximumDeadZone);
}
