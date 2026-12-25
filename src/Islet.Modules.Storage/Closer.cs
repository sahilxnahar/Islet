// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;

namespace Islet.Modules.Storage;

/// <summary>
/// Asking a program to close, the way the X on its windows does.
///
/// It is a request: the program may ask about unsaved work, say no, or go on without a window.
/// There is nothing here that ends a process, on purpose.
/// </summary>
internal static class Closer
{
    // Not translated: names of files.
    private static readonly HashSet<string> OfTheScreen = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "dwm.exe", "ApplicationFrameHost.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe", "TextInputHost.exe", "ShellHost.exe", "LockApp.exe",
    };

    /// <summary>Why this one cannot be asked, or null.</summary>
    internal static string? WhyNot(ProgramUse program, int windows) =>
        program.Ids.Contains(Environment.ProcessId) ? Tr("This is Islet itself.")

        // Its windows include the desktop and the task bar.
        : program.Path is { } path && OfTheScreen.Contains(Path.GetFileName(path)) ? Tr("This is part of what Windows shows on the screen, so it is not asked to close.")
        : windows == 0 ? Tr("It has no window to close. It works in the background, or its icon is beside the clock.")
        : null;

    internal static (bool Asked, string Said) Ask(ProgramUse program, Func<IReadOnlyList<ProcessRow>> now)
    {
        // The numbers are from the last look, and Windows uses the number of an ended process again.
        var same = now().Where(r => program.Ids.Contains(r.Id) && (r.Path is null || program.Path is null || r.Path.Equals(program.Path, StringComparison.OrdinalIgnoreCase)))
            .Select(static r => r.Id).ToHashSet();
        var windows = WindowsOf(same);
        if (WhyNot(program, windows.Count) is { } why) return (false, why);

        // A dialog box has switched the window behind it off. Closing that one from outside goes
        // past the question the box is asking.
        if (windows.Exists(static w => !NativeMethods.IsWindowEnabled(w)))
            return (false, Tr($"{program.Name} is waiting for an answer in a box of its own. Answer that first."));

        int asked = 0, refused = 0;
        foreach (var window in windows)
        {
            if (NativeMethods.PostMessage(window, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero)) asked++;
            else if (Marshal.GetLastPInvokeError() == NativeMethods.ErrorAccessDenied) refused++;
        }

        return asked > 0 ? (true, Tr($"{program.Name} was asked to close. It may be asking you about unsaved work."))
            : refused > 0 ? (false, Tr($"{program.Name} is running as administrator, so Windows does not let Islet ask it."))
            : (false, Tr($"{program.Name} could not be asked."));
    }

    /// <summary>The windows with an X of their own: showing, and not belonging to another that is.</summary>
    internal static List<IntPtr> WindowsOf(IReadOnlySet<int> processes)
    {
        var windows = new List<IntPtr>();
        _ = NativeMethods.EnumWindows((window, _) =>
        {
            if (NativeMethods.IsWindowVisible(window) && !NativeMethods.IsWindowVisible(NativeMethods.GetWindow(window, NativeMethods.GwOwner))
                && processes.Contains(Owner(window))) windows.Add(window);
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    /// <summary>
    /// Apps from the Store are shown in a frame that belongs to Windows, one process for all of
    /// them. Whose app it is shows in the window inside.
    /// </summary>
    private static int Owner(IntPtr window)
    {
        _ = NativeMethods.GetWindowThreadProcessId(window, out var process);
        var inside = NativeMethods.FindWindowEx(window, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
        if (inside != IntPtr.Zero) _ = NativeMethods.GetWindowThreadProcessId(inside, out process);
        return (int)process;
    }
}
