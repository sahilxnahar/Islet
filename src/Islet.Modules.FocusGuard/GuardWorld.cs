// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Modules.Usage;

namespace Islet.Modules.FocusGuard;

/// <param name="Window">The one in front, which may be a small one belonging to a bigger.</param>
/// <param name="IsIslet">Islet itself, whose palette and page somebody uses to answer.</param>
internal readonly record struct InFront(IntPtr Window, ProgramId Program, bool IsIslet = false);

/// <summary>Why a program is left alone at the moment.</summary>
internal enum Hold
{
    None = 0,

    /// <summary>A program has the whole screen, or Windows is presenting.</summary>
    FullScreen,

    Call,

    /// <summary>It has a question open.</summary>
    Asking,
}

/// <summary>
/// All that is asked of Windows, and there is one only during a block. A seam: the checks have a
/// pretend one.
/// </summary>
internal interface IGuardWorld : IDisposable
{
    /// <summary>Time since the computer started, sleep included, and how long nothing was touched.</summary>
    Moment Now { get; }

    /// <summary>Null for the desktop, the Start menu, the lock screen and every other part of Windows.</summary>
    InFront? Front();

    /// <summary>Asked only when a chosen program is in front, because it takes a few milliseconds.</summary>
    Hold Busy(InFront front);

    /// <summary>
    /// Makes it small, as its own button does. False for a window that cannot be. Nothing happens
    /// to one that is not this program's any more.
    /// </summary>
    bool PutAway(IntPtr window, string key);

    bool IsAway(IntPtr window);

    void BringBack(IntPtr window);

    /// <summary>Another window came to the front, or the computer woke up.</summary>
    event Action? Fronted;

    /// <summary>The time asked for with <see cref="WakeAfter"/> is up.</summary>
    event Action? Woke;

    /// <summary>Once, replacing whatever was asked for before. Null for never.</summary>
    void WakeAfter(TimeSpan? time);
}
