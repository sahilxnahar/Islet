// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>What Windows had before Islet touched it.</summary>
/// <param name="Captured">False when nothing has been read yet, so nothing is owed back.</param>
/// <param name="Threshold1">SPI_GETMOUSE[0].</param>
/// <param name="Threshold2">SPI_GETMOUSE[1].</param>
/// <param name="Acceleration">SPI_GETMOUSE[2]. Zero means pointer precision is already off.</param>
/// <param name="WindowTracking">SPI_GETACTIVEWINDOWTRACKING, as a BOOL.</param>
/// <param name="TrackZOrder">SPI_GETACTIVEWNDTRKZORDER, as a BOOL.</param>
/// <param name="TrackTimeoutMs">SPI_GETACTIVEWNDTRKTIMEOUT.</param>
internal readonly record struct PointerSnapshot(
    bool Captured,
    int Threshold1,
    int Threshold2,
    int Acceleration,
    int WindowTracking,
    int TrackZOrder,
    int TrackTimeoutMs);

/// <summary>
/// The two pointer behaviours that are a system setting rather than a stream of
/// events: acceleration, and focus following the pointer.
///
/// <para><b>Why a setting and not a hook.</b> "Enhance pointer precision" is
/// applied inside the kernel's mouse stack, before any hook sees anything; a
/// WH_MOUSE_LL callback is handed a delta that has already been scaled and cannot
/// recover what it was. Tools that claim to fight acceleration per event are
/// guessing at the curve and re-applying its inverse, which is wrong in the small
/// movements that matter most. The honest fix is the one Windows already has:
/// <c>SPI_SETMOUSE</c> with the acceleration field at zero, which is exactly what
/// the checkbox in Settings does. Focus-follows-mouse is the same story —
/// <c>SPI_SETACTIVEWINDOWTRACKING</c> is a documented, supported parameter that
/// Windows simply does not expose in its own interface.</para>
///
/// <para><b>Putting it back.</b> A module that changes a machine-wide setting owes
/// it back, and this one is read before it is written so there is something to put
/// back. Two things make that reliable rather than hopeful.</para>
///
/// <list type="number">
/// <item><b>Nothing is written to the user profile.</b> Every call uses
/// <c>SPIF_SENDCHANGE</c> and not <c>SPIF_UPDATEINIFILE</c>, so the change lives in
/// the running session only. If Islet is killed outright — no <c>Stop</c>, no
/// finally — the setting is back at the next sign-in without anybody doing
/// anything. This is the whole reason the flag is left out, and it is worth more
/// than persistence would have been.</item>
/// <item><b>The snapshot is written to Islet's settings file.</b> So a crash
/// inside one session can still be undone by starting the module again, which
/// finds a snapshot it never restored and puts it back before doing anything
/// else.</item>
/// </list>
/// </summary>
internal sealed class PointerSystemSettings
{
    /// <summary>
    /// How long the pointer must rest on a window before it takes focus. Zero is
    /// instant, which is how X11 does it and how it feels wrong on Windows: every
    /// pass of the pointer across a window on the way to somewhere else steals
    /// focus, and a dialog that opens under a resting pointer takes it straight
    /// back. A delay is the difference between the feature and a fault.
    /// </summary>
    internal const int MinTrackingDelayMs = 0;

    internal const int MaxTrackingDelayMs = 2000;

    internal const int DefaultTrackingDelayMs = 200;

    private const uint Flags = NativeMethods.SpifSendchange;

    private PointerSnapshot _original;

    /// <summary>What was there before, if anything has been read yet.</summary>
    internal PointerSnapshot Original => _original;

    /// <summary>True once something has actually been changed on the machine.</summary>
    internal bool HasChanges { get; private set; }

    /// <summary>The last Win32 complaint, for the settings page.</summary>
    internal string? Failure { get; private set; }

    /// <summary>
    /// Reads the current state. Does nothing if a snapshot is already held: the
    /// point of a snapshot is that it is of the machine as Islet found it, and
    /// re-reading after a change would capture Islet's own handiwork as the thing
    /// to restore.
    /// </summary>
    internal PointerSnapshot Capture()
    {
        if (_original.Captured) return _original;

        var mouse = new int[3];
        if (!NativeMethods.SystemParametersInfoMouse(NativeMethods.SpiGetmouse, 0, mouse, 0))
        {
            Failure = "SPI_GETMOUSE failed";
            return _original;
        }

        NativeMethods.SystemParametersInfoGet(NativeMethods.SpiGetactivewindowtracking, 0,
            out var tracking, 0);
        NativeMethods.SystemParametersInfoGet(NativeMethods.SpiGetactivewndtrkzorder, 0,
            out var zorder, 0);
        NativeMethods.SystemParametersInfoGet(NativeMethods.SpiGetactivewndtrktimeout, 0,
            out var timeout, 0);

        _original = new PointerSnapshot(true, mouse[0], mouse[1], mouse[2], tracking, zorder, timeout);
        return _original;
    }

    /// <summary>
    /// Adopts a snapshot read in an earlier run and never put back — the settings
    /// file's copy, after a crash. Refused once a snapshot of this run exists,
    /// which would be the newer truth.
    /// </summary>
    internal void AdoptSnapshot(PointerSnapshot snapshot)
    {
        if (_original.Captured || !snapshot.Captured) return;
        _original = snapshot;
        HasChanges = true;
    }

    /// <summary>
    /// Switches "Enhance pointer precision" off, or back to what it was. The two
    /// thresholds go with it: Windows writes all three together and leaving a
    /// threshold behind with the acceleration off is a state its own interface
    /// cannot produce.
    /// </summary>
    internal bool SetAcceleration(bool enabled)
    {
        Capture();
        if (!_original.Captured) return false;

        var value = enabled
            ? new[] { _original.Threshold1, _original.Threshold2, _original.Acceleration }
            : new[] { 0, 0, 0 };

        if (!NativeMethods.SystemParametersInfoMouse(NativeMethods.SpiSetmouse, 0, value, Flags))
        {
            Failure = "SPI_SETMOUSE was refused";
            return false;
        }

        HasChanges = true;
        Failure = null;
        return true;
    }

    /// <summary>
    /// Focus follows the pointer, with the rest-before-raise delay exposed because
    /// it is the setting that decides whether this is usable.
    /// </summary>
    /// <param name="enabled">Whether the window under the pointer takes focus.</param>
    /// <param name="delayMs">How long the pointer must rest first.</param>
    /// <param name="raise">Whether that window also comes to the front.</param>
    internal bool SetFocusFollowsMouse(bool enabled, int delayMs, bool raise)
    {
        Capture();
        if (!_original.Captured) return false;

        var timeout = enabled
            ? Math.Clamp(delayMs, MinTrackingDelayMs, MaxTrackingDelayMs)
            : _original.TrackTimeoutMs;

        // The timeout first. Setting tracking on while the old timeout is still in
        // force gives whatever the machine had — usually zero — for however long it
        // takes the next call to land, and zero is the setting that feels broken.
        if (!NativeMethods.SystemParametersInfoSet(NativeMethods.SpiSetactivewndtrktimeout, 0,
                new IntPtr(timeout), Flags))
        {
            Failure = "SPI_SETACTIVEWNDTRKTIMEOUT was refused";
            return false;
        }

        var zorder = enabled ? (raise ? 1 : 0) : _original.TrackZOrder;
        NativeMethods.SystemParametersInfoSet(NativeMethods.SpiSetactivewndtrkzorder, 0,
            new IntPtr(zorder), Flags);

        var tracking = enabled ? 1 : _original.WindowTracking;
        if (!NativeMethods.SystemParametersInfoSet(NativeMethods.SpiSetactivewindowtracking, 0,
                new IntPtr(tracking), Flags))
        {
            Failure = "SPI_SETACTIVEWINDOWTRACKING was refused";
            return false;
        }

        HasChanges = true;
        Failure = null;
        return true;
    }

    /// <summary>
    /// Puts everything back. Called from the module's <c>Stop</c>, and safe to call
    /// when nothing was ever changed — which is the usual case, since every one of
    /// these features ships off.
    /// </summary>
    internal void Restore()
    {
        if (!_original.Captured || !HasChanges) return;

        var mouse = new[] { _original.Threshold1, _original.Threshold2, _original.Acceleration };
        NativeMethods.SystemParametersInfoMouse(NativeMethods.SpiSetmouse, 0, mouse, Flags);

        NativeMethods.SystemParametersInfoSet(NativeMethods.SpiSetactivewndtrktimeout, 0,
            new IntPtr(_original.TrackTimeoutMs), Flags);
        NativeMethods.SystemParametersInfoSet(NativeMethods.SpiSetactivewndtrkzorder, 0,
            new IntPtr(_original.TrackZOrder), Flags);
        NativeMethods.SystemParametersInfoSet(NativeMethods.SpiSetactivewindowtracking, 0,
            new IntPtr(_original.WindowTracking), Flags);

        HasChanges = false;
        Log.Write("input: pointer settings put back as they were");
    }

    /// <summary>
    /// Reads the machine back, for the checks and the settings page. Unlike
    /// <see cref="Capture"/> this never stores anything.
    /// </summary>
    internal static PointerSnapshot ReadLive()
    {
        var mouse = new int[3];
        if (!NativeMethods.SystemParametersInfoMouse(NativeMethods.SpiGetmouse, 0, mouse, 0))
            return default;

        NativeMethods.SystemParametersInfoGet(NativeMethods.SpiGetactivewindowtracking, 0,
            out var tracking, 0);
        NativeMethods.SystemParametersInfoGet(NativeMethods.SpiGetactivewndtrkzorder, 0,
            out var zorder, 0);
        NativeMethods.SystemParametersInfoGet(NativeMethods.SpiGetactivewndtrktimeout, 0,
            out var timeout, 0);

        return new PointerSnapshot(true, mouse[0], mouse[1], mouse[2], tracking, zorder, timeout);
    }

    /// <summary>Keeps a delay inside what Windows will accept and a person can live with.</summary>
    internal static int ClampDelay(int delayMs) =>
        Math.Clamp(delayMs, MinTrackingDelayMs, MaxTrackingDelayMs);
}
