// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// The one place another module may put something in the island.
///
/// The island was a closed thing: a clock, a battery, two meters and whatever is
/// playing, all of it built into one window. The Watch module needs to draw a live
/// picture in the expanded panel, and there were three ways to arrange that. The
/// island could learn about watches, which makes the island depend on a module. The
/// watch could reach into the island's visual tree, which is worse. Or the island
/// can offer a slot and not care what goes in it, which is this.
///
/// So the dependency runs one way: Watch references DynamicIsland and fills the slot;
/// DynamicIsland references nothing and knows only that something is there. Anything
/// else that ever wants a line in the island uses the same slot.
///
/// One slot, not a collection. The island is 440 device-independent pixels wide and
/// a pill the rest of the time; it is not a notification area, and a queue of panels
/// in it would be both ugly and expensive.
/// </summary>
public static class IslandSurface
{
    private static UIElement? _panel;
    private static UIElement? _pill;
    private static double _panelHeight;
    private static bool _isExpanded;

    /// <summary>What to show in the expanded panel, or null.</summary>
    public static UIElement? Panel => _panel;

    /// <summary>
    /// A small badge for the collapsed pill, or null. Separate from the panel because
    /// the pill is 34 pixels tall and the panel's content would not fit in it; the
    /// point of the badge is only to say that something is being watched at all.
    /// </summary>
    public static UIElement? Pill => _pill;

    /// <summary>
    /// How much height the panel needs. The island animates its own height when it
    /// opens, so it has to be told rather than measure: a measure pass mid-animation
    /// returns whatever the content happens to be part-way through.
    /// </summary>
    public static double PanelHeight => _panelHeight;

    /// <summary>
    /// Whether the island is open. Worth knowing for anything expensive: a live
    /// capture has no reason to run while the panel it draws into is a closed pill.
    /// </summary>
    public static bool IsExpanded => _isExpanded;

    /// <summary>Raised when the content changes, so the island can take the new one.</summary>
    public static event EventHandler? Changed;

    /// <summary>Raised when the island opens or closes. The argument is the new state.</summary>
    public static event EventHandler<bool>? ExpandedChanged;

    /// <summary>
    /// Puts content in the slot, replacing whatever was there.
    ///
    /// Call it on the UI thread: it hands a visual element to a window.
    /// </summary>
    public static void Show(UIElement? panel, double panelHeight, UIElement? pill = null)
    {
        _panel = panel;
        _panelHeight = panel is null ? 0 : Math.Max(0, panelHeight);
        _pill = pill;

        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Empties the slot. A module that stops must call this: the slot holds a strong
    /// reference to a visual tree, and a forgotten one would keep the module's whole
    /// panel alive after the module had gone.
    /// </summary>
    public static void Clear() => Show(null, 0);

    /// <summary>Told by the island itself. Not for anyone else to call.</summary>
    internal static void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded) return;

        _isExpanded = expanded;
        ExpandedChanged?.Invoke(null, expanded);
    }
}
