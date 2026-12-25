// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Modules.Usage;

namespace Islet.Modules.FocusGuard;

/// <summary>The programs with a window at this moment, for choosing from. Asked when somebody opens the list.</summary>
internal static partial class OpenApps
{
    internal static IReadOnlyList<ProgramId> Now()
    {
        var found = new List<ProgramId>();
        using var desk = new WindowsDesk();
        WindowProc each = (window, extra) =>
        {
            if (IsProgram(window) && desk.Of(window, out _) is { } program) found.Add(program);
            return true;
        };
        EnumWindows(Marshal.GetFunctionPointerForDelegate(each), IntPtr.Zero);
        GC.KeepAlive(each);
        return Listed(found);
    }

    /// <summary>Once each, in order, and nothing that could not be chosen.</summary>
    internal static IReadOnlyList<ProgramId> Listed(IEnumerable<ProgramId> programs) =>
        [.. programs.Where(static p => !Surfaces.IsOffLimits(p.Key)).DistinctBy(static p => p.Key).OrderBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Roughly what the taskbar has a button for.</summary>
    private static bool IsProgram(IntPtr window)
    {
        const uint owner = 4;
        const int cloaked = 14;
        return IsWindowVisible(window) && GetWindow(window, owner) == IntPtr.Zero && WindowsGuardWorld.CanBeSmall(window) &&
               (DwmGetWindowAttribute(window, cloaked, out var hidden, sizeof(int)) != 0 || hidden == 0);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool WindowProc(IntPtr window, IntPtr extra);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(IntPtr each, IntPtr extra);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindow(IntPtr window, uint which);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
