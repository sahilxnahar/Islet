// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Core;

/// <summary>
/// Makes a window's title bar dark to match a dark window.
///
/// WPF draws the client area and Windows draws the frame, so a dark app with a
/// light title bar is the default outcome and looks like a mistake. DWM exposes the
/// switch, but only from Windows 10 20H1 — hence the build check rather than a
/// blind call. On anything older this does nothing and the window still works.
/// </summary>
public static partial class DarkTitleBar
{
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

        var enabled = 1;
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
