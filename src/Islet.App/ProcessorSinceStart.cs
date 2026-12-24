// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.App;

/// <summary>
/// How busy the processor has been since Windows started.
///
/// The load right now is a rate, and there is none until a second reading has been taken.
/// This one Windows has been adding up all along, so Home has a true figure to show in its
/// first frame, and afterwards a line to compare the last minute with.
/// </summary>
internal static partial class ProcessorSinceStart
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    /// <summary>A percentage, or null when Windows would not say.</summary>
    internal static double? Percent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;

        // Kernel time has the idle time in it already.
        var all = kernel + user;
        return all <= 0 ? null : Math.Clamp((all - idle) * 100.0 / all, 0, 100);
    }
}
