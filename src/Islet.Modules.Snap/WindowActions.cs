// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Snap;

/// <summary>
/// Raising, hiding and closing other people's windows — the three verbs the
/// switcher and the tab strip need, and nothing else.
///
/// Everything here is an ordinary request to a window that any program on the
/// machine can make, and every one of them is something the user could do by
/// hand. That is the standard the whole of this module is held to: no injection,
/// no reparenting, no hooks into another process, nothing that leaves a window in
/// a state its own application does not understand.
/// </summary>
internal static class WindowActions
{
    /// <summary>
    /// Brings a window to the front and gives it the keyboard, restoring it first
    /// if it was minimised.
    ///
    /// <c>SetForegroundWindow</c> from a background process is refused by Windows
    /// — the foreground lock exists precisely so that programs cannot steal focus.
    /// It is allowed here because the caller is itself the foreground process at
    /// the moment it asks: the switcher is on screen and has the keyboard, and
    /// handing the foreground on from there is the one case Windows permits. That
    /// is also why nothing in this module tries <c>AttachThreadInput</c>, which is
    /// the usual way round the lock and which couples two input queues together
    /// for as long as it lasts.
    /// </summary>
    internal static bool Activate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;

        if (NativeMethods.IsIconic(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SwRestore);

        if (NativeMethods.SetForegroundWindow(hwnd)) return true;

        // Refused — something else took the foreground between the switcher
        // opening and a window being picked, which on a busy machine happens.
        // Raising it is then the most that can honestly be done: the window the
        // user asked for is in front of them even though the keyboard has not
        // followed, which is far better than the shortcut appearing to do
        // nothing at all.
        return Raise(hwnd);
    }

    /// <summary>
    /// Raises a window without giving it the keyboard. The tab strip needs this:
    /// clicking a tab should put that window in front, and the strip itself must
    /// not end up with focus the user did not ask it to have.
    /// </summary>
    internal static bool Raise(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;

        if (NativeMethods.IsIconic(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SwShowNoActivate);

        return NativeMethods.SetWindowPos(
            hwnd, NativeMethods.HwndTop, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | NativeMethods.SwpNoActivate | NativeMethods.SwpNoOwnerZOrder);
    }

    /// <summary>
    /// Puts a window out of the way.
    ///
    /// Deliberately a minimise and not <c>ShowWindow(SW_HIDE)</c>. Hiding another
    /// process's window takes it out of the task bar and out of Alt+Tab while its
    /// own application still believes it is open, and if Islet then stops — or
    /// crashes — the window is left invisible with no way back short of the task
    /// manager. A minimised window is a state every application already
    /// understands and every user can undo.
    /// </summary>
    internal static bool Minimise(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;
        if (NativeMethods.IsIconic(hwnd)) return true;

        return NativeMethods.ShowWindow(hwnd, NativeMethods.SwMinimize);
    }

    /// <summary>
    /// Asks a window to close, the way the close button does.
    ///
    /// <c>WM_CLOSE</c> is a request: the application decides what to do with it,
    /// and an application with unsaved work puts up its own save prompt. Nothing
    /// in this module ever goes further than asking — no <c>TerminateProcess</c>,
    /// no <c>EndTask</c>, which can escalate to a kill of its own accord.
    ///
    /// Posted rather than sent: <c>SendMessage</c> blocks this thread until the
    /// other application's message loop answers, and an application showing a
    /// modal save prompt will not answer until the user does.
    /// </summary>
    internal static bool AskToClose(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;

        return NativeMethods.PostMessage(hwnd, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Whether anything has reparented this window — a sanity check the harness
    /// asserts after every tab-group operation, because the whole argument for how
    /// the tab strip is built is that it never does this.
    ///
    /// <c>GetAncestor(GA_PARENT)</c> rather than <c>GetParent</c>, and that is not
    /// a detail. <c>GetParent</c> returns the <i>owner</i> for any window that is
    /// not <c>WS_CHILD</c>, and <c>SetParent</c> does not add <c>WS_CHILD</c> — so
    /// a window that really has been reparented into another process's window
    /// reports a parent of zero and answers false to <c>IsChild</c>. Both were
    /// measured doing exactly that on this machine; the harness's reparenting
    /// experiment has the numbers. A check written against <c>GetParent</c> would
    /// pass whatever had been done to the window.
    /// </summary>
    internal static bool HasBeenReparented(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;

        var parent = NativeMethods.GetAncestor(hwnd, NativeMethods.GaParent);

        // A top-level window's parent is the desktop. Anything else is somebody's
        // window, and nothing in this module ever puts one there.
        return parent != IntPtr.Zero && parent != NativeMethods.GetDesktopWindow();
    }

    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
}
