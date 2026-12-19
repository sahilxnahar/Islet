// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Display;

/// <summary>How a given screen's brightness can be reached, if at all.</summary>
public enum BrightnessKind
{
    /// <summary>Nothing answered. Software dimming is the only option left.</summary>
    None = 0,

    /// <summary>The built-in panel, over WMI. Laptops only, and only one of them.</summary>
    Internal = 1,

    /// <summary>An external monitor over DDC/CI — the same wire its own buttons use.</summary>
    External = 2,
}

/// <summary>What one screen can do, and where it is now.</summary>
public sealed record BrightnessTarget(string ScreenId, BrightnessKind Kind, int Minimum, int Maximum)
{
    public bool IsAdjustable => Kind != BrightnessKind.None;
}

/// <summary>
/// Per-display brightness, which Windows itself cannot do: its brightness slider
/// moves the built-in panel and nothing else, so an external monitor can only be
/// changed with the buttons under its bezel.
///
/// Three routes, in order of how honest they are:
///
/// 1. The built-in panel over WMI (<c>WmiMonitorBrightnessMethods</c>). Real
///    backlight control, no administrator rights.
/// 2. An external monitor over DDC/CI, the I2C channel behind the video cable, via
///    dxva2. This is what the monitor's own buttons drive, so it changes the panel
///    rather than the picture. Many monitors ship with DDC/CI switched off in their
///    menu, and some simply lie, so every call here is allowed to fail.
/// 3. Software dimming — a black layer over the screen. It does not touch the
///    backlight, so it saves no power and cannot help a screen that is too bright
///    in a dark room as well as the first two. It is the only thing that works on a
///    desktop monitor with DDC/CI disabled, and the only way below a panel's own
///    minimum. <see cref="DimOverlay"/> owns that, not this.
///
/// Nothing here needs administrator rights.
/// </summary>
public static partial class Brightness
{
    // ---- DDC/CI, for external monitors ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr Handle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
    }

    [LibraryImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count,
        [Out] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitors(uint count, [In] PhysicalMonitor[] monitors);

    [LibraryImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorBrightness(IntPtr physical, out uint minimum, out uint current, out uint maximum);

    [LibraryImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetMonitorBrightness(IntPtr physical, uint value);

    /// <summary>
    /// Runs <paramref name="work"/> against the physical monitors behind a screen,
    /// and always hands them back. Leaking these handles leaks a kernel object per
    /// call, and a brightness slider calls this on every drag.
    /// </summary>
    private static T WithPhysical<T>(IntPtr hMonitor, Func<PhysicalMonitor[], T> work, T fallback)
    {
        if (hMonitor == IntPtr.Zero) return fallback;
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out var count) || count == 0) return fallback;

        var monitors = new PhysicalMonitor[count];
        if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors)) return fallback;

        try
        {
            return work(monitors);
        }
        catch (SEHException)
        {
            // A monitor that claims DDC/CI and then misbehaves can fault inside the
            // driver. One bad screen must not take the app with it.
            return fallback;
        }
        finally
        {
            DestroyPhysicalMonitors(count, monitors);
        }
    }

    // ---- what a screen can do ----

    /// <summary>
    /// Works out how a screen's brightness can be reached. Deliberately not cached:
    /// a monitor can be unplugged, and DDC/CI can be switched on in its menu while
    /// Islet is running.
    /// </summary>
    public static BrightnessTarget Describe(ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        // The built-in panel first. WMI exposes exactly one, and it belongs to the
        // laptop's own screen, so only the primary display is a candidate.
        if (screen.IsPrimary && InternalPanel.IsPresent)
        {
            return new BrightnessTarget(screen.Id, BrightnessKind.Internal, 0, 100);
        }

        return WithPhysical(screen.Handle, monitors =>
        {
            if (!GetMonitorBrightness(monitors[0].Handle, out var min, out _, out var max))
                return new BrightnessTarget(screen.Id, BrightnessKind.None, 0, 100);

            return new BrightnessTarget(screen.Id, BrightnessKind.External, (int)min, (int)max);
        },
        new BrightnessTarget(screen.Id, BrightnessKind.None, 0, 100));
    }

    /// <summary>
    /// Turns a percentage into a value in one monitor.s own range.
    ///
    /// A monitor.s range is rarely 0..100 — 0..54 and 20..100 are both real — so a
    /// percentage passed through unscaled would be wrong on most of them, and
    /// silently so, because the monitor clamps it and reports success. Pulled out
    /// of Write so it can be checked without a second monitor to plug in.
    /// </summary>
    internal static uint ScaleToRange(int percent, int minimum, int maximum)
    {
        percent = Math.Clamp(percent, 0, 100);
        if (maximum <= minimum) return (uint)Math.Max(minimum, 0);

        var span = maximum - minimum;
        var scaled = minimum + (int)Math.Round(span * (percent / 100.0));

        // A cast of a negative int to uint wraps to about four billion, which the
        // monitor would clamp or ignore. DDC/CI hands back unsigned values, so a
        // negative floor means the monitor reported something absurd that overflowed
        // the cast to int — floor it here rather than pass the wrapped value on.
        return (uint)Math.Max(scaled, 0);
    }

    /// <summary>Where a screen.s brightness is now, or null when it cannot say.</summary>
    public static int? Read(ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        var target = Describe(screen);
        return target.Kind switch
        {
            BrightnessKind.Internal => InternalPanel.Read(),
            BrightnessKind.External => WithPhysical(screen.Handle, monitors =>
                GetMonitorBrightness(monitors[0].Handle, out _, out var current, out _)
                    ? (int?)current
                    : null,
                null),
            _ => null,
        };
    }

    /// <summary>
    /// Sets a screen's brightness, as a percentage of its own range. Returns false
    /// when the screen cannot do it — the caller then falls back to dimming.
    /// </summary>
    public static bool Write(ScreenInfo screen, int percent)
    {
        ArgumentNullException.ThrowIfNull(screen);

        var target = Describe(screen);
        percent = Math.Clamp(percent, 0, 100);

        switch (target.Kind)
        {
            case BrightnessKind.Internal:
                return InternalPanel.Write(percent);

            case BrightnessKind.External:
                var value = ScaleToRange(percent, target.Minimum, target.Maximum);
                return WithPhysical(screen.Handle,
                    monitors => SetMonitorBrightness(monitors[0].Handle, value), false);

            default:
                return false;
        }
    }
}
