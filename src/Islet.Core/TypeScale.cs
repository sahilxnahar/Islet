// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>
/// The app's type scale and spacing steps, for the views that are built in code
/// rather than in XAML.
/// </summary>
/// <remarks>
/// <para>
/// These are the same numbers as the <c>TypeCaption</c>…<c>TypeDisplay</c> and
/// <c>SpaceXs</c>…<c>SpaceXxl</c> resources in Theme.xaml, which is where the scale
/// is explained. They are duplicated here because a view written in C# cannot name
/// a XAML resource without a lookup through Application.Current, and a lookup that
/// returns null when the app is not running is a worse failure than a constant.
/// </para>
/// <para>
/// run-theme-checks.ps1 compares the two lists and fails if they drift apart, so
/// the duplication cannot quietly become a second, different scale.
/// </para>
/// </remarks>
public static class TypeScale
{
    /// <summary>Hints, metadata, badges, the small label over a group.</summary>
    public const double Caption = 12;

    /// <summary>The default: rows, labels, fields, buttons, check boxes.</summary>
    public const double Body = 14;

    /// <summary>The heading of a card, a panel or an overlay.</summary>
    public const double Subtitle = 18;

    /// <summary>The page title.</summary>
    public const double Title = 24;

    /// <summary>A live number you read at a glance.</summary>
    public const double Display = 28;
}

/// <summary>
/// The spacing steps. Multiples of four; 2 stays available as a nudge for optical
/// alignment inside a control, which is not a step and has no name here.
/// </summary>
public static class Space
{
    /// <summary>Between a label and the thing it labels.</summary>
    public const double Xs = 4;

    /// <summary>Between the rows of a group.</summary>
    public const double Sm = 8;

    /// <summary>Between groups inside a card.</summary>
    public const double Md = 12;

    /// <summary>A card's inside edge, and the gap to the next card.</summary>
    public const double Lg = 16;

    /// <summary>A page's outside edge.</summary>
    public const double Xl = 24;

    /// <summary>The gap under a page title.</summary>
    public const double Xxl = 32;
}
