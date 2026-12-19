// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Core;

/// <summary>
/// Makes a window's title bar match the palette the app is drawing with.
///
/// WPF draws the client area and Windows draws the frame, so a dark app with a
/// light title bar is the default outcome and looks like a mistake. DWM exposes the
/// switch, but only from Windows 10 20H1 — hence the build check rather than a
/// blind call. On anything older this does nothing and the window still works.
///
/// The frame has to be told both ways round. Forcing it dark was right while Islet
/// was only ever dark; once the app can be light on a dark desktop, or dark on a
/// light one, a one-way call leaves a black bar over a white window. <see cref="Dark"/>
/// is what the app is currently painting — the appearance setting resolved, not what
/// Windows is set to — and it defaults to dark so a caller that never sets it keeps
/// the old behaviour.
/// </summary>
public static partial class DarkTitleBar
{
    /// <summary>
    /// Which way the frame should be drawn. Set by the app when it swaps palettes;
    /// read by every <see cref="Apply"/> after that.
    /// </summary>
    public static bool Dark { get; set; } = true;

    private const int DwmwaUseImmersiveDarkMode = 20;

    /// <summary>The attribute had a different number before 20H1. Both are tried.</summary>
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;

    private const int Windows10_20H1 = 18985;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute,
        ref int value, int size);

    public static void Apply(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        if (WindowsVersion.Build < WindowsVersion.Win10V1809) return;

        var enabled = Dark ? 1 : 0;
        var attribute = WindowsVersion.Build >= Windows10_20H1
            ? DwmwaUseImmersiveDarkMode
            : DwmwaUseImmersiveDarkModeBefore20H1;

        var result = DwmSetWindowAttribute(handle, attribute, ref enabled, sizeof(int));

        // A non-zero HRESULT here is not worth bothering the user about: the window
        // is perfectly usable with a light title bar.
        if (result != 0) Log.Write($"Dark title bar unavailable (0x{result:X8})");
    }

    /// <summary>
    /// Rounded corners, Windows 11 only. 2 is DWMWCP_ROUND.
    /// </summary>
    public static void ApplyRoundedCorners(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !WindowsVersion.SupportsRoundedCorners) return;

        const int DwmwaWindowCornerPreference = 33;
        var round = 2;
        DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref round, sizeof(int));
    }
}
