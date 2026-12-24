// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Timers;

/// <summary>
/// A small window in the bottom corner that never takes the keyboard, not when it appears
/// and not when it is clicked, and is never on the taskbar or in Alt+Tab.
/// </summary>
internal abstract partial class CornerNotice : Window
{
    private readonly ScreenInfo? _screen = Screens.FromCursor();

    protected CornerNotice(string title, UIElement inside, double width)
    {
        Title = title;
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
            Child = inside,
            Width = width,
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
