// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Snap;

/// <summary>What a close request turned into.</summary>
internal enum CloseDecision
{
    /// <summary>The window was asked to close.</summary>
    Asked,

    /// <summary>It is protected: nothing has been sent, and the user has to say yes first.</summary>
    NeedsConfirmation,

    /// <summary>There was no window to close.</summary>
    NoWindow,

    /// <summary>Windows would not take the message.</summary>
    Failed,
}

/// <summary>A close request that has been weighed up but not acted on.</summary>
/// <param name="Decision">What should happen.</param>
/// <param name="Window">The window in question, for the confirmation to name.</param>
/// <param name="Reason">Why confirmation is being asked for, in the user's words.</param>
internal readonly record struct CloseRequest(CloseDecision Decision, WindowEntry? Window, string Reason);

/// <summary>
/// Asking twice before a window with work in it goes away.
///
/// <b>Read this before believing the feature does more than it does.</b> There
/// are two honest limits here and both of them matter:
///
/// <b>1. This cannot see the close button.</b> Vetoing a close that another
/// process started would mean getting in front of that process's own
/// <c>WM_CLOSE</c> handling, and the only ways to do that are a <c>WH_CALLWNDPROC</c>
/// hook — which means injecting a DLL into every program on the machine, which a
/// managed application cannot do and should not want to — or a low-level mouse
/// hook that swallows clicks on the title bar before the application sees them,
/// which puts a hook of ours in the path of every mouse event on the machine and
/// makes the whole desktop stutter if it is ever slow to answer. Neither is worth
/// it. So what is protected is <i>Islet's</i> close action: the shortcut this
/// module registers. Bind it to <c>Alt+F4</c> and the keyboard route is covered,
/// because a registered hot key is taken by Windows before the application sees
/// the key. Clicking the X is not covered and cannot be, and the settings page
/// says so rather than letting someone find out the hard way.
///
/// <b>2. Unsaved work is a guess, not a reading.</b> Windows has no "is this
/// document dirty" to ask. What <see cref="LooksUnsaved"/> does is read the
/// window's title and look for the marks programs put there themselves — the
/// leading asterisk in Notepad and Notepad++ and most editors, the bullet in
/// Visual Studio Code, the word "modified". That is a real signal for the
/// programs that use it and no signal at all for the many that do not: Word,
/// Excel and every browser leave their titles alone whatever state the document
/// is in. So the default is to ask every time for an application the user has
/// marked, and the title check is offered as a way of being asked less often by
/// someone who knows their editors mark their titles. It is described that way on
/// the settings page too. Calling it "detects unsaved work" would be a lie, and
/// the kind that is only found out at the moment it costs someone their work.
/// </summary>
internal static class CloseProtection
{
    /// <summary>
    /// Decides what to do about closing <paramref name="hwnd"/>, without doing any
    /// of it. Separated from the acting so the harness can check the decision for a
    /// protected window with no confirmation UI anywhere near it.
    /// </summary>
    internal static CloseRequest Consider(IntPtr hwnd, SnapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return new CloseRequest(CloseDecision.NoWindow, null, string.Empty);

        var window = WindowList.Describe(hwnd);
        if (window is null) return new CloseRequest(CloseDecision.NoWindow, null, string.Empty);

        if (!options.CloseProtectionEnabled)
            return new CloseRequest(CloseDecision.Asked, window, string.Empty);

        if (!options.IsProtected(window.ExecutablePath))
            return new CloseRequest(CloseDecision.Asked, window, string.Empty);

        if (options.ConfirmOnlyWhenTitleLooksUnsaved && !LooksUnsaved(window.Title))
            return new CloseRequest(CloseDecision.Asked, window, string.Empty);

        var reason = LooksUnsaved(window.Title)
            ? "Its title says it has unsaved changes."
            : "This application is protected.";

        return new CloseRequest(CloseDecision.NeedsConfirmation, window, reason);
    }

    /// <summary>Sends the close. Called once, after any confirmation has been answered.</summary>
    internal static CloseDecision Close(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return CloseDecision.NoWindow;

        return WindowActions.AskToClose(hwnd) ? CloseDecision.Asked : CloseDecision.Failed;
    }

    /// <summary>
    /// Whether a window's title carries one of the marks programs use for "not
    /// saved". A guess over text, and nothing more than that — see the note on
    /// this class.
    /// </summary>
    internal static bool LooksUnsaved(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;

        var text = title.Trim();

        // The leading mark: "*Untitled - Notepad", "● Program.cs — Visual Studio Code".
        if (text[0] is '*' or '●' or '•' or '◉' or '◆' or '♦') return true;

        // An asterisk anywhere else. Safe to read as a marker rather than as part
        // of a name, because '*' is not a character a Windows file may contain, so
        // a document title cannot have brought one with it.
        if (text.Contains('*', StringComparison.Ordinal)) return true;

        return text.EndsWith("(modified)", StringComparison.OrdinalIgnoreCase)
            || text.EndsWith("[modified]", StringComparison.OrdinalIgnoreCase)
            || text.EndsWith("- Edited", StringComparison.OrdinalIgnoreCase)
            || text.EndsWith("— Edited", StringComparison.OrdinalIgnoreCase)
            || text.EndsWith("- Unsaved", StringComparison.OrdinalIgnoreCase);
    }
}
