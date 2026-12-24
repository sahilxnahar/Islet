// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Islet.App;

/// <summary>What the sidebar's templates need to know and a control has no property for.</summary>
public static class Nav
{
    /// <summary>
    /// Icons only. Set once on the sidebar and inherited, so that thirty-eight rows change
    /// together without thirty-eight bindings being made while the window opens.
    /// </summary>
    public static readonly DependencyProperty NarrowProperty = DependencyProperty.RegisterAttached(
        "Narrow", typeof(bool), typeof(Nav),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>On a heading: the page being shown is under it, so a closed one can still say where you are.</summary>
    public static readonly DependencyProperty HoldsPageProperty = DependencyProperty.RegisterAttached(
        "HoldsPage", typeof(bool), typeof(Nav), new PropertyMetadata(false));

    public static bool GetNarrow(DependencyObject element) => (bool)Required(element).GetValue(NarrowProperty);

    public static void SetNarrow(DependencyObject element, bool value) => Required(element).SetValue(NarrowProperty, value);

    public static bool GetHoldsPage(DependencyObject element) => (bool)Required(element).GetValue(HoldsPageProperty);

    public static void SetHoldsPage(DependencyObject element, bool value) => Required(element).SetValue(HoldsPageProperty, value);

    private static DependencyObject Required(DependencyObject? element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element;
    }
}

/// <summary>
/// A heading in the sidebar that opens and closes what is under it.
///
/// A ToggleButton says "pressed" and "not pressed", which for a heading tells somebody
/// nothing. This one says "expanded" and "collapsed", and can be opened by a program that
/// asks for that by name.
/// </summary>
public sealed class GroupHeading : ToggleButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override void OnChecked(RoutedEventArgs e)
    {
        base.OnChecked(e);
        Tell(ExpandCollapseState.Collapsed, ExpandCollapseState.Expanded);
    }

    protected override void OnUnchecked(RoutedEventArgs e)
    {
        base.OnUnchecked(e);
        Tell(ExpandCollapseState.Expanded, ExpandCollapseState.Collapsed);
    }

    private void Tell(ExpandCollapseState was, ExpandCollapseState now)
    {
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged))
        {
            UIElementAutomationPeer.FromElement(this)?
                .RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, was, now);
        }
    }

    private sealed class Peer(GroupHeading owner) : ButtonBaseAutomationPeer(owner), IExpandCollapseProvider
    {
        public ExpandCollapseState ExpandCollapseState =>
            ((GroupHeading)Owner).IsChecked == true ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        public void Expand() => Set(true);

        public void Collapse() => Set(false);

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPattern(patternInterface);

        protected override string GetClassNameCore() => nameof(GroupHeading);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        private void Set(bool open)
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            ((GroupHeading)Owner).IsChecked = open;
        }
    }
}
