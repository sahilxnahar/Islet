// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Timers;

/// <summary>
/// What is due, in the bottom corner, until each thing is answered.
///
/// It never takes the keyboard, not when it appears and not when it is clicked, because
/// somebody may be typing. So the same answers are on the page, in the command palette and
/// on two shortcuts, for anybody who does not use a mouse.
/// </summary>
internal sealed partial class DueNotice : Window
{
    private readonly StackPanel _rows = new();
    private readonly ScreenInfo? _screen = Screens.FromCursor();
    private readonly TimersModule _module;
    private IReadOnlyList<DueItem> _shown = [];

    internal DueNotice(TimersModule module)
    {
        _module = module;

        Title = "Islet: timers and reminders";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = TypeScale.Body;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var panel = new Border
        {
            Child = new ScrollViewer
            {
                Content = _rows,
                Focusable = false,
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            },
            Width = 380,
            Padding = new Thickness(Space.Lg),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
        };
        panel.SetResourceReference(Border.BackgroundProperty, "Bg");
        panel.SetResourceReference(Border.BorderBrushProperty, "Accent");
        panel.SetResourceReference(TextElement.ForegroundProperty, "InkSoft");
        Content = panel;

        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            _ = SetWindowLong(handle, ExStyle, GetWindowLong(handle, ExStyle) | NoActivate | ToolWindow);

            // To its screen first, because the screen decides the scale. It has been measured
            // by now, so nothing else would bring it to the corner afterwards.
            if (_screen is not null) Screens.MoveWindowTo(handle, _screen);
            Place();
        };
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
    }

    /// <summary>Draws what is due now. Nothing is redrawn while the same things are.</summary>
    internal void Refresh(IReadOnlyList<DueItem> due)
    {
        if (due.SequenceEqual(_shown)) return;

        var before = _shown.Select(d => d.Id).ToHashSet();
        _shown = due;
        _rows.Children.Clear();

        foreach (var item in due)
        {
            var title = Look.Text(item.Title.Length > 0 ? item.Title : "Reminder", size: TypeScale.Subtitle);
            var detail = _module.DueLine(item);
            var under = Look.Text(detail, item.Late > TimeSpan.Zero ? "Warn" : "Muted", TypeScale.Caption);
            under.Margin = new Thickness(0, Space.Xs, 0, 0);

            // One announcement with both lines in it.
            AutomationProperties.SetName(title, $"{title.Text}. {detail}");

            var row = new StackPanel { Margin = new Thickness(0, _rows.Children.Count == 0 ? 0 : Space.Lg, 0, 0) };
            row.Children.Add(title);
            row.Children.Add(under);
            row.Children.Add(_module.Answers(item));
            _rows.Children.Add(row);

            if (!before.Contains(item.Id))
                Dispatcher.BeginInvoke(() => Look.Announce(title, AutomationLiveSetting.Assertive));
        }
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (_screen is null || handle == IntPtr.Zero) return;

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var margin = (int)Math.Round(Space.Lg * scale);
        SetWindowPos(
            handle, IntPtr.Zero,
            _screen.WorkArea.Right - (int)Math.Ceiling(ActualWidth * scale) - margin,
            _screen.WorkArea.Bottom - (int)Math.Ceiling(ActualHeight * scale) - margin,
            0, 0, NoSize | NoZOrder | NoActivateOnMove);
    }

    private const int ExStyle = -20;
    private const int ToolWindow = 0x00000080;
    private const int NoActivate = 0x08000000;
    private const uint NoSize = 0x0001;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivateOnMove = 0x0010;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLong(IntPtr window, int index, int value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
