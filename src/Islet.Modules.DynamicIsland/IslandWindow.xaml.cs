// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

public partial class IslandWindow : Window
{
    private const double CollapsedWidth = 196;
    private const double CollapsedHeight = 34;
    private const double ExpandedWidth = 440;

    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer? _hideWatch;
    private readonly Settings _settings;
    private bool _isExpanded;
    private bool _mediaReady;
    private bool _mediaAsked;
    private bool _isHidden;
    private DateTime _pointerLeftAt = DateTime.MaxValue;

    public IslandWindow(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;

        InitializeComponent();

        if (!_settings.IslandShowSystemStats)
            StatsRow.Visibility = Visibility.Collapsed;

        // Once a second is enough for a clock and two meters, and it keeps the module
        // close to free when nobody is looking at it. CPU usage is a rate, so the
        // sample has to keep happening even while the island is collapsed.
        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _tick.Tick += (_, _) => Refresh();

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _tick.Stop();
            _hideWatch?.Stop();
        };

        Shell.MouseEnter += (_, _) => SetExpanded(true);
        Shell.MouseLeave += (_, _) => SetExpanded(false);

        PrevButton.Click += (_, _) => RunMediaCommand(NowPlaying.Previous);
        PlayButton.Click += (_, _) => RunMediaCommand(NowPlaying.TogglePlayPause);
        NextButton.Click += (_, _) => RunMediaCommand(NowPlaying.Next);

        if (_settings.IslandAutoHide)
        {
            // The island cannot receive MouseEnter while it is off-screen, so a hook
            // or a poll is the only way back. Polling the cursor five times a second
            // is far cheaper than a global mouse hook, and cannot wedge other apps
            // the way a slow hook callback can.
            _hideWatch = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(200),
            };
            _hideWatch.Tick += (_, _) => CheckPointer();
        }
    }

    private double ExpandedHeight
    {
        get
        {
            var height = _settings.IslandShowSystemStats ? 158d : 124d;
            if (FanLine.Visibility == Visibility.Visible) height += 22;
            if (MediaRow.Visibility == Visibility.Visible) height += 62;
            return height;
        }
    }

    /// <summary>
    /// Opens the island without a mouse, for screenshots and for checking the
    /// expanded layout. Set by the hidden <c>--expanded</c> switch; hovering still
    /// works normally afterwards.
    /// </summary>
    public bool StartExpanded { get; init; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyWindowStyles();
        Reposition();
        Refresh();
        _tick.Start();

        ApplyReadoutVisibility();

        if (_hideWatch is not null)
        {
            _pointerLeftAt = DateTime.UtcNow;
            _hideWatch.Start();
        }

        if (StartExpanded)
        {
            SetExpanded(true);

            // The meters cannot size themselves until the panel has been laid out
            // once, so the first real reading has to wait for that to happen.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Refresh));
        }
    }

    /// <summary>
    /// WS_EX_NOACTIVATE and WS_EX_TOOLWINDOW.
    ///
    /// Without NOACTIVATE, hovering the island steals focus from whatever the user is
    /// typing into — intolerable for something that sits permanently on top.
    /// TOOLWINDOW keeps it out of Alt+Tab.
    /// </summary>
    private void ApplyWindowStyles()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        const int GwlExStyle = -20;
        const int WsExNoActivate = 0x08000000;
        const int WsExToolWindow = 0x00000080;

        var style = NativeMethods.GetWindowLong(handle, GwlExStyle);
        NativeMethods.SetWindowLong(handle, GwlExStyle, style | WsExNoActivate | WsExToolWindow);
    }

    /// <summary>
    /// Places the window against the chosen screen edge. SystemParameters works in
    /// device-independent units, which is what Left and Top want, so this lands
    /// correctly on a scaled display without any arithmetic of our own.
    /// </summary>
    public void Reposition()
    {
        var screenWidth = SystemParameters.PrimaryScreenWidth;
        var workingHeight = SystemParameters.WorkArea.Height;
        var margin = Math.Max(0, _settings.IslandMargin);

        switch (_settings.IslandAnchor)
        {
            case IslandAnchor.TopLeft:
                Shell.HorizontalAlignment = HorizontalAlignment.Left;
                Shell.VerticalAlignment = VerticalAlignment.Top;
                Left = margin;
                Top = 0;
                break;

            case IslandAnchor.TopRight:
                Shell.HorizontalAlignment = HorizontalAlignment.Right;
                Shell.VerticalAlignment = VerticalAlignment.Top;
                Left = screenWidth - Width - margin;
                Top = 0;
                break;

            case IslandAnchor.BottomCentre:
                Shell.HorizontalAlignment = HorizontalAlignment.Center;
                Shell.VerticalAlignment = VerticalAlignment.Bottom;
                Left = (screenWidth - Width) / 2;
                Top = workingHeight - Height - margin;
                break;

            case IslandAnchor.TopCentre:
            default:
                Shell.HorizontalAlignment = HorizontalAlignment.Center;
                Shell.VerticalAlignment = VerticalAlignment.Top;
                Left = (screenWidth - Width) / 2;
                Top = margin;
                break;
        }
    }

    private void SetExpanded(bool expand)
    {
        if (_isExpanded == expand) return;
        _isExpanded = expand;

        if (expand) EnsureNowPlaying();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(expand ? 260 : 200);

        Shell.BeginAnimation(WidthProperty, new DoubleAnimation
        {
            To = expand ? ExpandedWidth : CollapsedWidth,
            Duration = duration,
            EasingFunction = ease,
        });

        Shell.BeginAnimation(HeightProperty, new DoubleAnimation
        {
            To = expand ? ExpandedHeight : CollapsedHeight,
            Duration = duration,
            EasingFunction = ease,
        });

        // The corner radius follows the height, so the pill stays a pill and the panel
        // becomes a rounded rectangle rather than a stadium with odd ends.
        Shell.BeginAnimation(Border.CornerRadiusProperty, new CornerRadiusAnimation
        {
            To = new CornerRadius(expand ? 26 : 17),
            Duration = duration,
            EasingFunction = ease,
        });

        Fade(Collapsed, expand ? 0 : 1, expand ? 90 : 220, delay: expand ? 0 : 80);
        Fade(Expanded, expand ? 1 : 0, expand ? 200 : 90, delay: expand ? 70 : 0);
    }

    private static void Fade(UIElement element, double to, int ms, int delay)
    {
        if (to > 0) element.Visibility = Visibility.Visible;

        var animation = new DoubleAnimation
        {
            To = to,
            Duration = TimeSpan.FromMilliseconds(ms),
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };

        if (to == 0)
        {
            animation.Completed += (_, _) =>
            {
                if (element.Opacity == 0) element.Visibility = Visibility.Collapsed;
            };
        }

        element.BeginAnimation(OpacityProperty, animation);
    }

    private void Refresh()
    {
        RefreshClock();
        RefreshBattery();
        if (_settings.IslandShowSystemStats) RefreshStats();
        RefreshNowPlaying();
        RefreshFans();
    }

    /// <summary>
    /// Fan speeds, if the elevated helper is running. Silent when it is not —
    /// there is nothing useful to say to someone who declined the prompt beyond
    /// what the settings window already says.
    /// </summary>
    private void RefreshFans()
    {
        if (!_settings.ShowFans || !Sensors.IsRunning)
        {
            FanLine.Visibility = Visibility.Collapsed;
            return;
        }

        var reading = Sensors.Read();
        if (reading is null || (!reading.HasFans && reading.ThermalZoneC is null))
        {
            FanLine.Visibility = Visibility.Collapsed;
            return;
        }

        var parts = new List<string>(3);

        if (reading.Fan1Rpm is > 0 && reading.Fan2Rpm is > 0)
            parts.Add($"Fans {reading.Fan1Rpm} / {reading.Fan2Rpm} rpm");
        else if (reading.Fan1Rpm is > 0)
            parts.Add($"Fan {reading.Fan1Rpm} rpm");

        if (reading.ThermalZoneC is { } celsius)
            parts.Add($"{celsius:F0} °C");

        if (reading.MaxFan == true) parts.Add("max");

        FanLine.Text = string.Join("   ·   ", parts);
        FanLine.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Asks Windows for the media session, but only once the island has been opened
    /// and only if the media row is wanted.
    ///
    /// Reaching for the session manager loads the WinRT projection — 24 MB of
    /// Microsoft.Windows.SDK.NET.dll — and the row it feeds exists only while the
    /// island is expanded. It used to happen at startup, so a machine whose owner
    /// never pointed at the island, or had the row switched off, carried it all day
    /// for nothing. The cost of waiting is that the row fills a beat after the first
    /// hover rather than instantly.
    /// </summary>
    private void EnsureNowPlaying()
    {
        if (_mediaAsked || !_settings.IslandShowMedia) return;

        _mediaAsked = true;
        _ = InitialiseNowPlayingAsync();
    }

    /// <summary>
    /// Asks Windows for the media session once, in the background, so the island
    /// stays responsive instead of waiting on WinRT.
    /// </summary>
    private async Task InitialiseNowPlayingAsync()
    {
        // This runs detached from the UI, so an exception here has nowhere to surface:
        // without the catch, a failure to load the WinRT projections would be a task
        // nobody awaits and a log file with nothing in it. Which is exactly what
        // happened the first time.
        try
        {
            if (!NowPlaying.IsSupported)
            {
                Log.Write("Now playing: not supported on this build of Windows");
                return;
            }

            _mediaReady = await NowPlaying.InitialiseAsync().ConfigureAwait(true);
            Log.Write($"Now playing: {(_mediaReady ? "ready" : "unavailable")}");

            if (_mediaReady) Refresh();
        }
        catch (Exception ex)
        {
            Log.Write($"Now playing failed to start: {ex}");
            _mediaReady = false;
        }
    }

    private void RefreshNowPlaying()
    {
        if (!_mediaReady || !_settings.IslandShowMedia)
        {
            ShowMediaRow(false);
            PillPlaying.Visibility = Visibility.Collapsed;
            return;
        }

        var track = NowPlaying.Read();

        if (!track.HasTrack)
        {
            ShowMediaRow(false);
            PillPlaying.Visibility = Visibility.Collapsed;
            return;
        }

        TrackTitle.Text = track.Title;
        TrackArtist.Text = string.IsNullOrWhiteSpace(track.Artist) ? "Unknown artist" : track.Artist;

        // Pause glyph while playing, play glyph while paused: the button shows what
        // pressing it will do, which is the convention everywhere else.
        // Segoe's icon font, matching the glyphs set in XAML. The Unicode transport
        // characters render as boxed symbols in most UI fonts.
        PlayButton.Content = track.State == PlaybackState.Playing ? "" : "";

        PillPlaying.Visibility = track.State == PlaybackState.Playing
            ? Visibility.Visible
            : Visibility.Collapsed;

        ShowMediaRow(true);
    }

    private void ShowMediaRow(bool show)
    {
        var wanted = show ? Visibility.Visible : Visibility.Collapsed;
        if (MediaRow.Visibility == wanted) return;

        MediaRow.Visibility = wanted;

        // The panel is a different height now. If it is open, grow or shrink it
        // rather than leaving the content clipped or floating in empty space.
        if (_isExpanded)
        {
            Shell.BeginAnimation(HeightProperty, new DoubleAnimation
            {
                To = ExpandedHeight,
                Duration = TimeSpan.FromMilliseconds(200),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        }
    }

    /// <summary>
    /// Every readout can be switched off on its own. Someone who wants nothing but a
    /// clock should not have to turn the whole island off to get one.
    /// </summary>
    private void ApplyReadoutVisibility()
    {
        static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

        PillClock.Visibility = Show(_settings.IslandShowClock);
        PillBatteryIcon.Visibility = Show(_settings.IslandShowBattery);
        PillBattery.Visibility = Show(_settings.IslandShowBattery);

        BigClock.Visibility = Show(_settings.IslandShowClock);
        BigDate.Visibility = Show(_settings.IslandShowClock && _settings.IslandShowDate);
        BigBattery.Visibility = Show(_settings.IslandShowBattery);
        BigBatteryDetail.Visibility = Show(_settings.IslandShowBattery);

        StatsRow.Visibility = Show(_settings.IslandShowSystemStats);

        // Turning the row on from the settings page while the island is open should
        // fill it there and then, not on the next hover.
        if (_isExpanded) EnsureNowPlaying();
    }

    /// <summary>
    /// Auto-hide. The island slides away after a quiet moment and comes back when
    /// the pointer reaches the screen edge it lives on.
    /// </summary>
    private void CheckPointer()
    {
        if (!NativeMethods.GetCursorPos(out var point)) return;

        // GetCursorPos is in physical pixels; everything in WPF here is in DIUs, so
        // the comparison has to happen in one of them. Converting the island's
        // rectangle is cheaper than converting the pointer every tick.
        var source = PresentationSource.FromVisual(this);
        var scale = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        if (scale <= 0) scale = 1.0;

        var cursorX = point.X / scale;
        var cursorY = point.Y / scale;

        var shellLeft = Left + (Width - Shell.ActualWidth) / 2;
        var shellRight = shellLeft + Shell.ActualWidth;

        // While hidden, the target is a strip at the screen edge roughly as wide as
        // the island. Aiming at a 2-pixel sliver would be miserable, so the strip is
        // taller than what is visible.
        const double RevealDepth = 6;
        var atTop = _settings.IslandAnchor != IslandAnchor.BottomCentre;

        var inX = cursorX >= shellLeft - 20 && cursorX <= shellRight + 20;
        var inY = _isHidden
            ? (atTop ? cursorY <= RevealDepth : cursorY >= SystemParameters.PrimaryScreenHeight - RevealDepth)
            : cursorY >= Top && cursorY <= Top + Shell.ActualHeight + 4;

        var pointerIsHere = inX && inY;

        if (pointerIsHere)
        {
            _pointerLeftAt = DateTime.MaxValue;
            if (_isHidden) SetHidden(false);
            return;
        }

        if (_isExpanded) { _pointerLeftAt = DateTime.MaxValue; return; }

        if (_pointerLeftAt == DateTime.MaxValue) _pointerLeftAt = DateTime.UtcNow;

        var quietFor = DateTime.UtcNow - _pointerLeftAt;
        if (!_isHidden && quietFor.TotalSeconds >= Math.Max(0.5, _settings.IslandAutoHideDelay))
            SetHidden(true);
    }

    private void SetHidden(bool hide)
    {
        if (_isHidden == hide) return;
        _isHidden = hide;

        // Leave a couple of pixels showing. Something to aim at beats a cold edge.
        var hiddenOffset = Shell.ActualHeight - 2;
        var target = _settings.IslandAnchor == IslandAnchor.BottomCentre
            ? (hide ? hiddenOffset : 0)
            : (hide ? -hiddenOffset : 0);

        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(hide ? 240 : 170),
            EasingFunction = new CubicEase { EasingMode = hide ? EasingMode.EaseIn : EasingMode.EaseOut },
        });
    }

    private void RunMediaCommand(Action command)
    {
        if (!_mediaReady) return;

        command();

        // Reflect the new state without waiting a whole second for the next tick.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
        {
            await Task.Delay(180).ConfigureAwait(true);
            RefreshNowPlaying();
        }));
    }

    private void RefreshClock()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;

        var format = (_settings.IslandUse24Hour, _settings.IslandShowSeconds) switch
        {
            (true, true) => "HH:mm:ss",
            (true, false) => "HH:mm",
            (false, true) => "h:mm:ss tt",
            (false, false) => "h:mm tt",
        };

        PillClock.Text = now.ToString(format, culture);
        BigClock.Text = now.ToString(format, culture);
        BigDate.Text = now.ToString("dddd, d MMMM", culture);
    }

    private void RefreshBattery()
    {
        var battery = Power.Read();

        if (!battery.HasBattery)
        {
            PillBatteryIcon.Text = "⚡";
            PillBattery.Text = "AC";
            BigBattery.Text = "Mains";
            BigBatteryDetail.Text = "No battery detected";
            return;
        }

        PillBattery.Text = $"{battery.PercentRemaining}%";
        PillBatteryIcon.Text = battery.IsCharging ? "⚡" : "▮";
        BigBattery.Text = $"{battery.PercentRemaining}%";

        BigBatteryDetail.Text = battery switch
        {
            { IsCharging: true } => "Charging",
            { Source: PowerSource.Mains } => "Plugged in",
            { TimeRemaining: { } left } => $"{(int)left.TotalHours}h {left.Minutes:00}m left",
            _ => "On battery",
        };

        PillBatteryIcon.Foreground = battery.PercentRemaining switch
        {
            <= 10 => Brushes.Salmon,
            <= 25 => Brushes.Khaki,
            _ => Brushes.PaleGreen,
        };
    }

    private void RefreshStats()
    {
        var stats = SystemStats.Read();

        CpuValue.Text = $"{stats.CpuPercent:0}%";
        MemoryValue.Text = $"{SystemStats.FormatBytes(stats.MemoryUsedBytes)} of " +
                           $"{SystemStats.FormatBytes(stats.MemoryTotalBytes)}";

        SetBar(CpuBar, CpuTrack, stats.CpuPercent);
        SetBar(MemoryBar, MemoryTrack, stats.MemoryPercent);

        // Orange above 85%, so a pegged CPU is noticeable without reading the number.
        CpuBar.Background = stats.CpuPercent >= 85
            ? new SolidColorBrush(Color.FromRgb(0xFB, 0x92, 0x3C))
            : new SolidColorBrush(Color.FromRgb(0x7D, 0xD3, 0xFC));
    }

    /// <summary>
    /// The meters are only laid out once the panel has been shown, so a zero-width
    /// track means "not measured yet" rather than "nothing to draw".
    /// </summary>
    private static void SetBar(FrameworkElement bar, FrameworkElement track, double percent)
    {
        var available = track.ActualWidth;
        if (available <= 0) return;

        bar.Width = Math.Clamp(percent / 100.0, 0, 1) * available;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        // Swallow the click. The island is a readout, not a button — yet.
        e.Handled = true;
    }
}

/// <summary>
/// WPF has no managed equivalent for these, and the suite deliberately takes no
/// NuGet dependency for four lines of interop.
/// </summary>
internal static partial class NativeMethods
{
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    internal static partial int GetWindowLong(IntPtr hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static partial int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out Point point);
}

/// <summary>
/// WPF ships animations for double, colour, thickness and a dozen other types, but
/// not for CornerRadius, so the island's shape could not be animated without this.
/// </summary>
public class CornerRadiusAnimation : AnimationTimeline
{
    public override Type TargetPropertyType => typeof(CornerRadius);

    public static readonly DependencyProperty FromProperty =
        DependencyProperty.Register(nameof(From), typeof(CornerRadius?), typeof(CornerRadiusAnimation));

    public static readonly DependencyProperty ToProperty =
        DependencyProperty.Register(nameof(To), typeof(CornerRadius?), typeof(CornerRadiusAnimation));

    public static readonly DependencyProperty EasingFunctionProperty =
        DependencyProperty.Register(nameof(EasingFunction), typeof(IEasingFunction), typeof(CornerRadiusAnimation));

    public CornerRadius? From
    {
        get => (CornerRadius?)GetValue(FromProperty);
        set => SetValue(FromProperty, value);
    }

    public CornerRadius? To
    {
        get => (CornerRadius?)GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    public IEasingFunction? EasingFunction
    {
        get => (IEasingFunction?)GetValue(EasingFunctionProperty);
        set => SetValue(EasingFunctionProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new CornerRadiusAnimation();

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue,
                                           AnimationClock animationClock)
    {
        ArgumentNullException.ThrowIfNull(animationClock);

        var from = From ?? (CornerRadius)defaultOriginValue;
        var to = To ?? (CornerRadius)defaultDestinationValue;

        var progress = animationClock.CurrentProgress ?? 0;
        if (EasingFunction is { } easing) progress = easing.Ease(progress);

        return new CornerRadius(
            Lerp(from.TopLeft, to.TopLeft, progress),
            Lerp(from.TopRight, to.TopRight, progress),
            Lerp(from.BottomRight, to.BottomRight, progress),
            Lerp(from.BottomLeft, to.BottomLeft, progress));
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
