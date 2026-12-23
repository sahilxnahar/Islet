// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;

namespace Islet.Core;

/// <summary>
/// A rectangle in physical pixels on the virtual desktop. Deliberately not
/// <c>System.Windows.Rect</c>: Islet.Core has no <c>UseWPF</c>, and it is worth
/// keeping it that way for a type with four integers in it.
///
/// Coordinates are virtual-screen coordinates, so a monitor to the left of the
/// primary one has a negative <see cref="Left"/>. Nothing here is in
/// device-independent units — the callers convert, because the right divisor
/// depends on which monitor the window is on.
/// </summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;

    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;

    /// <summary>Whether this rectangle fits entirely inside <paramref name="outer"/>.</summary>
    public bool FitsInside(ScreenRect outer) =>
        Left >= outer.Left && Top >= outer.Top && Right <= outer.Right && Bottom <= outer.Bottom;
}

/// <summary>One monitor, as Windows currently sees it.</summary>
public sealed class ScreenInfo
{
    /// <summary>
    /// A name for this monitor that survives unplugging it and plugging it back in.
    ///
    /// This is the device interface path of the monitor itself — something like
    /// <c>\\?\DISPLAY#GSM5B09#5&amp;1d2b3c4&amp;0&amp;UID4353#{e6f07b5f-…}</c> — which
    /// encodes the monitor's hardware id and the output it is connected to. The
    /// obvious alternatives are both wrong for a saved setting:
    /// <c>\\.\DISPLAY1</c> is a slot number that other monitors can inherit, and the
    /// HMONITOR handle is good only until the display configuration changes.
    ///
    /// It is not magic. Moving the same monitor to a different port, or putting a
    /// different dock in between, changes the UID and so changes this id; the
    /// setting then falls back to the primary monitor rather than following it.
    /// Falling back is handled; silently landing on the wrong screen would not be.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>The GDI device name, <c>\\.\DISPLAY1</c>. Not stable; for display only.</summary>
    public required string DeviceName { get; init; }

    /// <summary>1-based, in <see cref="DeviceName"/> order. Usually, not always, the
    /// number Windows' own Display settings page puts on the monitor.</summary>
    public required int Number { get; init; }

    /// <summary>The whole monitor, in physical pixels.</summary>
    public required ScreenRect Bounds { get; init; }

    /// <summary>What is left after the taskbar and any appbars — Islet's menu bar included.</summary>
    public required ScreenRect WorkArea { get; init; }

    public required bool IsPrimary { get; init; }

    /// <summary>Effective scale factor: 1.0 at 96 dpi, 1.5 at 150%.</summary>
    public required double Scale { get; init; }

    /// <summary>The HMONITOR. Valid only until the display configuration changes, so it
    /// is never stored — it is here to compare against <c>MonitorFromWindow</c>.</summary>
    public IntPtr Handle { get; init; }

    /// <summary>What to call this monitor in a list someone has to choose from.</summary>
    public string Label
    {
        get
        {
            var culture = CultureInfo.CurrentCulture;
            var text = string.Create(culture, $"{Number} — {Bounds.Width}×{Bounds.Height}");

            // The scale matters when picking a screen for the island, and someone with
            // two monitors at different scales will want to know which is which.
            if (Math.Abs(Scale - 1.0) > 0.001)
                text += string.Create(culture, $" at {Scale * 100:0}%");

            if (IsPrimary) text += " (primary)";

            return text;
        }
    }
}

/// <summary>
/// One line in a "which monitor?" picker. <see cref="Id"/> is what goes in settings;
/// empty means "whichever monitor is primary", which is the default and is not the
/// same thing as pinning to the monitor that happens to be primary today.
/// </summary>
public sealed record DisplayChoice(string Id, string Label)
{
    /// <summary>False for the entry that stands in for a monitor the settings name
    /// but that is not plugged in at the moment.</summary>
    public bool IsAttached { get; init; } = true;

    /// <summary>
    /// The label, not the record's generated description. A ComboBox shows the item
    /// it has selected through its own template, and the paths that miss that
    /// template fall back to ToString — which for a record is its whole shape, field
    /// names and all, sitting in the box where the monitor's name should be.
    /// </summary>
    public override string ToString() => Label;
}

/// <summary>
/// Every monitor attached to the machine, over EnumDisplayMonitors.
///
/// Two things this exists to stop. The first is <c>SystemParameters.PrimaryScreen*</c>,
/// which is correct on a single-monitor machine and quietly wrong on every other one.
/// The second is storing a monitor by its slot number or its HMONITOR, either of which
/// points at a different screen after a dock is unplugged.
///
/// Nothing is cached. An enumeration is a few hundred microseconds and runs when a
/// window is placed or the displays change, which is rare; a cache would buy nothing
/// and would need invalidating on exactly the events that are hardest to get right.
/// </summary>
public static class Screens
{
    /// <summary>
    /// Every monitor, ordered by device name. Empty only if Windows refuses to
    /// enumerate, which callers should treat as "leave the window where it is".
    /// </summary>
    public static IReadOnlyList<ScreenInfo> All()
    {
        var handles = new List<IntPtr>(4);

        var callback = new NativeMethods.MonitorEnumProc((IntPtr monitor, IntPtr _, ref NativeMethods.Rect _, IntPtr _) =>
        {
            handles.Add(monitor);
            return true;
        });

        _ = NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);

        // A remote session or a locked workstation can enumerate nothing. The primary
        // monitor still answers MonitorFromPoint, and one screen beats none.
        if (handles.Count == 0)
        {
            var primary = NativeMethods.MonitorFromPoint(default, NativeMethods.MonitorDefaultToPrimary);
            if (primary != IntPtr.Zero) handles.Add(primary);
        }

        var found = new List<ScreenInfo>(handles.Count);

        foreach (var handle in handles)
        {
            if (Describe(handle) is { } screen) found.Add(screen);
        }

        // \\.\DISPLAY10 must not sort before \\.\DISPLAY2, so order by the number in
        // the name where there is one.
        found.Sort((a, b) =>
        {
            var order = SlotNumber(a.DeviceName).CompareTo(SlotNumber(b.DeviceName));
            return order != 0 ? order : string.CompareOrdinal(a.DeviceName, b.DeviceName);
        });

        var numbered = new List<ScreenInfo>(found.Count);
        for (var i = 0; i < found.Count; i++)
        {
            var screen = found[i];
            numbered.Add(new ScreenInfo
            {
                Id = screen.Id,
                DeviceName = screen.DeviceName,
                Number = i + 1,
                Bounds = screen.Bounds,
                WorkArea = screen.WorkArea,
                IsPrimary = screen.IsPrimary,
                Scale = screen.Scale,
                Handle = screen.Handle,
            });
        }

        return numbered;
    }

    public static ScreenInfo? Primary()
    {
        var all = All();

        foreach (var screen in all)
        {
            if (screen.IsPrimary) return screen;
        }

        return all.Count > 0 ? all[0] : null;
    }

    /// <summary>The monitor with this id, or null if it is not attached right now.</summary>
    public static ScreenInfo? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;

        foreach (var screen in All())
        {
            if (string.Equals(screen.Id, id, StringComparison.OrdinalIgnoreCase)) return screen;
        }

        return null;
    }

    /// <summary>
    /// What a saved <c>Display</c> setting means today: the monitor it names if that
    /// monitor is attached, otherwise the primary one.
    ///
    /// The caller must not write the answer back into the setting. The whole point of
    /// falling back rather than resetting is that the window returns to the monitor
    /// the user chose the moment it is plugged in again.
    /// </summary>
    public static ScreenInfo? Resolve(string? id) => Find(id) ?? Primary();

    /// <summary>
    /// What to offer in a monitor picker, given what is already saved.
    ///
    /// The last entry is the one that matters: if the saved monitor is not attached
    /// it still appears, marked, so that opening the settings page does not quietly
    /// turn a considered choice into "primary" the moment a dock is out.
    /// </summary>
    public static IReadOnlyList<DisplayChoice> Choices(string? saved)
    {
        var choices = new List<DisplayChoice> { new(string.Empty, "Primary display") };
        var sawSaved = string.IsNullOrEmpty(saved);

        foreach (var screen in All())
        {
            choices.Add(new DisplayChoice(screen.Id, screen.Label));

            if (!sawSaved && string.Equals(screen.Id, saved, StringComparison.OrdinalIgnoreCase))
                sawSaved = true;
        }

        if (!sawSaved && saved is not null)
            choices.Add(new DisplayChoice(saved, "The display you chose (not attached now)") { IsAttached = false });

        return choices;
    }

    /// <summary>The monitor the pointer is on, which is the one somebody is working at.</summary>
    public static ScreenInfo? FromCursor()
    {
        if (!NativeMethods.GetCursorPos(out var point)) return Primary();

        var handle = NativeMethods.MonitorFromPoint(point, NativeMethods.MonitorDefaultToNearest);
        return handle == IntPtr.Zero ? Primary() : Describe(handle);
    }

    /// <summary>Which monitor a window is on now, by the nearest-monitor rule.</summary>
    public static ScreenInfo? FromWindow(IntPtr window)
    {
        if (window == IntPtr.Zero) return null;

        var handle = NativeMethods.MonitorFromWindow(window, NativeMethods.MonitorDefaultToNearest);
        return handle == IntPtr.Zero ? null : Describe(handle);
    }

    /// <summary>
    /// Whether a window is already on a given monitor. Compares HMONITORs, which is
    /// safe because both sides are read within one call.
    /// </summary>
    public static bool WindowIsOn(IntPtr window, ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        if (window == IntPtr.Zero) return false;

        var handle = NativeMethods.MonitorFromWindow(window, NativeMethods.MonitorDefaultToNearest);
        return handle != IntPtr.Zero && handle == screen.Handle;
    }

    /// <summary>
    /// Drops a window onto a monitor, in physical pixels, without resizing it.
    ///
    /// This has to happen before any WPF Left/Top arithmetic, and that is the whole
    /// reason it exists. WPF converts Left and Top using the DPI of the monitor the
    /// window is on at that moment, so setting Left to a figure worked out for a 150%
    /// monitor while the window still sits on a 125% one lands it in the wrong place.
    /// Move first with Win32, let Windows send WM_DPICHANGED, then do the arithmetic
    /// with the scale the window has ended up with.
    /// </summary>
    public static bool MoveWindowTo(IntPtr window, ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        if (window == IntPtr.Zero) return false;

        const uint Flags = NativeMethods.SwpNosize | NativeMethods.SwpNozorder |
                           NativeMethods.SwpNoactivate | NativeMethods.SwpNoownerzorder;

        return NativeMethods.SetWindowPos(
            window, IntPtr.Zero, screen.WorkArea.Left, screen.WorkArea.Top, 0, 0, Flags);
    }

    /// <summary>
    /// The largest version of <paramref name="window"/> that fits inside
    /// <paramref name="work"/>: kept as it is where it already fits, shrunk and
    /// moved back on screen where it does not.
    ///
    /// This exists because a window's size is written once, in XAML, in
    /// device-independent units, by somebody looking at one screen. 1080×720 is a
    /// comfortable window on a 1920×1080 panel at 125% — the work area there is
    /// about 1536×784 — and it is taller than the entire work area on the same
    /// panel at 150%, where it is 1280×680. The window then opens with its bottom
    /// edge, and its resize grip, underneath the taskbar, and there is no gesture
    /// that recovers it other than knowing about Win+Up.
    ///
    /// Shrinking stops at <paramref name="minWidth"/> / <paramref name="minHeight"/>:
    /// a window squeezed past its own minimum is broken in a different way. On a
    /// screen too small even for that minimum the window keeps it and is pinned to
    /// the top-left of the work area, so the parts a person needs first are the
    /// parts that are on screen.
    ///
    /// Pure, and in physical pixels on both sides — which is what makes it testable
    /// against screen shapes this machine does not have.
    /// </summary>
    public static ScreenRect Fit(ScreenRect window, ScreenRect work, int minWidth = 0, int minHeight = 0)
    {
        if (work.Width <= 0 || work.Height <= 0) return window;

        var width = Math.Min(window.Width, work.Width);
        var height = Math.Min(window.Height, work.Height);

        // A minimum larger than the work area wins over the work area: a 440-wide
        // dialog clipped to 300 is not a narrower dialog, it is an unusable one.
        if (width < minWidth) width = minWidth;
        if (height < minHeight) height = minHeight;

        var left = window.Left;
        var top = window.Top;

        // The far edge is pulled back first and the near edge second, so a window
        // that is wider than the work area ends up flush with the left of it rather
        // than flush with the right.
        if (left + width > work.Right) left = work.Right - width;
        if (top + height > work.Bottom) top = work.Bottom - height;
        if (left < work.Left) left = work.Left;
        if (top < work.Top) top = work.Top;

        return new ScreenRect(left, top, left + width, top + height);
    }

    /// <summary>
    /// Applies <see cref="Fit"/> to a live window, against the work area of the
    /// monitor it is on. Returns false when nothing needed changing, which is the
    /// usual answer on a roomy screen.
    ///
    /// Win32 rather than WPF's <c>Left</c>/<c>Width</c> for the same reason
    /// <see cref="MoveWindowTo"/> is: these are physical pixels, and WPF would
    /// convert them using the DPI of whichever monitor the window happens to be on.
    /// The minimums are given in device-independent units because that is how a WPF
    /// window states them, and they are scaled here by the monitor being fitted to.
    /// </summary>
    public static bool FitToWorkArea(IntPtr window, double minWidthDiu = 0, double minHeightDiu = 0)
    {
        if (window == IntPtr.Zero) return false;
        if (!NativeMethods.GetWindowRect(window, out var raw)) return false;

        var screen = FromWindow(window);
        if (screen is null) return false;

        var current = ToRect(raw);
        var wanted = Fit(
            current,
            screen.WorkArea,
            (int)Math.Round(minWidthDiu * screen.Scale),
            (int)Math.Round(minHeightDiu * screen.Scale));

        if (wanted == current) return false;

        const uint Flags = NativeMethods.SwpNozorder | NativeMethods.SwpNoactivate |
                           NativeMethods.SwpNoownerzorder;

        Log.Write($"Window {current.Width}×{current.Height} did not fit a " +
                  $"{screen.WorkArea.Width}×{screen.WorkArea.Height} work area; " +
                  $"fitted to {wanted.Width}×{wanted.Height}");

        return NativeMethods.SetWindowPos(
            window, IntPtr.Zero, wanted.Left, wanted.Top, wanted.Width, wanted.Height, Flags);
    }

    // ------------------------------------------------------------------

    private static ScreenInfo? Describe(IntPtr handle)
    {
        var info = new NativeMethods.MonitorInfoEx
        {
            cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
        };

        if (!NativeMethods.GetMonitorInfo(handle, ref info)) return null;

        var bounds = ToRect(info.rcMonitor);
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;

        var work = ToRect(info.rcWork);
        if (work.Width <= 0 || work.Height <= 0) work = bounds;

        var device = info.szDevice ?? string.Empty;

        return new ScreenInfo
        {
            Id = StableId(device),
            DeviceName = device,
            Number = SlotNumber(device),
            Bounds = bounds,
            WorkArea = work,
            IsPrimary = (info.dwFlags & NativeMethods.MonitorinfofPrimary) != 0,
            Scale = ScaleOf(handle),
            Handle = handle,
        };
    }

    /// <summary>
    /// The monitor's own device interface path, via the display device behind the
    /// adapter slot. Falls back to the slot name, which is better than nothing and no
    /// worse than what a single-monitor machine would have had anyway.
    /// </summary>
    private static string StableId(string deviceName)
    {
        if (string.IsNullOrEmpty(deviceName)) return string.Empty;

        var device = new NativeMethods.DisplayDevice
        {
            cb = Marshal.SizeOf<NativeMethods.DisplayDevice>(),
        };

        if (NativeMethods.EnumDisplayDevices(deviceName, 0, ref device,
                NativeMethods.EddGetDeviceInterfaceName) &&
            !string.IsNullOrEmpty(device.DeviceID))
        {
            return device.DeviceID;
        }

        return deviceName;
    }

    private static double ScaleOf(IntPtr handle)
    {
        // Shcore has been there since 8.1 and Islet's floor is 1809, but a failure
        // here must not take a window placement with it.
        if (NativeMethods.GetDpiForMonitor(handle, NativeMethods.MdtEffectiveDpi,
                out var dpiX, out _) == 0 && dpiX > 0)
        {
            return dpiX / 96.0;
        }

        return 1.0;
    }

    private static ScreenRect ToRect(NativeMethods.Rect rect) =>
        new(rect.left, rect.top, rect.right, rect.bottom);

    /// <summary>The number out of <c>\\.\DISPLAY3</c>, or a large number so that an
    /// unparseable name sorts last rather than colliding with slot zero.</summary>
    private static int SlotNumber(string deviceName)
    {
        if (string.IsNullOrEmpty(deviceName)) return int.MaxValue;

        var digits = 0;
        var index = deviceName.Length;

        while (index > 0 && char.IsAsciiDigit(deviceName[index - 1]))
        {
            index--;
            digits++;
        }

        return digits > 0 &&
               int.TryParse(deviceName.AsSpan(index), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out var number)
            ? number
            : int.MaxValue;
    }

    // ------------------------------------------------------------------

    private static class NativeMethods
    {
        internal const int MonitorinfofPrimary = 0x00000001;
        internal const uint MonitorDefaultToPrimary = 0x00000001;
        internal const uint MonitorDefaultToNearest = 0x00000002;
        internal const uint EddGetDeviceInterfaceName = 0x00000001;
        internal const int MdtEffectiveDpi = 0;

        internal const uint SwpNosize = 0x0001;
        internal const uint SwpNozorder = 0x0004;
        internal const uint SwpNoactivate = 0x0010;
        internal const uint SwpNoownerzorder = 0x0200;

        internal delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct MonitorInfoEx
        {
            public int cbSize;
            public Rect rcMonitor;
            public Rect rcWork;
            public int dwFlags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DisplayDevice
        {
            public int cb;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;

            public int StateFlags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumDisplayMonitors(
            IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

        [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumDisplayDevices(
            string? device, uint index, ref DisplayDevice info, uint flags);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(Point point, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out Point point);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr window, out Rect rect);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(
            IntPtr window, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("shcore.dll")]
        internal static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    }
}
