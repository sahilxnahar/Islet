// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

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
    private IntPtr _handle = IntPtr.Zero;
    private bool _registered;
    private uint _callbackMessage;

    private int BarHeight => (int)Math.Clamp(_settings.MenuBarHeight, 20, 60);

    /// <summary>
    /// How often to re-read and repaint. Clamped: below a second the repaint cost
    /// climbs for a readout nobody can follow, and above ten it stops being live.
    /// </summary>
    private TimeSpan TickInterval =>
        TimeSpan.FromSeconds(Math.Clamp(_settings.MenuBarUpdateSeconds, 1, 10));

    public MenuBarWindow(Settings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        InitializeComponent();
        Height = BarHeight;

        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TickInterval,
        };
        _tick.Tick += (_, _) => Refresh();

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

        Register();
        Refresh();
        _tick.Start();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _tick.Stop();
        Unregister();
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
    /// Claims the strip. Windows may hand back a different rectangle than the one
    /// asked for — another appbar may already hold the top edge — so the window is
    /// placed where Windows says, not where we wanted.
    /// </summary>
    private void Reserve()
    {
        if (!_registered) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var height = (int)Math.Round(BarHeight * dpi.DpiScaleY);

        var data = new NativeMethods.AppBarData
        {
            cbSize = Marshal.SizeOf<NativeMethods.AppBarData>(),
            hWnd = _handle,
            uEdge = NativeMethods.AbeTop,
            rc = new NativeMethods.Rect
            {
                left = 0,
                top = 0,
                right = NativeMethods.GetSystemMetrics(NativeMethods.SmCxscreen),
                bottom = height,
            },
        };

        _ = NativeMethods.SHAppBarMessage(NativeMethods.AbmQuerypos, ref data);
        data.rc.bottom = data.rc.top + height;
        _ = NativeMethods.SHAppBarMessage(NativeMethods.AbmSetpos, ref data);

        Left = data.rc.left / dpi.DpiScaleX;
        Top = data.rc.top / dpi.DpiScaleY;
        Width = (data.rc.right - data.rc.left) / dpi.DpiScaleX;
        Height = (data.rc.bottom - data.rc.top) / dpi.DpiScaleY;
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
        // Windows tells appbars when the taskbar moves, the resolution changes or a
        // full-screen app takes over. Re-reserving is the only way to stay correct.
        if (msg == (int)_callbackMessage &&
            (wParam.ToInt32() == NativeMethods.AbnPoschanged ||
             wParam.ToInt32() == NativeMethods.AbnFullscreenapp))
        {
            Reserve();
            handled = true;
        }

        return IntPtr.Zero;
    }

    private static Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;


    /// <summary>
    /// Called when the settings window saves. Only the tick rate needs acting on:
    /// every other readout is read from settings inside Refresh, so it follows on
    /// its own at the next tick.
    /// </summary>
    public void ApplySettings()
    {
        _tick.Interval = TickInterval;
        Refresh();
    }
    private void Refresh()
    {
        var s = _settings;
        var now = DateTime.Now;

        LogoPanel.Visibility = If(s.MenuBarShowLogo);

        ClockText.Visibility = If(s.MenuBarShowClock);
        if (s.MenuBarShowClock)
        {
            ClockText.Text = now.ToString(
                s.MenuBarUse24Hour ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);
        }

        DateText.Visibility = If(s.MenuBarShowDate);
        if (s.MenuBarShowDate) DateText.Text = now.ToString("ddd d MMM", CultureInfo.CurrentCulture);

        CpuLabel.Visibility = If(s.MenuBarShowCpu);
        CpuText.Visibility = If(s.MenuBarShowCpu);
        MemoryLabel.Visibility = If(s.MenuBarShowMemory);
        MemoryText.Visibility = If(s.MenuBarShowMemory);

        if (s.MenuBarShowCpu || s.MenuBarShowMemory)
        {
            var stats = SystemStats.Read();
            CpuText.Text = stats.CpuPercent.ToString("0", CultureInfo.CurrentCulture) + "%";
            MemoryText.Text = stats.MemoryPercent.ToString("0", CultureInfo.CurrentCulture) + "%";
        }

        DiskLabel.Visibility = If(s.MenuBarShowDisk);
        DiskText.Visibility = If(s.MenuBarShowDisk);
        if (s.MenuBarShowDisk)
        {
            var disk = DiskAndNetwork.Disk();
            DiskText.Text = disk.TotalBytes == 0
                ? "—"
                : SystemStats.FormatBytes(disk.FreeBytes) + " free";
        }

        NetLabel.Visibility = If(s.MenuBarShowNetwork);
        NetText.Visibility = If(s.MenuBarShowNetwork);
        if (s.MenuBarShowNetwork)
        {
            var net = DiskAndNetwork.Network();
            NetText.Text = "↓ " + DiskAndNetwork.FormatRate(net.DownBytesPerSecond) +
                           "  ↑ " + DiskAndNetwork.FormatRate(net.UpBytesPerSecond);
        }

        BatteryText.Visibility = If(s.MenuBarShowBattery);
        if (s.MenuBarShowBattery)
        {
            var battery = Power.Read();
            BatteryText.Text = battery.PercentRemaining.ToString(CultureInfo.CurrentCulture) + "%" +
                               (battery.IsCharging ? " ⚡" : string.Empty);
        }

        GameLabel.Visibility = If(GameMode.IsActive);

        var fans = s.MenuBarShowFans && Sensors.IsRunning ? Sensors.Read() : null;
        if (fans is not null && (fans.HasFans || fans.ThermalZoneC is not null))
        {
            var rpm = fans.Fan1Rpm is > 0 && fans.Fan2Rpm is > 0
                ? Math.Max(fans.Fan1Rpm.Value, fans.Fan2Rpm.Value)
                : fans.Fan1Rpm ?? 0;

            FanText.Text = rpm > 0 && fans.ThermalZoneC is { } c
                ? string.Create(CultureInfo.CurrentCulture, $"{rpm} rpm  {c:F0}°")
                : rpm > 0
                    ? rpm.ToString(CultureInfo.CurrentCulture) + " rpm"
                    : string.Create(CultureInfo.CurrentCulture, $"{fans.ThermalZoneC:F0}°");

            FanText.Visibility = Visibility.Visible;
        }
        else
        {
            FanText.Visibility = Visibility.Collapsed;
        }
    }
}

internal static partial class NativeMethods
{
    internal const int GwlExstyle = -20;
    internal const int WsExToolwindow = 0x00000080;
    internal const int WsExNoactivate = 0x08000000;

    internal const int SmCxscreen = 0;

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

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    internal static partial int GetWindowLong(IntPtr hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static partial int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
