// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Islet.App;

/// <summary>
/// The app window's few animations, and the one question all of them ask first.
///
/// They are short and there are two: a switch's knob slides, and what has just been opened
/// fades in. A page does not fade or slide as it arrives. That would put a tenth of a
/// second in front of every page, and Islet draws in software, where moving a whole page is
/// the most expensive thing the window could do.
/// </summary>
internal static class Motion
{
    private static readonly Duration Short = new(TimeSpan.FromMilliseconds(120));

    /// <summary>For the checks, which cannot change the Windows setting on somebody's computer.</summary>
    internal static bool? Pretend { get; set; }

    /// <summary>False when Windows' "Animation effects" is off.</summary>
    internal static bool Allowed => Pretend ?? SystemParameters.ClientAreaAnimation;

    /// <summary>
    /// Slides the knob of every switch in the app. Here and not in the switch's template,
    /// because a template cannot ask whether animation is allowed, and because one that
    /// animates also does it when the page is first drawn, for every switch on it.
    /// </summary>
    internal static void SlideSwitches()
    {
        if (_sliding) return;
        _sliding = true;
        EventManager.RegisterClassHandler(typeof(CheckBox), ToggleButton.CheckedEvent, new RoutedEventHandler(Slide));
        EventManager.RegisterClassHandler(typeof(CheckBox), ToggleButton.UncheckedEvent, new RoutedEventHandler(Slide));
    }

    private static bool _sliding;

    private static void Slide(object sender, RoutedEventArgs e)
    {
        if (!Allowed || sender is not CheckBox { IsVisible: true } box) return;
        if (box.Template?.FindName("Knob", box) is not FrameworkElement { Parent: Border track } knob) return;

        // The template has already moved the knob, so it starts from where it was.
        var way = track.Width - knob.Width - knob.Margin.Left - knob.Margin.Right - 2;
        var slide = new TranslateTransform();
        knob.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(box.IsChecked == true ? -way : way, 0, Short)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>Fades in something that has just been put on the page.</summary>
    internal static void Arrive(UIElement element)
    {
        if (!Allowed) return;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Short) { FillBehavior = FillBehavior.Stop });
    }
}
