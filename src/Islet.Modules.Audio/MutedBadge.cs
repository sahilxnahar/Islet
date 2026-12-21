// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Islet.Core;

namespace Islet.Modules.Audio;

/// <summary>
/// A small badge that sits over everything while the microphones are muted.
///
/// <para>The feature it belongs to is "mute every microphone with one key", and
/// the failure that feature creates is the one everybody has had: you mute, you
/// forget, and you talk for a minute into nothing. A keyboard light is not
/// enough — half of laptops do not have one, and nobody looks at the keyboard
/// while they are talking. So: something on the screen, small enough to ignore
/// and impossible to miss.</para>
///
/// <para><b>Click-through.</b> The badge sits on top of everything, which makes
/// it a thing in the way unless it cannot be hit. <c>WS_EX_TRANSPARENT</c> makes
/// Windows hit-test straight past it, <c>WS_EX_NOACTIVATE</c> stops it taking
/// focus from whatever is being typed into, and <c>WS_EX_TOOLWINDOW</c> keeps it
/// out of Alt+Tab. The three go together: the island window in
/// <c>Islet.Modules.DynamicIsland</c> sets the last two for the same reasons and
/// deliberately does not set the first, because it is something you hover.</para>
///
/// <para>Built in code rather than XAML because it is forty lines of visual tree
/// and a XAML file would be a second place to look.</para>
/// </summary>
internal sealed partial class MutedBadge : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private readonly TextBlock _label;
    private BadgeCorner _corner;

    internal MutedBadge()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

        // Focusable false as well as WS_EX_NOACTIVATE: the style keeps Windows
        // from activating the window, this keeps WPF from trying to.
        Focusable = false;
        IsHitTestVisible = false;

        _label = new TextBlock
        {
            Text = "Microphone muted",
            Foreground = Brushes.White,
            FontSize = TypeScale.Caption,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x53, 0x4B)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(_label);

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x18, 0x18, 0x1A)),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 8, 16, 8),
            BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            Child = row,
        };

        // The dot breathes. A static red dot reads as a status light somebody has
        // left on; a slow pulse reads as something that is happening now, which is
        // the thing being communicated.
        var pulse = new DoubleAnimation(1.0, 0.25, TimeSpan.FromSeconds(1.1))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };

        Loaded += (_, _) =>
        {
            ApplyStyles();
            Place();
            dot.BeginAnimation(OpacityProperty, pulse);
        };
    }

    /// <summary>
    /// Says so when some microphones were muted and others were not. A badge that
    /// claims "muted" while the laptop's array is still live would be worse than
    /// no badge at all.
    /// </summary>
    internal void Describe(MicMuteReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        _label.Text = report.Complete
            ? report.Total > 1 ? $"All {report.Total} microphones muted" : "Microphone muted"
            : $"Only {report.Worked} of {report.Total} microphones muted";
    }

    internal void MoveTo(BadgeCorner corner)
    {
        _corner = corner;
        if (IsLoaded) Place();
    }

    /// <summary>
    /// Positions against the primary screen's work area.
    ///
    /// Primary rather than whichever screen the mouse is over, on purpose: a
    /// badge that moves about depending on where the pointer happened to be is a
    /// badge you have to look for. The one thing it has to do is be in the same
    /// place every time, so that noticing it costs nothing.
    /// </summary>
    private void Place()
    {
        var screen = Screens.Primary();
        if (screen is null) return;

        var scale = screen.Scale > 0 ? screen.Scale : 1.0;

        // The work area is in physical pixels and Window.Left/Top are in
        // device-independent ones, so on a scaled display the badge lands off
        // the edge of the screen without this.
        var left = screen.WorkArea.Left / scale;
        var top = screen.WorkArea.Top / scale;
        var width = screen.WorkArea.Width / scale;
        var height = screen.WorkArea.Height / scale;

        const double Edge = 16;

        (Left, Top) = _corner switch
        {
            BadgeCorner.TopLeft => (left + Edge, top + Edge),
            BadgeCorner.TopRight => (left + width - ActualWidth - Edge, top + Edge),
            BadgeCorner.BottomRight => (left + width - ActualWidth - Edge, top + height - ActualHeight - Edge),
            _ => (left + ((width - ActualWidth) / 2), top + Edge),
        };
    }

    private void ApplyStyles()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        var style = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, style | WsExTransparent | WsExNoActivate | WsExToolWindow);
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static partial int GetWindowLong(IntPtr hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static partial int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
