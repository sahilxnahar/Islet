// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Islet.Modules.Files;

/// <summary>
/// Asking a program to close, the way the X on its window does.
///
/// It is a request. The program may ask about unsaved work, or say no, or go on running
/// without a window. There is nothing here that ends a process, on purpose.
/// </summary>
internal static class ProgramCloser
{
    /// <summary>Why there is no button for this one, or null when it can be asked.</summary>
    internal static string? WhyNot(HoldingProgram program) =>
        program.Id == Environment.ProcessId ? "This is Islet itself."
        : program.Kind switch
        {
            // Its windows include the desktop and the task bar.
            ProgramKind.Explorer => "This is File Explorer, which is also the task bar and the desktop. Close the folder's own window.",
            ProgramKind.Service => "This is a service: it runs in the background and has no window to close.",
            ProgramKind.Critical => "This is part of Windows and cannot be closed.",
            _ => Windows(program.Id).Count == 0 ? "It has no window to close. Its icon may be beside the clock." : null,
        };

    internal static int WindowCount(HoldingProgram program) => Windows(program.Id).Count;

    /// <summary>What happened, as a sentence, and whether it was asked at all.</summary>
    internal static (bool Asked, string Said) Ask(HoldingProgram program)
    {
        if (WhyNot(program) is { } why) return (false, why);
        if (!IsStillThatOne(program)) return (false, $"{program.Name} has closed already.");

        var windows = Windows(program.Id);

        // A dialog box has switched the window behind it off. Closing that one from
        // outside goes past the question the dialog is asking.
        if (windows.Exists(w => !NativeMethods.IsWindowEnabled(w)))
            return (false, $"{program.Name} is waiting for an answer in a box of its own. Answer that first.");

        var asked = 0;
        var refused = false;
        foreach (var window in windows)
        {
            if (NativeMethods.PostMessage(window, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero)) asked++;
            else refused |= Marshal.GetLastPInvokeError() == NativeMethods.ErrorAccessDenied;
        }

        return asked > 0 ? (true, $"{program.Name} was asked to close. It may be asking you about unsaved work.")
            : refused ? (false, $"{program.Name} is running as administrator, so Windows does not let Islet ask it.")
            : (false, $"{program.Name} could not be asked.");
    }

    /// <summary>True once it has ended, false if it is still there when the time is up.</summary>
    internal static async Task<bool> WaitForEnd(HoldingProgram program, TimeSpan atMost)
    {
        try
        {
            using var process = Process.GetProcessById(program.Id);
            using var limit = new CancellationTokenSource(atMost);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return true;
        }
        catch (ArgumentException) { return true; }
        catch (Exception ex) when (ex is OperationCanceledException or Win32Exception or InvalidOperationException)
        {
            return !IsStillThatOne(program);
        }
    }

    private static bool IsStillThatOne(HoldingProgram program)
    {
        try
        {
            using var process = Process.GetProcessById(program.Id);
            return process.StartTime.ToFileTime() == program.Started;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }

        // An administrator's program will not say when it started. The message to its
        // window is refused below, so guessing yes here closes nothing.
        catch (Win32Exception) { return true; }
    }

    /// <summary>
    /// The windows with an X of their own: showing, and not belonging to another that is.
    /// A window kept off the task bar often belongs to a hidden one made for the purpose.
    /// </summary>
    private static List<IntPtr> Windows(int process)
    {
        var windows = new List<IntPtr>();
        _ = NativeMethods.EnumWindows((window, data) =>
        {
            _ = NativeMethods.GetWindowThreadProcessId(window, out var owner);
            if (owner == (uint)process && NativeMethods.IsWindowVisible(window)
                && !NativeMethods.IsWindowVisible(NativeMethods.GetWindow(window, NativeMethods.GwOwner)))
            {
                windows.Add(window);
            }

            return true;
        }, IntPtr.Zero);
        return windows;
    }
}
