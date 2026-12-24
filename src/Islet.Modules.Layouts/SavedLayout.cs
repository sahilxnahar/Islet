// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>How a window is being shown.</summary>
internal enum ShownAs
{
    Normal = 0,
    Maximised = 1,
    Minimised = 2,
}

/// <summary>Four widths, in physical pixels: the invisible resize border of a window.</summary>
internal readonly record struct Edges(int Left, int Top, int Right, int Bottom)
{
    internal ScreenRect Inside(ScreenRect outer) =>
        new(outer.Left + Left, outer.Top + Top, outer.Right - Right, outer.Bottom - Bottom);

    internal ScreenRect Around(ScreenRect inner) =>
        new(inner.Left - Left, inner.Top - Top, inner.Right + Right, inner.Bottom + Bottom);

    internal Edges Scaled(double by) => new(Round(Left * by), Round(Top * by), Round(Right * by), Round(Bottom * by));

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}

/// <summary>
/// One monitor, reduced to what a layout needs to know about it. A copy of
/// <see cref="ScreenInfo"/> rather than the thing itself, because this is written to
/// disk and because the checks need monitors this machine does not have.
/// </summary>
internal sealed record SavedScreen(
    string Id, ScreenRect Bounds, ScreenRect WorkArea, double Scale, bool IsPrimary)
{
    internal static SavedScreen From(ScreenInfo screen) =>
        new(screen.Id, screen.Bounds, screen.WorkArea, screen.Scale, screen.IsPrimary);

    internal static IReadOnlyList<SavedScreen> Attached() => [.. Screens.All().Select(From)];
}

/// <summary>
/// Which exact window this was, for as long as it stays open.
///
/// A window handle alone is not enough: Windows hands old ones out again, and a layout
/// file outlives a restart. The process id has the same fault. When the process began,
/// to the tick, is what makes the three together safe to believe.
/// </summary>
internal readonly record struct WindowIdentity(long Handle, uint ProcessId, long ProcessStarted)
{
    internal bool IsKnown => Handle != 0 && ProcessId != 0 && ProcessStarted != 0;
}

/// <summary>One window in a saved layout. There is no title in it, on purpose.</summary>
internal sealed record SavedWindow
{
    /// <summary>Full path of the program.</summary>
    public string Program { get; init; } = "";

    /// <summary>
    /// The application id Windows groups the window under, or empty. Every Store app of
    /// the older kind shares one host program, and this is all that tells them apart.
    /// </summary>
    public string AppId { get; init; } = "";

    /// <summary>What to call the program when saying something about it.</summary>
    public string AppName { get; init; } = "";

    /// <summary>The window class, with the parts that change on every run taken out.</summary>
    public string Kind { get; init; } = "";

    /// <summary>
    /// Sixteen bits derived from the title and the layout's own random salt, or -1.
    /// See <see cref="TitleMark"/> for what that does and does not give away.
    /// </summary>
    public int Mark { get; init; } = -1;

    public WindowIdentity Identity { get; init; }

    public ShownAs Shown { get; init; }

    /// <summary>For a minimised window: whether opening it again maximises it.</summary>
    public bool OpensMaximised { get; init; }

    /// <summary>The window's rectangle when it is neither maximised nor minimised.</summary>
    public ScreenRect Bounds { get; init; }

    /// <summary>The part of <see cref="Bounds"/> that nobody can see.</summary>
    public Edges Border { get; init; }

    /// <summary>False for a window that cannot be resized; it keeps its size.</summary>
    public bool Resizable { get; init; } = true;

    /// <summary><see cref="SavedScreen.Id"/> of the monitor it was on.</summary>
    public string ScreenId { get; init; } = "";
}

/// <summary>A window open right now.</summary>
internal sealed record OpenWindow
{
    public required IntPtr Handle { get; init; }

    /// <summary>Read when the list is made, used for the mark, and never written anywhere.</summary>
    public required string Title { get; init; }

    /// <summary>Everything about it that a layout would keep. The mark is not filled in.</summary>
    public required SavedWindow Facts { get; init; }
}

/// <summary>An arrangement of windows: front-most first, with the monitors it was made on.</summary>
internal sealed record SavedLayout
{
    /// <summary>Goes into a shortcut's id, so it never changes, whatever the name does.</summary>
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    public DateTime SavedUtc { get; init; }

    /// <summary>Random, per layout. Makes the title marks of one layout useless against another.</summary>
    public string Salt { get; init; } = "";

    public IReadOnlyList<SavedScreen> Screens { get; init; } = [];

    public IReadOnlyList<SavedWindow> Windows { get; init; } = [];
}
