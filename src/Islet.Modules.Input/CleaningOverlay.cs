// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// The panel over every screen while input is locked: how long is left, and how to
/// stop it.
///
/// Two things it has to get right. It must cover <em>every</em> screen, because a
/// second monitor left showing the desktop makes a locked machine look like a
/// crashed one. And the way out has to be on it, in words, large — somebody who
/// has just locked their keyboard and wants it back is not going to go looking
/// through settings for the answer.
///
/// Opaque rather than translucent: a layered full-screen window is work for the
/// compositor on every frame, and there is nothing underneath worth seeing while
/// the screen is being wiped. The dark background is also the one that shows
/// smudges, which is the entire point of the exercise.
/// </summary>
internal sealed partial class CleaningOverlay : IDisposable
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static partial int SetWindowLong(IntPtr window, int index, int value);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private sealed record Panel(Window Window, TextBlock Seconds, TextBlock Escape, Border Fill, Border Track);

    private readonly List<Panel> _panels = [];

    /// <summary>The panels themselves, so the harness can render the real one.</summary>
    internal IReadOnlyList<Window> Windows => [.. _panels.Select(p => p.Window)];
    private bool _disposed;

    /// <summary>Puts a panel on every screen. Nothing exists until this is called.</summary>
    internal void Show(int totalSeconds)
    {
        foreach (var screen in Screens.All())
        {
            _panels.Add(Build(screen, totalSeconds));
        }

        // A machine reporting no screens at all should still get the panel rather
        // than a silent lock, so fall back to one window at WPF's own idea of size.
        if (_panels.Count == 0) _panels.Add(Build(null, totalSeconds));
    }

    /// <summary>Redraws the countdown. Called on the UI thread from the lock's timer.</summary>
    internal void Update(Countdown countdown, long nowMs, int escapeProgress)
    {
        var text = countdown.Text(nowMs);
        var fraction = countdown.Fraction(nowMs);

        foreach (var panel in _panels)
        {
            panel.Seconds.Text = text;

            var width = panel.Track.ActualWidth * (1 - fraction);
            panel.Fill.Width = double.IsNaN(width) || width < 0 ? 0 : width;

            panel.Escape.Text = escapeProgress switch
            {
                0 => EscapeSequence.Instruction,
                _ => $"{EscapeSequence.Instruction}  —  {escapeProgress} of {EscapeSequence.RequiredPresses}",
            };
        }
    }

    private static Panel Build(ScreenInfo? screen, int totalSeconds)
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = false,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Title = "Islet cleaning mode",
            WindowStartupLocation = WindowStartupLocation.Manual,
        };

        window.SetResourceReference(FrameworkElement.StyleProperty, typeof(Window));
        window.SetResourceReference(Control.BackgroundProperty, "Bg");

        var heading = Text("Cleaning mode", 20, "Muted");
        heading.HorizontalAlignment = HorizontalAlignment.Center;

        var seconds = Text(totalSeconds.ToString(System.Globalization.CultureInfo.CurrentCulture), 140, "Ink");
        seconds.HorizontalAlignment = HorizontalAlignment.Center;
        seconds.FontWeight = FontWeights.Light;
        seconds.Margin = new Thickness(0, 4, 0, 0);

        var caption = Text("Keyboard, mouse and trackpad are switched off. Wipe the screen.", 16, "Muted");
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.Margin = new Thickness(0, 0, 0, 24);
        caption.TextAlignment = TextAlignment.Center;

        var fill = new Border
        {
            Height = 6,
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 0,
        };
        fill.SetResourceReference(Border.BackgroundProperty, "Accent");

        var track = new Border
        {
            Height = 6,
            Width = 420,
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = fill,
        };
        track.SetResourceReference(Border.BackgroundProperty, "Filled");

        var escape = Text(EscapeSequence.Instruction, 18, "Accent");
        escape.HorizontalAlignment = HorizontalAlignment.Center;
        escape.Margin = new Thickness(0, 32, 0, 0);

        var reassurance = Text(
            "It unlocks on its own when the timer runs out, even if Islet stops responding.",
            13, "Faint");
        reassurance.HorizontalAlignment = HorizontalAlignment.Center;
        reassurance.Margin = new Thickness(0, 12, 0, 0);
        reassurance.TextAlignment = TextAlignment.Center;

        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        stack.Children.Add(heading);
        stack.Children.Add(seconds);
        stack.Children.Add(caption);
        stack.Children.Add(track);
        stack.Children.Add(escape);
        stack.Children.Add(reassurance);

        window.Content = stack;
        window.SourceInitialized += (_, _) => MakeToolWindow(window);
        window.Show();

        if (screen is not null) Cover(window, screen);

        return new Panel(window, seconds, escape, fill, track);
    }

    private static TextBlock Text(string content, double size, string brushKey)
    {
        var block = new TextBlock
        {
            Text = content,
            FontSize = size,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 560,
        };

        block.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return block;
    }

    /// <summary>
    /// Places the window in physical pixels, as <c>DimOverlay</c> does and for the
    /// same reason: WPF would convert the numbers using whichever monitor the
    /// window is currently on, which is the wrong one by definition while it is
    /// being put on another.
    /// </summary>
    private static void Cover(Window window, ScreenInfo screen)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        const uint SwpNoactivate = 0x0010;
        const uint SwpShowwindow = 0x0040;

        var bounds = screen.Bounds;
        SetWindowPos(handle, new IntPtr(-1), bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                     SwpNoactivate | SwpShowwindow);
    }

    private static void MakeToolWindow(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        // Never activated and never in Alt-Tab. The window is a sign, not something
        // to interact with — every click that could reach it is being swallowed.
        var style = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, style | WsExToolWindow | WsExNoActivate);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Unconditional. A panel left on screen over a machine whose input has come
        // back is the one failure that would look exactly like a frozen computer.
        foreach (var panel in _panels)
        {
            try { panel.Window.Close(); }
            catch (InvalidOperationException) { }
        }

        _panels.Clear();
    }
}
