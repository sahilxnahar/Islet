// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;

namespace Islet.Modules.Desk;

/// <summary>Everything about a window that decides whether it may be hidden.</summary>
internal readonly record struct WindowFacts
{
    internal bool Exists { get; init; }
    internal bool Visible { get; init; }
    internal string ClassName { get; init; }

    /// <summary>It belongs to Islet.</summary>
    internal bool Ours { get; init; }

    /// <summary>It belongs to the process that draws the desktop and the taskbar.</summary>
    internal bool OfTheShell { get; init; }

    /// <summary>Its program runs with more rights than Islet, or will not say.</summary>
    internal bool OutOfReach { get; init; }

    internal bool Responding { get; init; }

    /// <summary>It belongs to another window that is on screen: a dialog, a palette.</summary>
    internal bool HasOwner { get; init; }

    /// <summary>It is waiting for a dialog of its own to be answered.</summary>
    internal bool Disabled { get; init; }

    internal bool ToolWindow { get; init; }

    /// <summary>It is above the ordinary windows already.</summary>
    internal bool OnTop { get; init; }
}

/// <summary>
/// Which windows may be hidden. The question behind every line is the same one: if
/// something goes wrong, can Islet certainly bring this back?
/// </summary>
internal static class WindowRules
{
    /// <summary>File Explorer's folders. They live in the shell's process and are ordinary windows.</summary>
    private static readonly string[] Folders = ["CabinetWClass", "ExploreWClass"];

    /// <summary>Drawn by Windows wherever they come from: Start, search, the notification centre.</summary>
    private static readonly string[] PartOfWindows =
    [
        "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
    ];

    /// <summary>Why it may not be hidden, in a sentence for the person who asked, or null if it may.</summary>
    internal static string? Refuse(WindowFacts window)
    {
        if (!window.Exists || !window.Visible) return "There is no window in front to hide.";
        if (window.Ours) return "That is one of Islet's own windows.";
        if (IsPartOfWindows(window)) return "That is part of Windows itself.";

        if (window.OutOfReach)
            return "That program is running as administrator. Windows would not let Islet bring its window back.";

        if (!window.Responding) return "That program is not responding, so its window might not come back.";
        if (window.HasOwner) return "That window belongs to another one. Close it first, or hide the main window.";
        if (window.Disabled) return "That window is waiting for a dialog to be answered. Answer it first.";
        if (window.ToolWindow) return "That is a small tool window, not one a program can be reached from.";

        return null;
    }

    /// <summary>
    /// Why it may not be kept on top, or null if it may. Less is refused than for hiding,
    /// since nothing can be lost: a small tool window is a fine thing to keep in view.
    /// </summary>
    internal static string? RefuseOnTop(WindowFacts window)
    {
        if (!window.Exists || !window.Visible) return "There is no window in front to keep on top.";
        if (window.Ours) return "That is one of Islet's own windows.";
        if (IsPartOfWindows(window)) return "That is part of Windows itself.";
        if (window.OutOfReach) return "That program is running as administrator, and Windows does not let Islet change its windows.";
        if (!window.Responding) return "That program is not responding. Try again when it does.";
        if (window.HasOwner) return "That window belongs to another one. Choose the main window, and this one comes with it.";

        // Its own choice, and taking it away later would undo something Islet did not do.
        if (window.OnTop) return "That window keeps itself on top already.";

        return null;
    }

    private static bool IsPartOfWindows(WindowFacts window) =>
        Array.IndexOf(PartOfWindows, window.ClassName) >= 0 ||
        (window.OfTheShell && Array.IndexOf(Folders, window.ClassName) < 0);
}
