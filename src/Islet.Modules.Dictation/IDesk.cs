// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Dictation;

/// <summary>The window that was in front when dictation began, and whose it was.</summary>
internal readonly record struct Target(IntPtr Window, uint Thread, uint Process);

internal enum Delivery
{
    Typed,

    /// <summary>There was no window to begin with, only the desktop or the taskbar.</summary>
    Nowhere,

    /// <summary>It has closed.</summary>
    Gone,

    /// <summary>It is there, and Windows would not bring it to the front.</summary>
    NotInFront,

    /// <summary>It runs as administrator, so Windows does not let Islet type into it.</summary>
    Administrator,

    Password,

    /// <summary>Another window came to the front part of the way through.</summary>
    Interrupted,

    Cancelled,
}

/// <summary>What dictation asks of Windows. The checks have one that makes it up.</summary>
internal interface IDesk
{
    /// <summary>Null when there is nowhere to type.</summary>
    Target? InFront();

    Target? From(IntPtr window);

    /// <summary>True when Windows says that the keyboard is in a password box of this window.</summary>
    Task<bool> IsPasswordAsync(Target target);

    Task<Delivery> TypeAsync(Target target, string text, CancellationToken stop);

    bool IsDown(uint key);

    /// <summary>Text for pasting, marked so that no clipboard history keeps it.</summary>
    bool Copy(string text);
}
