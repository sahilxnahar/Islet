// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.MenuBar;

/// <summary>
/// A strip across the top of the screen, in the spirit of the macOS menu bar.
///
/// The part that makes it a menu bar rather than a floating window is
/// SHAppBarMessage: it reserves its height from the desktop work area, so a
/// maximised window stops below it instead of hiding behind it. That reservation
/// is a promise to Windows, and it has to be given back on exit — an appbar that
/// leaks leaves a dead strip at the top of the screen until the user logs out.
/// </summary>
public partial class MenuBarWindow : Window
{
    private readonly Settings _settings;
    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer _displaySettle;
    private readonly MetricSampler _sampler = new();
    private ReadoutStrip? _strip;
    private MenuBarOptions _options;
    private IntPtr _handle = IntPtr.Zero;
    private bool _registered;
    private bool _watchingDisplays;
    private bool _onFallbackScreen;
    private uint _callbackMessage;
    private int _reservedHeight;
    private string _reservedDisplay = string.Empty;

    private int BarHeight => (int)Math.Clamp(_settings.MenuBarHeight, 20, 60);

    /// <summary>
    /// How often to re-read and repaint. One of 1, 2, 5 or 10 seconds: below a
    /// second the cost climbs for a readout nobody can follow, and above ten it
    /// stops being live.
    /// </summary>
    private TimeSpan TickInterval => TimeSpan.FromSeconds(_options.UpdateSeconds);

    public MenuBarWindow(Settings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _options = MenuBarOptions.Load(settings);

        InitializeComponent();
        Height = BarHeight;
        _strip = new ReadoutStrip(Items, this);

        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TickInterval,
        };
        _tick.Tick += (_, _) => Refresh();

        // A monitor arriving or leaving is a burst of events, and the work areas are
        // half-rearranged in the middle of it. Claim the strip once, after the noise.
        _displaySettle = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300),
        };
        _displaySettle.Tick += (_, _) =>
        {
            _displaySettle.Stop();
            Reserve();
        };

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;

        var style = NativeMethods.GetWindowLong(_handle, NativeMethods.GwlExstyle);
        NativeMethods.SetWindowLong(_handle, NativeMethods.GwlExstyle,
            style | NativeMethods.WsExNoactivate | NativeMethods.WsExToolwindow);

        HwndSource.FromHwnd(_handle)?.AddHook(WndProc);

        // WM_DISPLAYCHANGE, below, covers monitors arriving and leaving. This covers
        // the changes that move no pixels: a scale factor edited in Settings, or the
        // monitors reordered in the arrangement, either of which can leave the strip
        // claimed on the wrong screen. Static event, so it is given back on close.
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _watchingDisplays = true;

        Register();
        Refresh();
        _tick.Start();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _tick.Stop();
        _displaySettle.Stop();

        if (_watchingDisplays)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _watchingDisplays = false;
        }

        Unregister();
        _sampler.Stop();
    }

    /// <summary>Raised on SystemEvents' own thread, so it has to come back to this one.</summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(DisplaysChanged));

    private void DisplaysChanged()
    {
        _displaySettle.Stop();
        _displaySettle.Start();
    }

    private void Register()
    {
        if (_registered) return;

        _callbackMessage = NativeMethods.RegisterWindowMessage("IsletMenuBar_" + Environment.ProcessId);

        var data = new NativeMethods.AppBarData
        {
            cbSize = Marshal.SizeOf<NativeMethods.AppBarData>(),
            hWnd = _handle,
            uCallbackMessage = _callbackMessage,
        };

        if (NativeMethods.SHAppBarMessage(NativeMethods.AbmNew, ref data) == IntPtr.Zero)
        {
            Log.Write("Menu bar: Windows refused the appbar registration");
            return;
        }

        _registered = true;
        Reserve();
        Log.Write("Menu bar registered");
    }

    /// <summary>
    /// Claims the strip across the top of the chosen monitor. Windows may hand back a
    /// different rectangle than the one asked for — another appbar may already hold
    /// that edge — so the window is placed where Windows says, not where we wanted.
    ///
    /// Safe to call again at any time: re-reserving is how the bar follows a monitor
    /// being unplugged, a resolution change and a new choice on the settings page.
    /// </summary>
    private void Reserve()
    {
        if (!_registered) return;

        var screen = Screens.Resolve(_settings.MenuBarDisplay);
        if (screen is null) return;

        NoteWhichScreen(screen);

        // The height is in device-independent units and the appbar rectangle is in
        // physical pixels, so the scale that converts between them has to be the one
        // belonging to the monitor being claimed — not the one this window happens to
        // be sitting on while the claim is made. On a 150% external screen beside a
        // 125% laptop panel, the window's own scale makes the strip a fifth too short
        // and leaves a gap that maximised windows never cover.
        var height = (int)Math.Round(BarHeight * screen.Scale);

        _reservedHeight = BarHeight;
        _reservedDisplay = _settings.MenuBarDisplay;

        var data = new NativeMethods.AppBarData
        {
            cbSize = Marshal.SizeOf<NativeMethods.AppBarData>(),
            hWnd = _handle,
            uEdge = NativeMethods.AbeTop,
            rc = new NativeMethods.Rect
            {
                left = screen.Bounds.Left,
                top = screen.Bounds.Top,
                right = screen.Bounds.Right,
                bottom = screen.Bounds.Top + height,
            },
        };

        // The rectangle is what tells Windows which monitor the strip is being taken
        // from; there is no separate monitor argument. A rectangle on the secondary
        // screen reserves space on the secondary screen.
        _ = NativeMethods.SHAppBarMessage(NativeMethods.AbmQuerypos, ref data);
        data.rc.bottom = data.rc.top + height;
        _ = NativeMethods.SHAppBarMessage(NativeMethods.AbmSetpos, ref data);

        var before = VisualTreeHelper.GetDpi(this).DpiScaleX;
        PlaceOn(screen, data.rc);

        // Crossing to a monitor with a different scale changes this window's DPI
        // inside PlaceOn, after the arithmetic in there has already run with the old
        // one. Once is enough: the second pass moves nothing.
        if (Math.Abs(VisualTreeHelper.GetDpi(this).DpiScaleX - before) > 0.001)
            PlaceOn(screen, data.rc);
    }

    /// <summary>
    /// Puts the window over the rectangle Windows accepted.
    ///
    /// The move has to happen in physical pixels first. WPF converts Left and Top with
    /// the DPI of the monitor the window is on at that moment, so setting them to
    /// figures worked out for another monitor's scale lands the bar in the wrong
    /// place — and a menu bar that does not cover the space it reserved is worse than
    /// one that was never there.
    /// </summary>
    private void PlaceOn(ScreenInfo screen, NativeMethods.Rect rect)
    {
        if (_handle != IntPtr.Zero && !Screens.WindowIsOn(_handle, screen))
            Screens.MoveWindowTo(_handle, screen);

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        Left = rect.left / scaleX;
        Top = rect.top / scaleY;
        Width = (rect.right - rect.left) / scaleX;
        Height = (rect.bottom - rect.top) / scaleY;
    }

    /// <summary>
    /// A line in the log when the chosen monitor goes missing, and another when it
    /// comes back. The setting is left alone either way: it is the only record of
    /// where the user wanted the bar, and unplugging a dock must not erase it.
    /// </summary>
    private void NoteWhichScreen(ScreenInfo screen)
    {
        var wanted = _settings.MenuBarDisplay;
        var fallback = !string.IsNullOrEmpty(wanted) &&
                       !string.Equals(screen.Id, wanted, StringComparison.OrdinalIgnoreCase);

        if (fallback == _onFallbackScreen) return;
        _onFallbackScreen = fallback;

        Log.Write(fallback
            ? "Menu bar: the chosen display is not attached, falling back to " + screen.Label
            : "Menu bar: the chosen display is back, moving to " + screen.Label);
    }

    private void Unregister()
    {
        if (!_registered) return;

        var data = new NativeMethods.AppBarData
        {
            cbSize = Marshal.SizeOf<NativeMethods.AppBarData>(),
            hWnd = _handle,
        };

        _ = NativeMethods.SHAppBarMessage(NativeMethods.AbmRemove, ref data);
        _registered = false;
        Log.Write("Menu bar removed, screen space returned");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmDisplayChange = 0x007E;
        const int WmDpiChanged = 0x02E0;
        const int WmDeviceChange = 0x0219;
        const int DbtDevnodesChanged = 0x0007;

        // Windows tells appbars when the taskbar moves, the resolution changes or a
        // full-screen app takes over. Re-reserving is the only way to stay correct.
        if (msg == (int)_callbackMessage &&
            (wParam.ToInt32() == NativeMethods.AbnPoschanged ||
             wParam.ToInt32() == NativeMethods.AbnFullscreenapp))
        {
            Reserve();
            handled = true;
            return IntPtr.Zero;
        }

        // Something was plugged in or pulled out. Windows broadcasts this to
        // every top-level window, which is what lets the USB readout be
        // event-driven instead of re-walking the device tree on a timer. The
        // sampler only marks the list stale here; the walk happens on its
        // background pass, because this arrives in bursts as one device
        // enumerates its interfaces.
        if (msg == WmDeviceChange && wParam.ToInt32() == DbtDevnodesChanged) _sampler.InvalidateUsb();

        // A monitor arriving or leaving, or this one being rescaled. Left unhandled on
        // purpose: WPF needs WM_DPICHANGED itself to re-scale what is on the bar.
        if (msg is WmDisplayChange or WmDpiChanged) DisplaysChanged();

        return IntPtr.Zero;
    }

    /// <summary>
    /// Called when the settings window saves. The readouts are read from the
    /// options inside Refresh and follow on their own, but the tick rate, the
    /// height and the monitor are all decided outside it, so they are applied here.
    /// </summary>
    public void ApplySettings()
    {
        // Re-read rather than trust a shared instance: the settings page owns its
        // own copy and saves it to disk, which is the one place both sides agree.
        _options = MenuBarOptions.Load(_settings);

        _tick.Interval = TickInterval;

        // Only when the strip itself would be different. Re-reserving makes every
        // top-level window on the desktop re-lay-out, so doing it because somebody
        // ticked "show the battery" would be an expensive way to change nothing.
        if (BarHeight != _reservedHeight ||
            !string.Equals(_settings.MenuBarDisplay, _reservedDisplay, StringComparison.Ordinal))
        {
            Reserve();
        }

        Refresh();
    }

    /// <summary>
    /// One tick: sample the machine, work out what that means, and hand the list
    /// to the strip. Nothing in here knows what a readout looks like and nothing
    /// in here reads a sensor — both of those are somebody else's file, which is
    /// what makes the interesting half of this module testable without a screen.
    /// </summary>
    private void Refresh()
    {
        LogoPanel.Visibility = _options.ShowLogo ? Visibility.Visible : Visibility.Collapsed;

        var sample = _sampler.Sample(_options);
        var items = Readouts.Build(sample, _options);

        // Game mode is not a sensor reading, so it is not a readout: it is a
        // badge that is either on the bar or not. It goes in front of the run.
        if (GameMode.IsActive)
        {
            var withBadge = new List<ReadoutItem>(items.Count + 1)
            {
                new(
                    Kind: ReadoutKind.Game,
                    Label: string.Empty,
                    Text: "GAME",
                    Fraction: null,
                    Band: Band.Medium,
                    ShowValue: true,
                    ShowBar: false,
                    Tooltip: "Game mode is on"),
            };

            withBadge.AddRange(items);
            items = withBadge;
        }

        _strip ??= new ReadoutStrip(Items, this);
        _strip.Update(items, _options);

        // The 12 either side, the mark, and some air between it and the readouts.
        var room = Width - 24 - (_options.ShowLogo ? LogoPanel.ActualWidth + 16 : 0);
        if (room <= 0) return;

        var missing = _strip.Fit(room);
        LogoPanel.ToolTip = missing == 0 ? null
            : missing == 1 ? "1 readout does not fit on this screen"
            : $"{missing} readouts do not fit on this screen";
    }
}


internal static partial class NativeMethods
{
    internal const int GwlExstyle = -20;
    internal const int WsExToolwindow = 0x00000080;
    internal const int WsExNoactivate = 0x08000000;

    internal const uint AbmNew = 0x00000000;
    internal const uint AbmRemove = 0x00000001;
    internal const uint AbmQuerypos = 0x00000002;
    internal const uint AbmSetpos = 0x00000003;

    internal const int AbeTop = 1;
    internal const int AbnPoschanged = 0x00000001;
    internal const int AbnFullscreenapp = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AppBarData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public int uEdge;
        public Rect rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr SHAppBarMessage(uint dwMessage, ref AppBarData pData);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessage(string lpString);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    internal static partial int GetWindowLong(IntPtr hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static partial int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
