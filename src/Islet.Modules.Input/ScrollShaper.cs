// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Input;

/// <summary>
/// The two things done to a wheel delta after it has been classified and before it
/// goes back out: flattening the notch, and smoothing the glide.
///
/// <para><b>Linear scrolling.</b> Windows has no setting for this and it is the
/// shorter of the two. A mouse that accelerates reports a bigger delta per detent
/// when the wheel is spun fast — 240 or 360 where a slow turn reports 120 — so the
/// same physical notch moves the page a different distance depending on how
/// excited you were. Flattening it is one line: anything over a notch becomes a
/// notch, sign kept.</para>
///
/// <para>Sub-notch deltas are left exactly alone, and that is deliberate rather
/// than an omission. A high-resolution wheel (an MX Master, a Precision trackpad)
/// reports in fractions of a notch by design: a 40 is not an accelerated 120, it
/// is a third of one. Rounding those up to a notch each would treble the scroll
/// rather than flatten it. So this only ever reduces a delta, never raises
/// one — which also means it cannot make a page move further than Windows would
/// have, whatever it is handed.</para>
///
/// <para><b>Smooth scrolling.</b> Harder, and done by draining rather than by
/// planning. The obvious design — expand one notch into eight scheduled steps —
/// falls apart the moment a second notch arrives mid-flight: two overlapping
/// schedules either queue up, so the page keeps moving after the wheel has
/// stopped, or cancel, so a fast scroll goes nowhere. Instead everything owed is
/// added to one number, and a fixed tick pays off a fraction of whatever is
/// outstanding. Overlapping scrolls merge for free, the curve is an ease-out
/// because an exponential decay is one, and the total delivered is exactly the
/// total received: nothing is invented and nothing is lost.</para>
///
/// <para>Every method here is pure. The thread, the clock and <c>SendInput</c> are
/// <see cref="WheelInjector"/>'s business, so the arithmetic can be checked on a
/// machine with no mouse at all.</para>
/// </summary>
internal static class ScrollShaper
{
    /// <summary>One wheel notch, the unit Windows reports deltas in.</summary>
    internal const int WheelNotch = 120;

    /// <summary>How often the drain pays out, in milliseconds.</summary>
    internal const int MinTickMs = 4;

    internal const int MaxTickMs = 40;

    internal const int DefaultTickMs = 12;

    /// <summary>
    /// The share of what is outstanding paid out on each tick, as a percentage.
    /// Kept as a whole number so it can live in a settings file and on a slider
    /// without anybody arguing about floating point.
    /// </summary>
    internal const int MinDrainPercent = 10;

    internal const int MaxDrainPercent = 100;

    internal const int DefaultDrainPercent = 28;

    /// <summary>
    /// How long one scroll may go on gliding before the rest is paid in full. A
    /// geometric drain never quite reaches zero, and a page still creeping half a
    /// second after the wheel stopped feels like a fault rather than a feature.
    /// </summary>
    internal const int GlideCutoffMs = 450;

    /// <summary>
    /// Flattens one delta: anything larger than a notch becomes a notch. Returns
    /// the delta unchanged when there is nothing to flatten, which is what the hook
    /// tests to decide whether it has any reason to interfere at all.
    /// </summary>
    internal static int Linear(int delta)
    {
        if (delta > WheelNotch) return WheelNotch;
        if (delta < -WheelNotch) return -WheelNotch;
        return delta;
    }

    /// <summary>
    /// What one tick of the drain pays out of <paramref name="pending"/>.
    ///
    /// Three rules, and the last two are what stop it running forever:
    /// a fixed share of what is left; never less than one unit, so a remainder of
    /// three cannot take thirty ticks; and never more than what is left, so the
    /// total delivered is exactly the total owed and the sign can never flip.
    /// </summary>
    /// <param name="pending">What is still owed, signed.</param>
    /// <param name="drainPercent">The share to pay, 10 to 100.</param>
    internal static int DrainStep(int pending, int drainPercent)
    {
        if (pending == 0) return 0;

        var percent = Math.Clamp(drainPercent, MinDrainPercent, MaxDrainPercent);
        var magnitude = Math.Abs((long)pending);

        // Rounded up, so a share of 28% of 3 units is 1 rather than 0.
        var step = (magnitude * percent + 99) / 100;
        if (step < 1) step = 1;
        if (step > magnitude) step = magnitude;

        return pending < 0 ? (int)-step : (int)step;
    }

    /// <summary>
    /// How many ticks a given amount takes to drain, for the checks and for the
    /// settings page's "about a quarter of a second" line. Counting rather than
    /// deriving: the clamps in <see cref="DrainStep"/> make a closed form wrong at
    /// exactly the sizes people scroll by.
    /// </summary>
    internal static int TicksToDrain(int pending, int drainPercent)
    {
        var ticks = 0;
        var left = pending;

        // The bound is the number of ticks a 100% sign-flip-free drain of the
        // largest plausible scroll could need; it exists so a bad percentage
        // cannot hang a check rather than because it is ever reached.
        while (left != 0 && ticks < 10_000)
        {
            left -= DrainStep(left, drainPercent);
            ticks++;
        }

        return ticks;
    }

    /// <summary>
    /// Adds a new scroll to what is outstanding. A scroll the other way does not
    /// add to the glide, it ends it: somebody who flicks up and then down wants the
    /// page to go down now, not to finish going up first.
    /// </summary>
    internal static int Accumulate(int pending, int delta)
    {
        if (delta == 0) return pending;
        if (pending != 0 && Math.Sign(pending) != Math.Sign(delta)) return delta;

        // Saturating rather than wrapping. Thirty notches of backlog is already a
        // fault; an overflow that reverses the direction would be a worse one.
        var sum = (long)pending + delta;
        return (int)Math.Clamp(sum, int.MinValue / 2, int.MaxValue / 2);
    }

    /// <summary>
    /// How long a whole-notch glide leaves between notches. Longer than the fine
    /// tick on purpose: three notches 12 ms apart is not a glide, it is the same
    /// burst with extra syscalls.
    /// </summary>
    internal const int DefaultNotchGapMs = 30;

    /// <summary>
    /// One tick of a glide that pays in whole notches.
    ///
    /// <para><b>Why this mode exists, and why it is the one that ships on.</b> A
    /// glide made of fractions of a notch is the real thing, and it is only safe
    /// in applications that <em>measure</em> the wheel. A great many measure
    /// nothing: WPF's own ScrollViewer calls MouseWheelUp or MouseWheelDown once
    /// per event and never looks at the delta at all, so one notch broken into
    /// thirteen fragments scrolls thirteen notches. That was measured in this
    /// module's own harness — 624 pixels where a whole notch moved 48 — and it is
    /// not a bug that can be fixed from outside the application.</para>
    ///
    /// <para>So the default glide pays in whole notches. One notch goes out as one
    /// notch, immediately, exactly as if nothing were installed; several notches
    /// at once are spread over time instead of arriving in a burst. Every
    /// application sees the same number of wheel events it would have seen, so
    /// none of them can be made to scroll further than they were asked to.</para>
    /// </summary>
    internal static int NotchStep(int pending)
    {
        if (pending == 0) return 0;

        var magnitude = Math.Abs((long)pending);
        var step = magnitude >= WheelNotch ? WheelNotch : magnitude;
        return pending < 0 ? (int)-step : (int)step;
    }

    /// <summary>Keeps a tick interval inside what the drain was measured at.</summary>
    internal static int ClampTick(int tickMs) => Math.Clamp(tickMs, MinTickMs, MaxTickMs);

    /// <summary>Keeps a drain share inside what cannot stall or overshoot.</summary>
    internal static int ClampDrain(int percent) => Math.Clamp(percent, MinDrainPercent, MaxDrainPercent);
}
