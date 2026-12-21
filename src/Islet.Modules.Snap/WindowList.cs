// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Islet.Core;

namespace Islet.Modules.Snap;

/// <summary>One window, as the switcher and the tab strip need to know it.</summary>
/// <param name="Hwnd">The window handle. Only good while the window is alive.</param>
/// <param name="Title">The window's own title. Empty titles never get this far.</param>
/// <param name="App">
/// What to call the program: its file description where it has one ("Notepad"),
/// otherwise the executable's name without the extension.
/// </param>
/// <param name="ProcessId">Whose it is.</param>
/// <param name="ExecutablePath">
/// Full path, or empty where Windows would not say. This is the key the per-app
/// lists — quit on close, close protection — are written against, because a
/// process id changes every launch and a title changes every minute.
/// </param>
/// <param name="MonitorNumber">1-based, as <see cref="Screens"/> numbers them; 0 when unknown.</param>
/// <param name="IsMinimised">True when it is in the task bar rather than on screen.</param>
internal sealed record WindowEntry(
    IntPtr Hwnd,
    string Title,
    string App,
    uint ProcessId,
    string ExecutablePath,
    int MonitorNumber,
    bool IsMinimised)
{
    /// <summary>
    /// What the switcher shows under the title: the app, and which screen it is on.
    ///
    /// <para>Public, and it has to be. The type is internal, which is fine — WPF
    /// binds happily to a public member of an internal type — but a binding
    /// cannot see an <c>internal</c> PROPERTY, and it does not say so: it
    /// resolves to nothing and the TextBlock comes up empty. This was internal,
    /// and the second line of every row in the switcher was blank because of it.
    /// Nothing noticed, because a missing subtitle looks like a design choice.
    /// The accessibility walk found it: ten Text elements in the switcher's tree
    /// with no text in them.</para>
    /// </summary>
    public string Subtitle =>
        MonitorNumber > 0
            ? string.Create(CultureInfo.CurrentCulture, $"{App}  ·  Monitor {MonitorNumber}")
            : App;

    /// <summary>Everything the filter searches, so typing an app name finds its windows.</summary>
    internal string Haystack => Title + " " + App;

    /// <summary>
    /// The row in one sentence, for a screen reader.
    ///
    /// <para>A ListBoxItem with no name of its own is announced as the bound
    /// object's ToString, and this is a record, so the compiler's version of
    /// that reads out the window handle, the process id and the full path to
    /// the executable — eleven times over, once per row. None of it tells a
    /// person which window they are on, which is the only question the switcher
    /// exists to answer.</para>
    ///
    /// <para>"Minimised" is said in words because on screen it is a small grey
    /// label on the right of the row, and whether a window is minimised changes
    /// what pressing Enter does.</para>
    /// </summary>
    public string Spoken =>
        IsMinimised
            ? string.Create(CultureInfo.CurrentCulture, $"{Title}. {Subtitle}. Minimised")
            : string.Create(CultureInfo.CurrentCulture, $"{Title}. {Subtitle}");
}

/// <summary>
/// Which windows exist, and which of them a person would call a window.
///
/// This is the part of a switcher that is easy to get wrong and tedious to get
/// right, and getting it wrong is very visible: a list with eleven invisible
/// entries in it, or one that is missing the window you are looking at.
///
/// The rule used here is the task switcher's own, which is not "visible and has a
/// title":
///
/// 1. <b>Owner chains.</b> A dialog, a tool palette and the application window
///    behind them are three windows, and only one belongs in a list. Walking to
///    <c>GA_ROOTOWNER</c> and then following <c>GetLastActivePopup</c> back down
///    picks the one the user would switch to and drops the other two. Without
///    this, an app showing a modal dialog appears twice.
///
/// 2. <b>Cloaked windows.</b> A Store app that has been closed is not destroyed,
///    only cloaked, and it stays visible with a real rectangle for ever after.
///    So do the hidden <c>ApplicationFrameWindow</c> shells that back every UWP
///    app. These are the eleven invisible entries.
///
/// 3. <b>Tool windows.</b> <c>WS_EX_TOOLWINDOW</c> says "not in the task switcher"
///    and is how floating palettes and helper windows ask to be left out —
///    unless the window also carries <c>WS_EX_APPWINDOW</c>, which says the
///    opposite and overrides it.
///
/// The same rules as <see cref="WindowSnapper.IsSnappable"/> where they overlap,
/// deliberately: a switcher that lists a window the snapper refuses to move would
/// be two different ideas of what a window is.
/// </summary>
internal static class WindowList
{
    /// <summary>
    /// Friendly names by executable path. Reading version information means opening
    /// the file, which is far too slow to do per window per keystroke.
    /// </summary>
    private static readonly ConcurrentDictionary<string, string> AppNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every window a person would switch to, front-most first.
    ///
    /// <c>EnumWindows</c> hands them over in z-order, which is close enough to
    /// most-recently-used for the top few entries to be the ones wanted, and that
    /// ordering is preserved rather than sorted away.
    /// </summary>
    internal static List<WindowEntry> Visible()
    {
        var found = new List<IntPtr>(64);

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (IsSwitchable(hwnd)) found.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        var entries = new List<WindowEntry>(found.Count);
        foreach (var hwnd in found)
        {
            if (Describe(hwnd) is { } entry) entries.Add(entry);
        }

        return entries;
    }

    /// <summary>
    /// Reads one window. Null when it has gone between being listed and being
    /// asked about, which happens often enough to matter on a busy desktop.
    /// </summary>
    internal static WindowEntry? Describe(IntPtr hwnd)
    {
        if (!NativeMethods.IsWindow(hwnd)) return null;

        var title = TitleOf(hwnd);
        if (title.Length == 0) return null;

        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        var path = PathOf(processId);

        return new WindowEntry(
            hwnd,
            title,
            NameOf(path),
            processId,
            path,
            Screens.FromWindow(hwnd)?.Number ?? 0,
            NativeMethods.IsIconic(hwnd));
    }

    /// <summary>
    /// Whether this window is one a person would switch to.
    ///
    /// Minimised windows pass: they are exactly what a switcher is for.
    /// </summary>
    internal static bool IsSwitchable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (!NativeMethods.IsWindow(hwnd)) return false;
        if (!NativeMethods.IsWindowVisible(hwnd)) return false;
        if (hwnd == NativeMethods.GetShellWindow() || hwnd == NativeMethods.GetDesktopWindow()) return false;

        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle);
        if ((style & NativeMethods.WsChild) != 0) return false;

        var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle);

        // WS_EX_APPWINDOW is the explicit "list me anyway", and it beats
        // WS_EX_TOOLWINDOW. Chrome's app-mode windows rely on this.
        var forced = (exStyle & NativeMethods.WsExAppWindow) != 0;

        if (!forced)
        {
            if ((exStyle & NativeMethods.WsExToolWindow) != 0) return false;
            if ((exStyle & NativeMethods.WsExNoActivate) != 0) return false;
        }

        if (IsCloaked(hwnd)) return false;
        if (IsShellClass(hwnd)) return false;
        if (TitleOf(hwnd).Length == 0) return false;

        // The owner-chain rule. Ask the window who its root owner is, then follow
        // that owner's last active popup back down: if the answer is not the window
        // we started from, something else in the group is the one to list.
        if (!forced && !IsTheOneInItsGroup(hwnd)) return false;

        return true;
    }

    /// <summary>
    /// The task switcher's own owner-chain walk, from the Win32 documentation for
    /// <c>GetLastActivePopup</c>.
    /// </summary>
    private static bool IsTheOneInItsGroup(IntPtr hwnd)
    {
        var walk = NativeMethods.GetAncestor(hwnd, NativeMethods.GaRootOwner);
        if (walk == IntPtr.Zero) return true;

        // Bounded: a malformed owner chain must not spin here for ever.
        for (var step = 0; step < 32; step++)
        {
            var popup = NativeMethods.GetLastActivePopup(walk);
            if (popup == walk) break;
            if (NativeMethods.IsWindowVisible(popup)) { walk = popup; break; }
            walk = popup;
        }

        return walk == hwnd;
    }

    /// <summary>
    /// The same list <see cref="WindowSnapper"/> refuses, for the same reason: the
    /// desktop and the shell's own surfaces are windows, and neither is one of
    /// yours.
    /// </summary>
    private static bool IsShellClass(IntPtr hwnd)
    {
        var name = ClassOf(hwnd);

        return name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "MultitaskingViewFrame" or "ForegroundStaging"
            or "XamlExplorerHostIslandWindow" or "Shell_InputSwitchTopLevelWindow"
            or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland";
    }

    private static bool IsCloaked(IntPtr hwnd)
    {
        var hr = NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DwmwaCloaked, out int cloaked, sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    internal static string ClassOf(IntPtr hwnd)
    {
        var buffer = new char[256];
        var length = NativeMethods.GetClassName(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    internal static string TitleOf(IntPtr hwnd)
    {
        var length = NativeMethods.GetWindowTextLength(hwnd);
        if (length <= 0) return string.Empty;

        var buffer = new char[length + 1];
        var written = NativeMethods.GetWindowText(hwnd, buffer, buffer.Length);

        return written > 0 ? new string(buffer, 0, written).Trim() : string.Empty;
    }

    /// <summary>
    /// The full path of the program behind a process id, or empty.
    ///
    /// <c>QueryFullProcessImageName</c> with PROCESS_QUERY_LIMITED_INFORMATION
    /// rather than <c>Process.MainModule</c>: the managed property throws for any
    /// process at a higher integrity level, which on an ordinary desktop is
    /// several of them, and a throw per window per keystroke is not a cost a
    /// switcher can pay.
    /// </summary>
    internal static string PathOf(uint processId)
    {
        if (processId == 0) return string.Empty;

        var process = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero) return string.Empty;

        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;

            return NativeMethods.QueryFullProcessImageName(process, 0, buffer, ref size) && size > 0
                ? new string(buffer, 0, size)
                : string.Empty;
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }

    /// <summary>
    /// What to call a program. Its file description where it has one — that is the
    /// string the task bar and the task manager use, and it is what people
    /// recognise — otherwise the file name without the extension.
    /// </summary>
    internal static string NameOf(string executablePath)
    {
        if (string.IsNullOrEmpty(executablePath)) return "Unknown";

        return AppNames.GetOrAdd(executablePath, static path =>
        {
            try
            {
                var description = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // A program whose version information cannot be read still has a
                // name: its file. Not worth a log line per window.
            }

            try
            {
                return Path.GetFileNameWithoutExtension(path);
            }
            catch (ArgumentException)
            {
                return path;
            }
        });
    }

    /// <summary>
    /// Every top-level window belonging to a process, visible or not.
    ///
    /// Both halves of this module's per-app work need it: counting what is left
    /// open, and asking a program that has retreated to the tray to close. A tray
    /// program's remaining window is invisible and untitled, so none of the
    /// switcher's rules apply here.
    /// </summary>
    internal static List<IntPtr> WindowsOf(uint processId)
    {
        var windows = new List<IntPtr>(8);
        if (processId == 0) return windows;

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out var owner);
            if (owner == processId) windows.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        return windows;
    }
}
