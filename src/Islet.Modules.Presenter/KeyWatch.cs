// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Presenter;

/// <summary>
/// Shows shortcuts as they are pressed. What is heard goes to <see cref="KeyRule"/> and is gone:
/// nothing is kept, counted or logged. Windows is only asked for the keys while this is on.
/// </summary>
internal sealed class KeyWatch : IPart, IKeyFacts
{
    private const uint EvenBehindOthers = 0x00000100;
    private const uint NoMore = 0x00000001;

    private readonly PlainWindow _ears;
    private readonly KeyLabel _label;
    private readonly KeyRule _rule;
    private readonly Func<Task<bool>> _isSafe;
    private int _latest;
    private bool _disposed;

    internal KeyWatch(Func<ScreenInfo?> screen, Func<Task<bool>>? isSafe = null)
    {
        _isSafe = isSafe ?? PasswordCheck.IsSafe;
        _rule = new KeyRule(this);
        _label = new KeyLabel(screen);
        _ears = new PlainWindow(Tr("Islet: shortcut keys"), default, 0, messageOnly: true) { Hears = Hear };
        if (!Ask(EvenBehindOthers, _ears.Handle))
        {
            var error = Marshal.GetLastPInvokeError();
            _ears.Dispose();
            _label.Close();
            throw new Win32Exception(error);
        }
    }

    internal KeyLabel Label => _label;

    private static bool Ask(uint flags, IntPtr target)
    {
        var keyboard = new NativeMethods.RawDevice { Page = 1, Usage = 6, Flags = flags, Target = target };
        return NativeMethods.RegisterRawInputDevices(in keyboard, 1, (uint)Marshal.SizeOf<NativeMethods.RawDevice>());
    }

    private unsafe IntPtr? Hear(int message, IntPtr wParam, IntPtr lParam)
    {
        if (message != NativeMethods.WmInput) return null;

        const uint input = 0x10000003;
        const uint keyboard = 1;
        NativeMethods.RawKeyboard key;
        var size = (uint)sizeof(NativeMethods.RawKeyboard);
        var read = NativeMethods.GetRawInputData(lParam, input, &key, ref size, (uint)(8 + (2 * IntPtr.Size)));
        if (read is 0 or uint.MaxValue || key.Type != keyboard) return null;

        if (_rule.Heard(key.VKey, key.MakeCode, (key.Flags & 2) != 0, (key.Flags & 1) == 0) is { } shortcut) _ = Consider(shortcut);

        // Windows tidies up after itself when it is asked to.
        return null;
    }

    /// <summary>Internal so that the harness can press a key that nobody pressed.</summary>
    internal async Task Consider(string shortcut)
    {
        var mine = ++_latest;
        bool safe;
        try
        {
            safe = await _isSafe();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            safe = false;
        }

        // A newer one is on its way, or it was switched off in the meantime.
        if (!safe || mine != _latest || _disposed) return;
        _label.Say(shortcut);
    }

    public bool IsHeld(int key) => NativeMethods.GetAsyncKeyState(key) < 0;

    public unsafe bool Writes(int key, int scan, bool shift)
    {
        var state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        state[0x11] = state[0xA2] = state[0x12] = state[0xA4] = 0x80;
        if (shift) state[0x10] = state[0xA0] = 0x80;
        var text = stackalloc char[8];

        // The keyboard of the program that is being typed in, not of this one.
        var thread = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out _);
        const uint leaveTheKeyboardAlone = 4;
        var count = NativeMethods.ToUnicodeEx((uint)key, (uint)scan, state, text, 8, leaveTheKeyboardAlone, NativeMethods.GetKeyboardLayout(thread));

        // Less than none is an accent waiting for its letter.
        return count < 0 || (count > 0 && text[0] >= ' ');
    }

    public void Raise() => Order.Raise(_label);

    public void Veil(bool on) => _label.Veil(on);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Ask(NoMore, IntPtr.Zero);
        _ears.Dispose();
        _label.Close();
    }
}

/// <summary>The shortcut, near the bottom of the screen, for a moment.</summary>
internal sealed class KeyLabel : Window
{
    internal static readonly TimeSpan Stays = TimeSpan.FromSeconds(1.6);

    private readonly Func<ScreenInfo?> _screen;
    private readonly TextBlock _text = Look.Text("", "Ink", 26);
    private readonly DispatcherTimer _gone;

    internal KeyLabel(Func<ScreenInfo?> screen)
    {
        _screen = screen;
        Title = Tr("Islet: shortcut keys");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        UseLayoutRounding = true;
        Content = Inside();

        SourceInitialized += (_, _) => Order.Float(this, clicksGoThrough: true);
        SizeChanged += (_, _) => Place();
        _gone = new DispatcherTimer(DispatcherPriority.Normal) { Interval = Stays };
        _gone.Tick += (_, _) => Vanish();
    }

    /// <summary>What is shown now, or null.</summary>
    internal string? Shown => IsVisible ? _text.Text : null;

    private Border Inside()
    {
        _text.FontWeight = FontWeights.SemiBold;
        _text.TextWrapping = TextWrapping.NoWrap;
        var panel = new Border
        {
            Child = _text,
            Padding = new Thickness(Space.Xl, Space.Md, Space.Xl, Space.Md),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
        };
        panel.SetResourceReference(Border.BackgroundProperty, "Bg");
        panel.SetResourceReference(Border.BorderBrushProperty, "LineHi");
        return panel;
    }

    /// <summary>Not read out: a screen reader has just said the same keys.</summary>
    internal void Say(string shortcut)
    {
        // Spaces make it wrap and read better. The names of keys are not translated.
        _text.Text = shortcut.Replace("+", " + ", StringComparison.Ordinal);
        if (!IsVisible) Show();
        Place();
        _gone.Stop();
        _gone.Start();
    }

    private void Vanish()
    {
        _gone.Stop();
        Hide();
        _text.Text = "";
    }

    internal void Veil(bool on)
    {
        if (on) Vanish();
    }

    private void Place()
    {
        var handle = Order.HandleOf(this);
        if (handle == IntPtr.Zero || !IsVisible || _screen() is not { } screen) return;
        if (Screens.FromWindow(handle)?.Handle != screen.Handle) Screens.MoveWindowTo(handle, screen);

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var (width, height) = (ActualWidth * scale, ActualHeight * scale);
        var work = screen.WorkArea;
        NativeMethods.SetWindowPos(
            handle, IntPtr.Zero,
            (int)(work.Left + ((work.Width - width) / 2)), (int)(work.Bottom - height - (ToolbarWindow.Above * scale)), 0, 0,
            NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate | NativeMethods.SwpNoZOrder);
    }

    protected override void OnClosed(EventArgs e)
    {
        _gone.Stop();
        base.OnClosed(e);
    }
}
