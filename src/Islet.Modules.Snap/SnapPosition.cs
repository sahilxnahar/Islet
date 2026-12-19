// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Snap;

/// <summary>
/// Where a snap puts the window. The names are persisted as settings keys, so
/// never change one: a renamed member silently drops the user's shortcut.
/// </summary>
public enum SnapPosition
{
    LeftHalf,
    RightHalf,
    TopHalf,
    BottomHalf,

    TopLeftQuarter,
    TopRightQuarter,
    BottomLeftQuarter,
    BottomRightQuarter,

    LeftThird,
    CentreThird,
    RightThird,
    LeftTwoThirds,
    RightTwoThirds,

    /// <summary>A real maximise, not a work-area-sized window: the title bar buttons stay honest.</summary>
    Maximise,

    /// <summary>Centre on the monitor, keeping the window's current size.</summary>
    Centre,

    /// <summary>Back to wherever and whatever size it was before the first snap.</summary>
    Restore,
}

/// <summary>Display names and ordering for the settings page.</summary>
internal static class SnapPositions
{
    /// <summary>Every position, in the order the settings page lists them.</summary>
    internal static readonly SnapPosition[] All = Enum.GetValues<SnapPosition>();

    internal static string Label(SnapPosition position) => position switch
    {
        SnapPosition.LeftHalf => "Left half",
        SnapPosition.RightHalf => "Right half",
        SnapPosition.TopHalf => "Top half",
        SnapPosition.BottomHalf => "Bottom half",
        SnapPosition.TopLeftQuarter => "Top left quarter",
        SnapPosition.TopRightQuarter => "Top right quarter",
        SnapPosition.BottomLeftQuarter => "Bottom left quarter",
        SnapPosition.BottomRightQuarter => "Bottom right quarter",
        SnapPosition.LeftThird => "Left third",
        SnapPosition.CentreThird => "Centre third",
        SnapPosition.RightThird => "Right third",
        SnapPosition.LeftTwoThirds => "Left two thirds",
        SnapPosition.RightTwoThirds => "Right two thirds",
        SnapPosition.Maximise => "Maximise",
        SnapPosition.Centre => "Centre, same size",
        SnapPosition.Restore => "Back to previous size",
        _ => position.ToString(),
    };

    /// <summary>
    /// True for the positions that only move the window. Everything else resizes
    /// it, and a window without a resizable frame has to be left alone.
    /// </summary>
    internal static bool MovesOnly(SnapPosition position) =>
        position is SnapPosition.Centre;
}
