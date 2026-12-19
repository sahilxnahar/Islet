// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Graphics.Capture;

namespace Islet.Modules.Watch;

/// <summary>
/// The one question that has to be answered before any of the capture code may be
/// touched: can this machine do it at all.
///
/// It lives in its own type, outside <see cref="CaptureDevice"/>, because everything
/// else in the capture path is marked as needing Windows 10 2004 and this is the
/// check that establishes that. A gate cannot be behind the gate it opens.
///
/// The guard attribute is what lets the platform analyser see that. Without it, every
/// call into the capture classes is a build error even when it is plainly guarded,
/// and the usual way out — switching the warning off — would also switch off the
/// check that catches a genuinely unguarded call on Windows 10.
/// </summary>
internal static class Capture
{
    /// <summary>
    /// Whether Windows.Graphics.Capture is present and willing.
    ///
    /// Two separate things can say no. The build can be older than Windows 10 2004,
    /// which is where the free-threaded frame pool arrived. And the capture service
    /// itself can decline on a machine where it is present: some remote sessions and
    /// some managed configurations turn it off, and IsSupported is how it says so.
    ///
    /// Read once. Neither answer changes while the app is running, and the WinRT call
    /// behind it is not free.
    /// </summary>
    [SupportedOSPlatformGuard("windows10.0.19041.0")]
    public static bool IsSupported { get; } = Ask();

    private static bool Ask()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return false;

        try
        {
            return GraphicsCaptureSession.IsSupported();
        }
        catch (Exception ex) when (ex is COMException or TypeLoadException or NotSupportedException)
        {
            return false;
        }
    }
}
