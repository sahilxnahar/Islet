// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Control = System.Windows.Controls.Control;

namespace Islet.App;

/// <summary>
/// Turns the tick boxes of a settings page into rows with a switch at the end, without the
/// page having to ask.
///
/// The modules' pages were written as tick boxes, most of them in XAML the app does not
/// own. A page given to <see cref="Use"/> gets a style that looks at each one once, as it
/// joins the page, and gives <c>SwitchRow</c> from Theme.xaml to those that stand in a row
/// of their own. The others stay ticks: a box in a list of things to choose, one beside a
/// button, and one with no words in it are not settings that are on or off.
/// </summary>
internal static class SettingRows
{
    /// <summary>
    /// How far the pages set an explanation in, to line it up with the words beside a tick
    /// box. Under a switch the words start at the edge, so the explanation has to as well.
    /// </summary>
    private const double UnderATick = 26;

    private static readonly DependencyProperty WatchProperty = DependencyProperty.RegisterAttached(
        "Watch", typeof(bool), typeof(SettingRows), new PropertyMetadata(false, OnJoined));

    private static readonly DependencyProperty IsRowProperty = DependencyProperty.RegisterAttached(
        "IsRow", typeof(bool), typeof(SettingRows), new PropertyMetadata(false));

    private static readonly DependencyProperty MovedProperty = DependencyProperty.RegisterAttached(
        "Moved", typeof(bool), typeof(SettingRows), new PropertyMetadata(false));

    /// <summary>Set on a panel whose boxes choose from a list, to leave them as ticks.</summary>
    internal static readonly DependencyProperty IsListProperty = DependencyProperty.RegisterAttached(
        "IsList", typeof(bool), typeof(SettingRows), new PropertyMetadata(false));

    private static Style? _style;

    internal static void Use(FrameworkElement page) => page.Resources[typeof(CheckBox)] = _style ??= Build();

    /// <summary>
    /// The sliders on the modules' pages say their value aloud, which takes a class made
    /// from Slider, and WPF gives a style meant for every Slider only to the class itself.
    /// One that has a style of its own keeps it.
    /// </summary>
    internal static void StyleSliders(DependencyObject page)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(page).OfType<DependencyObject>())
        {
            if (child is Slider slider)
            {
                if (slider.GetType() != typeof(Slider) && slider.ReadLocalValue(FrameworkElement.StyleProperty) == DependencyProperty.UnsetValue)
                    slider.SetResourceReference(FrameworkElement.StyleProperty, typeof(Slider));
            }
            else
            {
                StyleSliders(child);
            }
        }
    }

    private static Style Build()
    {
        var app = Application.Current;
        var row = (Style)app.FindResource("SwitchRow");
        var style = new Style(typeof(CheckBox), (Style)app.FindResource(typeof(CheckBox)));
        style.Setters.Add(new Setter(WatchProperty, true));

        var trigger = new Trigger { Property = IsRowProperty, Value = true };
        trigger.Setters.Add(row.Setters.OfType<Setter>().Single(s => s.Property == Control.TemplateProperty));
        style.Triggers.Add(trigger);
        style.Seal();
        return style;
    }

    private static void OnJoined(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || sender is not CheckBox box || !StandsAlone(box, out var panel)) return;

        box.SetValue(IsRowProperty, true);

        for (var i = panel.Children.IndexOf(box) + 1; i < panel.Children.Count; i++)
        {
            if (panel.Children[i] is CheckBox) break;
            if (panel.Children[i] is FrameworkElement under) MoveOut(under);
        }
    }

    /// <summary>
    /// A row is a box with words in it, the full width of a stack of rows. Anything made
    /// from a template is a list, and so is a panel that says it is.
    /// </summary>
    private static bool StandsAlone(CheckBox box, out StackPanel panel)
    {
        panel = box.Parent as StackPanel ?? Nowhere;
        return box.HasContent
            && box.TemplatedParent is null
            && box.HorizontalAlignment == HorizontalAlignment.Stretch
            && box.VerticalAlignment == VerticalAlignment.Stretch
            && panel != Nowhere
            && panel.Orientation == Orientation.Vertical
            && !(bool)panel.GetValue(IsListProperty);
    }

    private static readonly StackPanel Nowhere = new();

    private static void MoveOut(FrameworkElement element)
    {
        var margin = element.Margin;
        if (margin.Left < UnderATick || (bool)element.GetValue(MovedProperty)) return;

        element.SetValue(MovedProperty, true);
        element.Margin = margin with { Left = margin.Left - UnderATick };
    }
}
