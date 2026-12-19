// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>
/// Feature detection by Windows build number.
///
/// This exists because the suite is meant to run on older machines, and the pretty
/// parts of Windows 11 simply are not there on Windows 10. Calling DwmSetWindowAttribute
/// for rounded corners on Windows 10 does not crash — it quietly does nothing, or
/// returns an error nobody checks — so every such call is gated here and the UI falls
/// back to something that still looks deliberate rather than broken.
///
/// Microsoft's own .NET 10 support list names only Windows 11 and the Enterprise/IoT
/// builds of Windows 10, because consumer Windows 10 left support in October 2025.
/// The runtime nevertheless runs on 22H2, so the floor below is what the code actually
/// needs, not what the support matrix prefers.
/// </summary>
public static class WindowsVersion
{
    public static Version Current { get; } = Environment.OSVersion.Version;

    public static int Build => Current.Build;

    /// <summary>Windows 10 1809. Below this, do not bother.</summary>
    public const int Win10V1809 = 17763;

    /// <summary>Windows 10 22H2, the last consumer release.</summary>
    public const int Win10V22H2 = 19045;

    /// <summary>Windows 11 21H2, the first Windows 11.</summary>
    public const int Win11 = 22000;

    /// <summary>Windows 11 22H2, where Mica and the rounded-corner attribute became reliable.</summary>
    public const int Win11V22H2 = 22621;

    public static bool IsWin11 => Build >= Win11;

    /// <summary>DWMWA_WINDOW_CORNER_PREFERENCE and DWMWA_SYSTEMBACKDROP_TYPE.</summary>
    public static bool SupportsRoundedCorners => Build >= Win11;

    /// <summary>Mica and acrylic backdrops through DWM.</summary>
    public static bool SupportsSystemBackdrop => Build >= Win11V22H2;

    /// <summary>Below this the suite refuses to start rather than misbehave.</summary>
    public static bool IsSupported => Build >= Win10V1809;

    public static string Describe()
    {
        var name = Build switch
        {
            >= 26100 => "Windows 11 24H2 or newer",
            >= Win11V22H2 => "Windows 11 22H2/23H2",
            >= Win11 => "Windows 11 21H2",
            >= Win10V22H2 => "Windows 10 22H2",
            >= Win10V1809 => "Windows 10 (1809 or newer)",
            _ => "an unsupported Windows version",
        };
        return $"{name} (build {Build})";
    }
}
