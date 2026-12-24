// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.DynamicIsland;

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Nothing ever disposes a WPF Window. Closed is the real teardown hook and it " +
                    "disposes the watchers; making the island IDisposable would add a method no " +
                    "caller exists to call. Same reasoning as App, which carries the same suppression.")]
public partial class IslandWindow : Window
{
    private const double CollapsedWidth = 196;
    private const double CollapsedHeight = 34;
    private const double ExpandedWidth = 440;

    /// <summary>
    /// The notice pill: wider and a little taller than the clock pill, and nowhere
    /// near the expanded panel. Big enough for a filename and a size on two lines,
    /// small enough that it is still obviously the island and not a dialog box.
    /// </summary>
    private const double NoticeWidth = 340;
    private const double NoticeHeight = 46;

    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer? _hideWatch;
    private readonly DispatcherTimer _displaySettle;
    private readonly Settings _settings;
    private bool _isExpanded;
    private bool _mediaReady;
    private bool _mediaAsked;
    private bool _isHidden;
    private bool _watchingDisplays;
    private bool _onFallbackScreen;
    private DateTime _pointerLeftAt = DateTime.MaxValue;

    /// <summary>True while the island is holding the keyboard on purpose.</summary>
    private bool _hasKeyboard;

    /// <summary>Where the keyboard goes back to when the island lets go of it.</summary>
    private IntPtr _returnFocusTo;

    /// <summary>What was playing when the media row was last announced.</summary>
    private string _announcedTrack = "";

    /// <summary>
    /// The level meter, the bars it feeds, and the timer that joins them. All three
    /// are null until the first time music plays while the island is open, and the
    /// timer is stopped the moment either of those stops being true.
    /// </summary>
    private AudioLevelMeter? _meter;
    private LevelBars? _bars;
    private DispatcherTimer? _levelTimer;
    private Border[]? _barShapes;

    /// <summary>
    /// Readings of exact silence that mean the meter has lost its device rather
    /// than that the music is quiet. Three seconds of them, at whatever rate the
    /// bars are running.
    /// </summary>
    private int _silenceLimit = 30;

    /// <summary>
    /// The island's own settings file, for the two things in the media row that can
    /// be switched off. Read once, off the UI thread, beside the media session.
    /// </summary>
    private IslandExtrasOptions? _mediaOptions;

    /// <summary>The two watchers, or null until three seconds after the island appears.</summary>
    private IslandExtras? _extras;

    /// <summary>What the island is saying right now, if anything.</summary>
    private IslandNotice? _notice;

    /// <summary>
    /// A countdown that something else spoke over. It comes back when the other notice
    /// goes, if there is any of it left.
    /// </summary>
    private IslandNotice? _interrupted;

    /// <summary>
    /// The island's own drop shadow, kept so it can be taken off entirely in high
    /// contrast rather than drawn at an opacity of nought. The palette does set that
    /// opacity to nought, but an effect at zero opacity is still a render pass over
    /// a bitmap the size of the island plus its blur, every frame of every move, for
    /// nothing.
    /// </summary>
    private readonly Effect? _shadow;

    /// <summary>True while this window is listening for the system theme changing.</summary>
    private bool _watchingContrast;

    /// <summary>Built the first time a notice arrives, which on most machines is never.</summary>
    private DispatcherTimer? _noticeTimer;

    /// <summary>
    /// What a timer module last said it was doing. A value, not a handle: the island
    /// draws it and cannot ask the timer anything. Idle on a machine where nobody has
    /// started a focus block, which is the island exactly as it was before.
    /// </summary>
    private IslandTimerState _timer = IslandTimerState.Idle;

    /// <summary>
    /// What the time readout was last named, so the name is rewritten when the minute
    /// changes rather than every second. A screen reader re-reads a control whose name
    /// moves under it, and a countdown with a new name every second is a radio station.
    /// </summary>
    private string _timerSpoken = "";

    /// <summary>
    /// The one read of <c>island-extras.json</c>, shared by everything in here that
    /// needs it. The media row asks for it on the first hover and the timer asks for
    /// it the first time a block starts; whichever is first pays, and the file is read
    /// once per island either way.
    /// </summary>
    private Task<IslandExtrasOptions>? _optionsLoad;

    public IslandWindow(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;

        InitializeComponent();

        // Before anything can take it away. ApplyMaterial puts it back — from
        // OnLoaded, not from here: an init property is assigned after the constructor
        // body has run, so anything in here that reads one reads its default.
        _shadow = Shell.Effect;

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

        // Plugging a monitor in is not one event, it is a burst of them, and the work
        // areas are wrong in the middle of it — the taskbar has not finished moving
        // and an appbar's strip has not been handed back yet. Waiting for the noise to
        // stop and placing once is both calmer and more likely to be right.
        _displaySettle = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300),
        };
        _displaySettle.Tick += (_, _) =>
        {
            _displaySettle.Stop();
            Reposition();
        };

        Loaded += OnLoaded;
        Closed += OnClosed;

        Shell.MouseEnter += (_, _) => SetExpanded(true);

        // The pointer leaving does not close a panel the keyboard is in. Both can be
        // on the island at once, and whichever leaves first should not shut it on
        // the other.
        Shell.MouseLeave += (_, _) => { if (!_hasKeyboard) SetExpanded(false); };

        // The summary is composed when focus arrives rather than every second. A
        // name that changes under a screen reader's feet is a name it reads again,
        // and a clock with seconds would mean reading the island out once a second.
        Shell.GotKeyboardFocus += (_, _) => DescribeIsland();

        PreviewKeyDown += OnKeyDown;

        // Something else took the foreground. Let go rather than fight it, and do
        // not drag the keyboard back to where it just came from.
        Deactivated += (_, _) => ReleaseKeyboard(restoreForeground: false);

        PrevButton.Click += (_, _) => RunMediaCommand(NowPlaying.Previous);
        PlayButton.Click += (_, _) => RunMediaCommand(NowPlaying.TogglePlayPause);
        NextButton.Click += (_, _) => RunMediaCommand(NowPlaying.Next);

        ShowButton.Click += (_, _) => ActOnNotice(reveal: true);
        OpenButton.Click += (_, _) => ActOnNotice(reveal: false);

        // IslandSurface is static, so this is a subscription to something that
        // outlives the window. OnClosed takes it back off again: the island is
        // rebuilt every time its settings are applied, and a handler left behind
        // would pin a dead window — and every window before it — for the life of
        // the process.
        IslandSurface.Changed += OnSurfaceChanged;
        TakeSurface();

        // The same bargain as IslandSurface above: static, so it outlives this window,
        // so OnClosed has to take the handlers off again or every island ever built
        // stays alive for the life of the process.
        IslandTimer.Changed += OnTimerChanged;
        IslandTimer.Announced += OnTimerAnnounced;

        PomodoroPrimary.Click += (_, _) => IslandTimer.Send(
            _timer.IsRunning && !_timer.IsPaused ? IslandTimerCommand.Pause : IslandTimerCommand.StartOrResume);

        PomodoroSkip.Click += (_, _) => IslandTimer.Send(IslandTimerCommand.Skip);
        PomodoroStop.Click += (_, _) => IslandTimer.Send(IslandTimerCommand.Stop);
        PomodoroNext.Click += (_, _) => IslandTimer.ShowNext();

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
            // Every number below came off `harness measure`, which lays the panel out
            // against an unconstrained height and prints what it wants. Each is the
            // measurement rounded up to a whole pixel, and the panel as a whole ends
            // up one to three pixels looser than it strictly needs — enough that a
            // font metric moving under a Windows update does not clip the last line,
            // and not enough to read as a gap. They were eight to sixteen pixels
            // loose before, which is why the panel used to look like text floating in
            // a box rather than text in a box the right size for it.
            //
            // Re-run `harness measure` after touching any spacing in this panel. It
            // fails if a claim is under the measurement or more than three over.
            var height = _settings.IslandShowSystemStats ? 146d : 100d;
            if (FanLine.Visibility == Visibility.Visible) height += 23;
            if (MediaRow.Visibility == Visibility.Visible) height += 56;

            // The elapsed/remaining line, when the player publishes a timeline.
            // Inside the media row's block rather than beside it: it cannot be on
            // screen without the row, and the two grow together.
            if (ProgressRow.Visibility == Visibility.Visible) height += 22;

            // The focus timer, when one is running or waiting to be started. Two
            // numbers rather than one: the running row carries a progress bar and
            // the idle row is a label and a button, and the difference is the bar
            // plus the eight above it. Both came off `harness measure`.
            if (PomodoroRow.Visibility == Visibility.Visible) height += _timer.IsRunning ? 57 : 47;

            // Whatever another module put in the slot, plus the margin above it. The
            // panel is told how tall it is rather than measuring it: a measure pass
            // taken while the open animation is running returns a part-way number and
            // the island settles to the wrong size.
            if (ExtraSlot.Visibility == Visibility.Visible) height += IslandSurface.PanelHeight + 16;

            // The notice row, when the island is saying something and somebody has
            // pointed at it while it is. A fixed number for the same reason as the
            // rest: it is two lines of text and a pair of buttons, and measuring it
            // mid-animation returns a part-way answer.
            if (NoticeRow.Visibility == Visibility.Visible) height += 56;

            // The high contrast hairline is two pixels rather than one, and the
            // border is drawn inside the shell, so the panel has two pixels less to
            // live in than it asked for. Give them back rather than clip the bottom
            // line of whatever happens to be last.
            if (HighContrast) height += 2;

            return height;
        }
    }

    /// <summary>
    /// Opens the island without a mouse, for screenshots and for checking the
    /// expanded layout. Set by the hidden <c>--expanded</c> switch; hovering still
    /// works normally afterwards.
    /// </summary>
    public bool StartExpanded { get; init; }

    /// <summary>
    /// The island's own settings, supplied rather than read from
    /// <c>%APPDATA%\Islet\island-extras.json</c>. For the harness only.
    ///
    /// The same bargain <see cref="StartExpanded"/> makes. The alternative is a
    /// harness that writes the user's real settings file to turn a row on and then
    /// has to put it back, which is a worse thing to do to somebody's machine than
    /// one more init property.
    /// </summary>
    internal IslandExtrasOptions? MediaOptions { get; init; }

    /// <summary>
    /// Opens or closes the island as a pointer arriving or leaving would, for the
    /// harness only.
    ///
    /// The island exposes no UI Automation expand pattern, so there is no way to
    /// drive this transition from outside the process — which means the one piece of
    /// the island most worth looking at frame by frame is the one piece no script can
    /// reach. This is the smallest hole that lets the harness photograph it: the same
    /// call the MouseEnter handler makes, and nothing else.
    /// </summary>
    internal void DriveExpanded(bool expand) => SetExpanded(expand);

    /// <summary>
    /// Makes the island believe high contrast is on or off, for the harness only.
    ///
    /// High contrast is a machine-wide setting with no per-window form, so the only
    /// honest way to check what the island does under it is to turn it on for the
    /// whole desktop — which, on a machine several people and several sessions are
    /// using, is not a thing to do to look at a pill. This lets the material be
    /// photographed on its own. It does not change what colours the palette resolves
    /// to, so a picture taken this way shows the right structure in the wrong
    /// colours, and is worth exactly that much.
    /// </summary>
    internal bool? ContrastOverride { get; init; }

    /// <summary>Whether to draw the island the way high contrast needs it drawn.</summary>
    private bool HighContrast => ContrastOverride ?? SystemParameters.HighContrast;

    /// <summary>
    /// What <see cref="ExpandedHeight"/> believes the panel is, for the harness to
    /// check against what the panel actually measures.
    /// </summary>
    internal double DeclaredHeight => ExpandedHeight;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyWindowStyles();
        ApplyMaterial();
        EnsureWindowFits();
        WatchDisplays();
        Reposition();
        Refresh();
        _tick.Start();

        ApplyReadoutVisibility();

        // A block may already be running: this window is rebuilt whenever the island's
        // settings are applied, and the timer belongs to its module rather than to any
        // window, so it carries straight on across the rebuild.
        _timer = IslandTimer.State;
        ApplyTimer();

        if (_hideWatch is not null)
        {
            _pointerLeftAt = DateTime.UtcNow;
            _hideWatch.Start();
        }

        // The two watchers. Constructing this costs nothing and starting it is
        // queued for three seconds from now, so neither the settings file nor the
        // device list is touched anywhere near the number in the startup log.
        _extras = new IslandExtras(Dispatcher, ShowNotice, () => _settings.IslandUse24Hour);
        _extras.StartLater();

        if (StartExpanded)
        {
            SetExpanded(true);

            // The meters cannot size themselves until the panel has been laid out
            // once, so the first real reading has to wait for that to happen.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Refresh));
        }
    }

    /// <summary>
    /// Hands the island to the keyboard, and remembers where to hand it back.
    ///
    /// The island is a hover target, and a hover target that can be focused is a
    /// window that steals the keyboard out of whatever is being typed into. So it
    /// stays unfocusable until somebody asks for it by name — the
    /// <c>island.focus</c> shortcut, which ships bound to nothing. There is no safe
    /// way to make this automatic: anything that gives a permanently topmost window
    /// the keyboard without being asked is a regression for everybody.
    ///
    /// Pressing the shortcut again while the island already has the keyboard puts
    /// focus back on the summary rather than toggling it away — the way back out is
    /// Escape, which is also what returns the keyboard to where it came from.
    /// </summary>
    public void TakeKeyboard()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        if (_hasKeyboard) { FocusSummary(); return; }

        // Whatever the person was in before this. Taking the keyboard and not
        // giving it back is worse than never being reachable.
        var previous = NativeMethods.GetForegroundWindow();
        _returnFocusTo = previous == handle ? IntPtr.Zero : previous;

        _hasKeyboard = true;

        // NOACTIVATE comes off for exactly as long as somebody is using the island,
        // and goes back on the moment they leave. While it is off the island is an
        // ordinary window that can be activated; while it is on — which is all the
        // rest of the time — it cannot take focus from anything.
        SetNoActivate(handle, on: false);

        if (_isHidden) SetHidden(false);
        SetExpanded(true);

        // A ring somebody can see. Keyboard-only is not the same as blind.
        Shell.SetResourceReference(Border.BorderBrushProperty, "Accent");

        Activate();

        // A request, not an instruction. Windows grants it to the process that
        // received the last input event, which is this one: the hot key that got
        // here was the last thing pressed. If it is ever refused anyway the island
        // is still expanded and still usable with the mouse, and the log says why
        // the keyboard did not arrive — which is the question somebody would
        // otherwise have no way to answer.
        if (!NativeMethods.SetForegroundWindow(handle))
            Log.Write("island: Windows refused the foreground for island.focus");

        // The panel is visible from here, but it has not been through a layout pass,
        // so the buttons inside it are not yet placed. Focus after one.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusSummary));
    }

    /// <summary>
    /// Gives the keyboard back and makes the island unfocusable again.
    /// </summary>
    /// <param name="restoreForeground">
    /// True when the person left on purpose — Escape — and the window they came from
    /// should get the keyboard back. False when something else took the foreground
    /// already, where putting it back would be taking it from whoever has it now.
    /// </param>
    private void ReleaseKeyboard(bool restoreForeground)
    {
        if (!_hasKeyboard) return;
        _hasKeyboard = false;

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) SetNoActivate(handle, on: true);

        // The ring comes off and the island goes back to whatever edge its theme
        // says it has, which in high contrast is not the same brush.
        ApplyMaterial();

        if (!Shell.IsMouseOver) SetExpanded(false);

        // Let go inside the window first, or WPF leaves a focus ring on a window
        // nobody is looking at any more.
        FocusManager.SetFocusedElement(this, null);
        Keyboard.ClearFocus();

        var back = _returnFocusTo;
        _returnFocusTo = IntPtr.Zero;

        if (!restoreForeground || back == IntPtr.Zero || !NativeMethods.IsWindow(back)) return;

        NativeMethods.SetForegroundWindow(back);
    }

    private void FocusSummary()
    {
        if (!_hasKeyboard) return;

        DescribeIsland();
        Shell.Focus();
        Keyboard.Focus(Shell);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.Key != Key.Escape || !_hasKeyboard) return;

        e.Handled = true;
        ReleaseKeyboard(restoreForeground: true);
    }

    private static void SetNoActivate(IntPtr handle, bool on)
    {
        const int GwlExStyle = -20;
        const int WsExNoActivate = 0x08000000;

        var style = NativeMethods.GetWindowLong(handle, GwlExStyle);
        NativeMethods.SetWindowLong(handle, GwlExStyle,
            on ? style | WsExNoActivate : style & ~WsExNoActivate);
    }

    /// <summary>
    /// The whole island in one sentence, for the one tab stop that is the island
    /// itself. Read when focus arrives, so it is current when it is heard.
    /// </summary>
    private void DescribeIsland()
    {
        var parts = new List<string>(5) { "Dynamic Island" };

        void Add(UIElement element, string? text)
        {
            if (element.Visibility != Visibility.Visible) return;
            if (!string.IsNullOrWhiteSpace(text)) parts.Add(text);
        }

        Add(BigClock, AutomationProperties.GetName(BigClock));
        Add(BigDate, AutomationProperties.GetName(BigDate));
        Add(BigBattery, AutomationProperties.GetName(BigBattery));
        Add(BigBatteryDetail, AutomationProperties.GetName(BigBatteryDetail));
        Add(StatsRow, AutomationProperties.GetName(CpuValue));
        Add(StatsRow, AutomationProperties.GetName(MemoryValue));
        Add(FanLine, AutomationProperties.GetName(FanLine));
        Add(MediaRow, AutomationProperties.GetName(TrackTitle));
        Add(ProgressRow, AutomationProperties.GetName(ElapsedText));
        Add(ProgressRow, AutomationProperties.GetName(RemainingText));
        Add(PomodoroRow, AutomationProperties.GetName(PomodoroTime));

        parts.Add("Press Escape to go back.");

        AutomationProperties.SetName(Shell, string.Join(". ", parts));
    }

    /// <summary>
    /// Says a live region has changed, for the two things on the island that change
    /// on their own and are worth hearing about: a notice, and a new track.
    ///
    /// Not the clock, the meters or the fans. Polite still means "at the next gap",
    /// and a gap arrives often enough that a once-a-second region would talk over
    /// everything else on the machine all day.
    /// </summary>
    private static void Announce(UIElement element)
    {
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;

        var peer = UIElementAutomationPeer.FromElement(element)
                   ?? UIElementAutomationPeer.CreatePeerForElement(element);

        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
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
    /// Decides what the island is made of, which is a different question in high
    /// contrast than it is in either of the other two themes.
    ///
    /// Everything that gives the island depth — the shadow under it, the lighter
    /// band along its top edge, the hairline that is a fifth of the way to white —
    /// works by being barely there. That is exactly the set of things a high contrast
    /// theme exists to remove: somebody who has turned it on has said that they
    /// cannot reliably see barely-there, and a floating pill whose entire edge is a
    /// 14%-alpha line is a window with no visible boundary at all. So in high
    /// contrast all three go, and in their place the island gets a two-pixel border
    /// in the theme's own text colour — guaranteed by the theme to contrast with the
    /// surface behind it, which is more than can be said for any colour this module
    /// could pick.
    ///
    /// The border colour is GlassInk rather than a system brush named here, so it is
    /// still the palette's decision and still swaps with the palette.
    /// </summary>
    private void ApplyMaterial()
    {
        var contrast = HighContrast;

        Sheen.Visibility = contrast ? Visibility.Collapsed : Visibility.Visible;
        Shell.Effect = contrast ? null : _shadow;
        Shell.BorderThickness = new Thickness(contrast ? 2 : 1);

        SizeLayers();

        // Not while the keyboard is on the island: the focus ring owns the border
        // for as long as it is up, and TakeKeyboard put it there.
        if (_hasKeyboard) return;

        Shell.SetResourceReference(Border.BorderBrushProperty, contrast ? "GlassInk" : "GlassBorder");
    }

    /// <summary>
    /// Pins each of the three content layers to the size of the state it belongs to.
    ///
    /// None of them fills the shell, because the shell is a moving target: a layer
    /// that fills it re-lays-itself-out on every frame of every open and close, so
    /// the clock and the battery drift apart as the pill widens, the panel's two
    /// columns shuffle as it narrows, and anything with an ellipsis flickers in and
    /// out of having one. Pinned, they sit still and are revealed or covered over by
    /// a shape moving past them, which is both what it should look like and the
    /// cheaper of the two — a fixed-size layer measures once.
    ///
    /// Worked out here rather than typed into the XAML because the three widths are
    /// the three shape constants minus the hairline and minus each layer's own
    /// margin, and three numbers that have to agree with five others are three
    /// numbers that will eventually not.
    /// </summary>
    private void SizeLayers()
    {
        var edges = Shell.BorderThickness.Left + Shell.BorderThickness.Right;
        var rims = Shell.BorderThickness.Top + Shell.BorderThickness.Bottom;

        static double Inner(double outer, double border, double near, double far) =>
            Math.Max(0, outer - border - near - far);

        Collapsed.Width = Inner(CollapsedWidth, edges, Collapsed.Margin.Left, Collapsed.Margin.Right);
        Collapsed.Height = Inner(CollapsedHeight, rims, Collapsed.Margin.Top, Collapsed.Margin.Bottom);

        Notice.Width = Inner(NoticeWidth, edges, Notice.Margin.Left, Notice.Margin.Right);
        Notice.Height = Inner(NoticeHeight, rims, Notice.Margin.Top, Notice.Margin.Bottom);

        // The panel's height is the one thing here that is not fixed: it is whatever
        // its rows add up to, and ExpandedHeight is the shell catching up with it.
        Expanded.Width = Inner(ExpandedWidth, edges, Expanded.Margin.Left, Expanded.Margin.Right);
    }

    /// <summary>
    /// High contrast can be switched on while Islet is running — it has a keyboard
    /// shortcut of its own, and somebody turning it on in a hurry is the likeliest
    /// moment of all for it to matter. SystemParameters raises this from whichever
    /// thread the setting change arrived on, so it goes back to this one first.
    /// </summary>
    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(SystemParameters.HighContrast)) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            ApplyMaterial();
            EnsureWindowFits();
        }));
    }

    /// <summary>
    /// Listens for the display configuration changing, by both of the routes Windows
    /// offers, because neither one covers the other.
    ///
    /// WM_DISPLAYCHANGE is broadcast to top-level windows when a monitor arrives,
    /// leaves or changes resolution. DisplaySettingsChanged also fires for changes
    /// that move no pixels around — a scale factor edited in Settings, monitors
    /// swapped in the arrangement — which a window can otherwise sleep through.
    /// WM_DPICHANGED is the third: the island's own monitor being rescaled under it.
    ///
    /// Both are cheap and the handler is debounced, so hearing one twice costs
    /// nothing. Missing one leaves the island on the wrong screen until something
    /// else happens to move it.
    /// </summary>
    private void WatchDisplays()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        HwndSource.FromHwnd(handle)?.AddHook(WndProc);

        // SystemEvents is a static event: a window that subscribes and never lets go
        // is a window that is never collected. The island is rebuilt every time its
        // settings are applied, so that would be a leak with a counter on it.
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _watchingDisplays = true;

        // Static for the same reason and with the same consequence: unsubscribed in
        // OnClosed, or every island this process ever built stays alive.
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
        _watchingContrast = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        // Applying the island's settings closes this window and opens another. If
        // the keyboard was in here when that happened it has to go somewhere, and
        // the window it came from is the only sensible answer.
        ReleaseKeyboard(restoreForeground: true);

        _tick.Stop();
        _hideWatch?.Stop();
        _displaySettle.Stop();
        _noticeTimer?.Stop();

        // The level meter holds a COM object on the audio endpoint. The island is
        // rebuilt every time its settings are applied, so a forgotten one would be
        // a reference on an endpoint per visit to the settings page.
        _levelTimer?.Stop();
        _meter?.Dispose();
        _meter = null;

        // The watchers belong to the window, so they go with it. Both hold a
        // dispatcher timer and one holds a FileSystemWatcher, and the island is
        // rebuilt every time its settings are applied — a forgotten one would mean
        // a second folder watcher per visit to the settings page.
        _extras?.Dispose();
        _extras = null;

        // Icons are GDI-backed. Dropping the references here is what lets them go
        // when this window does, rather than whenever the finaliser gets round to it.
        NoticeIcon.Source = null;
        RowIcon.Source = null;

        IslandSurface.Changed -= OnSurfaceChanged;
        IslandTimer.Changed -= OnTimerChanged;
        IslandTimer.Announced -= OnTimerAnnounced;
        IslandTimer.ShowFirst();

        // Hand the borrowed content back before this window goes. A UIElement has one
        // visual parent, so leaving it attached here would stop the next island from
        // ever being able to show it — the failure looks like the slot silently
        // emptying itself the first time the island settings are applied.
        ExtraSlot.Content = null;
        PillSlot.Content = null;
        IslandSurface.SetExpanded(false);

        if (_watchingContrast)
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
            _watchingContrast = false;
        }

        if (!_watchingDisplays) return;

        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _watchingDisplays = false;
    }

    private void OnSurfaceChanged(object? sender, EventArgs e) => TakeSurface();

    /// <summary>
    /// Takes whatever is in the shared slot and puts it in the panel.
    ///
    /// Empty is the normal case — nothing is in the slot unless a module has put
    /// something there — so the row is collapsed rather than hidden, and an island
    /// with no watch is exactly the island that was here before.
    /// </summary>
    private void TakeSurface()
    {
        var panel = IslandSurface.Panel;

        ExtraSlot.Content = panel;
        ExtraSlot.Visibility = panel is null ? Visibility.Collapsed : Visibility.Visible;

        PillSlot.Content = IslandSurface.Pill;

        EnsureWindowFits();

        // The panel is a different height now, so an island that is already open has
        // to grow or shrink to fit rather than clip what it was just handed.
        if (!_isExpanded) return;

        Shell.BeginAnimation(HeightProperty, new DoubleAnimation
        {
            To = ExpandedHeight,
            Duration = ShapeDuration(Move.Settling),
            EasingFunction = ShapeEase(Move.Settling),
        });
    }

    /// <summary>
    /// Keeps the window itself tall enough to hold whatever the panel has grown to.
    ///
    /// The window is deliberately larger than the island ever gets and its background
    /// is null, so the extra is invisible and takes no hit tests — but it is a hard
    /// ceiling all the same, and a panel taller than it is simply clipped off. The
    /// 260 it was built with fits the island's own content and nothing more; the slot
    /// and the notice row both push past it.
    /// </summary>
    private void EnsureWindowFits()
    {
        var wanted = Math.Max(260, ExpandedHeight + 40);
        if (Math.Abs(Height - wanted) <= 0.5) return;

        Height = wanted;

        // A taller window anchored to the bottom of the screen starts higher up, so
        // where it sits has to be worked out again — but not before the window
        // exists, where there is no handle to move and OnLoaded will place it anyway.
        if (IsLoaded) Reposition();
    }

    /// <summary>
    /// SystemEvents raises this on its own thread, not the one the window lives on,
    /// so everything it leads to has to be marshalled back.
    /// </summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(DisplaysChanged));

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmDisplayChange = 0x007E;
        const int WmDpiChanged = 0x02E0;

        if (msg is WmDisplayChange or WmDpiChanged)
        {
            // Not handled: WPF needs WM_DPICHANGED itself to re-scale the content.
            DisplaysChanged();
        }

        return IntPtr.Zero;
    }

    private void DisplaysChanged()
    {
        _displaySettle.Stop();
        _displaySettle.Start();
    }

    /// <summary>
    /// Places the window against the chosen edge of the chosen monitor.
    ///
    /// This used to read SystemParameters, which only ever describes the primary
    /// screen: correct on a laptop on its own, and stubbornly wrong on a docked one,
    /// where the island would sit on the laptop panel whatever the user picked.
    /// </summary>
    public void Reposition()
    {
        var screen = Screens.Resolve(_settings.IslandDisplay);

        // Windows knows about no monitors at all — a locked or disconnected session.
        // Leaving the window where it is beats moving it to a guess.
        if (screen is null) return;

        NoteWhichScreen(screen);

        var before = VisualTreeHelper.GetDpi(this).DpiScaleX;
        PlaceOn(screen);

        // Crossing between monitors of different scales changes this window's DPI
        // part-way through PlaceOn, and the arithmetic in there ran with the old one.
        // One repeat is enough and cannot go round again: by now the window is on the
        // target monitor, so the second pass moves nothing and the DPI holds still.
        if (Math.Abs(VisualTreeHelper.GetDpi(this).DpiScaleX - before) > 0.001)
            PlaceOn(screen);
    }

    private void PlaceOn(ScreenInfo screen)
    {
        var handle = new WindowInteropHelper(this).Handle;

        // WPF converts Left and Top to physical pixels using the DPI of the monitor
        // the window is on at that moment — not the one being aimed at. On a 125%
        // laptop next to a 150% external screen that is a fifth of the way across the
        // display out. So move the window onto the monitor first, in physical pixels,
        // and let Windows deliver WM_DPICHANGED before anything is worked out in DIUs.
        if (handle != IntPtr.Zero && !Screens.WindowIsOn(handle, screen))
            Screens.MoveWindowTo(handle, screen);

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        var screenLeft = screen.Bounds.Left / scaleX;
        var screenTop = screen.Bounds.Top / scaleY;
        var screenWidth = screen.Bounds.Width / scaleX;
        var screenHeight = screen.Bounds.Height / scaleY;

        // The bottom of the work area, not its height: with Islet's own menu bar
        // reserving a strip the work area no longer starts at the top of the screen.
        var workBottom = screen.WorkArea.Bottom / scaleY;

        var margin = Math.Max(0, _settings.IslandMargin);
        double left;
        double top;

        switch (_settings.IslandAnchor)
        {
            case IslandAnchor.TopLeft:
                Shell.HorizontalAlignment = HorizontalAlignment.Left;
                Shell.VerticalAlignment = VerticalAlignment.Top;
                left = screenLeft + margin;
                top = screenTop;
                break;

            case IslandAnchor.TopRight:
                Shell.HorizontalAlignment = HorizontalAlignment.Right;
                Shell.VerticalAlignment = VerticalAlignment.Top;
                left = screenLeft + screenWidth - Width - margin;
                top = screenTop;
                break;

            case IslandAnchor.BottomCentre:
                Shell.HorizontalAlignment = HorizontalAlignment.Center;
                Shell.VerticalAlignment = VerticalAlignment.Bottom;
                left = screenLeft + (screenWidth - Width) / 2;
                top = workBottom - Height - margin;
                break;

            case IslandAnchor.TopCentre:
            default:
                Shell.HorizontalAlignment = HorizontalAlignment.Center;
                Shell.VerticalAlignment = VerticalAlignment.Top;
                left = screenLeft + (screenWidth - Width) / 2;
                top = screenTop + margin;
                break;
        }

        // A margin large enough to push the island off the edge is the user's choice
        // to make badly, but a window nobody can reach is not something to ship.
        Left = Clamp(left, screenLeft, screenLeft + screenWidth - Width);
        Top = Clamp(top, screenTop, screenTop + screenHeight - Height);
    }

    /// <summary>Math.Clamp throws when the window is larger than the screen; here that
    /// is a small monitor, not a programming error, so the low edge wins.</summary>
    private static double Clamp(double value, double low, double high) =>
        high <= low ? low : Math.Clamp(value, low, high);

    /// <summary>
    /// Says so in the log the first time the chosen monitor turns out to be missing,
    /// and again when it comes back. The setting itself is never touched: it is the
    /// only record of where the user wants the island, and an unplugged dock must not
    /// be able to erase it.
    /// </summary>
    private void NoteWhichScreen(ScreenInfo screen)
    {
        var wanted = _settings.IslandDisplay;
        var fallback = !string.IsNullOrEmpty(wanted) &&
                       !string.Equals(screen.Id, wanted, StringComparison.OrdinalIgnoreCase);

        if (fallback == _onFallbackScreen) return;
        _onFallbackScreen = fallback;

        Log.Write(fallback
            ? "Island: the chosen display is not attached, falling back to " + screen.Label
            : "Island: the chosen display is back, moving to " + screen.Label);
    }

    private void SetExpanded(bool expand)
    {
        if (_isExpanded == expand) return;
        _isExpanded = expand;

        if (expand)
        {
            EnsureNowPlaying();

            // The timer's row is on the panel, so the switch that governs it is worth
            // having by the time the panel is open. Nothing waits on this.
            EnsureOptions();

            // Everything on the panel, brought up to date before the shape is told
            // how tall to become.
            //
            // This is what the open used to get wrong, and it is the whole of the
            // "it opens and then does something else" feeling. The rows on the panel
            // — what is playing, whether the player publishes a timeline, the fan
            // line — were only ever reconciled by the once-a-second tick. So the
            // island opened to whatever had been true up to a second ago, and then,
            // when the tick came round, a row appeared and the panel sprang open
            // again by another fifty pixels. Two moves where there should be one, and
            // the second one unprompted, a beat after the person had stopped moving
            // the mouse.
            //
            // The refresh is the same work the tick does — a clock, two counters and
            // one read of the media session — and it costs under a millisecond. The
            // guard below is so that a row appearing during it does not start its own
            // height animation a few microseconds before AnimateShell starts the real
            // one.
            _settling = true;
            try { Refresh(); }
            finally { _settling = false; }
        }

        // The bars are a thing on the expanded panel, so closing the panel stops
        // them. Not at the end of the animation — now, before it starts: the panel
        // is already on its way out and nobody is going to see the last four frames.
        else
        {
            StopLevelMeter();
            IslandTimer.ShowFirst();
        }

        // Told before the animation rather than after it, so that anything expensive
        // in the slot can start producing while the panel is still opening and have
        // something to show by the time it has.
        IslandSurface.SetExpanded(expand);

        // A notice is not taken away while somebody is reading it. The clock stops
        // on hover and starts again from the beginning on the way out, which is the
        // behaviour anyone who has ever lunged at a disappearing banner expects.
        if (_notice is not null)
        {
            // A countdown is not waiting to disappear. It is a clock, and one that
            // stopped while it was looked at would be wrong.
            if (!expand) RestartNoticeClock();
            else if (_notice.CountsDownTo is null) _noticeTimer?.Stop();
        }

        AnimateShell(expand ? Move.Opening : Move.Closing);
    }

    /// <summary>
    /// Which way the island is going, which is not the same question as where it is
    /// going. Opening, closing and changing its mind while still a pill want three
    /// different speeds and three different curves, and the shape alone cannot say
    /// which of the three is happening.
    /// </summary>
    private enum Move
    {
        /// <summary>Somebody pointed at it. Unhurried, and it settles rather than stops.</summary>
        Opening,

        /// <summary>They have gone. Quicker, and it does not bounce on the way out.</summary>
        Closing,

        /// <summary>A notice arrived or expired. A pill becoming a slightly different pill.</summary>
        Settling,
    }

    /// <summary>
    /// How long each of the three moves takes the shape, in milliseconds.
    ///
    /// Opening is nearly twice closing, and that asymmetry is the point. An island
    /// that takes as long to shut as it took to open feels like it is reluctant to
    /// let you go; one that shuts in half the time feels like it was waiting for you
    /// and has gone back to what it was doing. Most of the 340 is the settle — the
    /// shape has covered 97% of the distance by 120 ms, and everything after that is
    /// the overshoot coming back.
    /// </summary>
    private static TimeSpan ShapeDuration(Move move) => TimeSpan.FromMilliseconds(move switch
    {
        Move.Opening => 340,
        Move.Closing => 180,
        _ => 260,
    });

    /// <summary>
    /// The curve the shape travels on.
    ///
    /// Opening and settling use a damped spring, which overshoots its target by about
    /// 2% and comes back: 5 pixels on the width of the open panel, 2 on its height.
    /// It is deliberately small. A spring you can see is a toy; a spring you can only
    /// feel is the difference between a window resizing and an object moving.
    ///
    /// Closing uses a cubic ease-out instead — quick off the mark, decisive on
    /// arrival, no bounce. A pill that springs shut reads as indecision. A quartic
    /// was tried first and is too front-loaded: it had the shell 92% closed in the
    /// first third of the move, before the panel inside it had finished fading.
    /// </summary>
    private static IEasingFunction ShapeEase(Move move) => move == Move.Closing
        ? new CubicEase { EasingMode = EasingMode.EaseOut }
        : new SpringEase { Damping = 0.78, Cycles = 1 };

    /// <summary>
    /// Moves the island to whatever shape its current state calls for.
    ///
    /// Three states, not two: the pill, the open panel, and the pill saying
    /// something. This used to be the body of <see cref="SetExpanded"/> with
    /// <c>expand</c> threaded through it, which worked while there were two states
    /// and would have become a knot of conditionals at three. Here the state is read
    /// from the fields once at the top, and everything below is arithmetic.
    ///
    /// The order of events is the whole illusion: the shape goes first and alone, the
    /// old content is gone before it has travelled a fifth of the way, and the new
    /// content only begins to arrive once the shape has all but stopped. Content that
    /// fades in while the box is still moving looks like a web page loading. Content
    /// that appears in a box which has already arrived looks like the box made room
    /// for it.
    /// </summary>
    private void AnimateShell(Move move)
    {
        var duration = ShapeDuration(move);
        var ease = ShapeEase(move);

        var speaking = !_isExpanded && _notice is not null;

        var width = _isExpanded ? ExpandedWidth : speaking ? NoticeWidth : CollapsedWidth;
        var height = _isExpanded ? ExpandedHeight : speaking ? NoticeHeight : CollapsedHeight;

        // Opening, the shape goes first and the content follows it in. Closing, the
        // order is the other way about — the content leaves and then the shape closes
        // over the space — so the shell waits a moment before it starts to shrink.
        // Without that wait the panel is still a third visible while the shell has
        // narrowed past its edges, and two lines of text are sliced down both sides
        // for a frame or two. Thirty milliseconds is under two frames of lag on the
        // way out and buys the whole of it.
        var shapeDelay = TimeSpan.FromMilliseconds(move == Move.Closing ? 30 : 0);

        Shell.BeginAnimation(WidthProperty, new DoubleAnimation
        {
            To = width,
            Duration = duration,
            BeginTime = shapeDelay,
            EasingFunction = ease,
        });

        Shell.BeginAnimation(HeightProperty, new DoubleAnimation
        {
            To = height,
            Duration = duration,
            BeginTime = shapeDelay,
            EasingFunction = ease,
        });

        // The corner radius is not animated at all any more: it is bound to the
        // height, so it is exactly half of whatever the island is at this instant and
        // the shape is a true pill in every frame of the move rather than only at
        // both ends of it. See PillRadius.

        // Out fast and at once, in slowly and late. The gap between the two is what
        // stops the island ever showing a pill's clock and a panel's clock on top of
        // each other.
        var (outMs, inMs, inDelay, rise) = move switch
        {
            // By 120 ms the shape is 97% of the way there, so the panel begins to
            // arrive into a box that has effectively stopped.
            Move.Opening => (55, 190, 120, 7.0),

            // The panel is all but gone by the time the shell starts to move at all,
            // and the pill arrives into a shape that is nearly a pill again.
            Move.Closing => (45, 150, 115, 4.0),

            _ => (70, 170, 110, 4.0),
        };

        FadeTo(Collapsed, CollapsedRise, _isExpanded || speaking ? 0 : 1, outMs, inMs, inDelay, rise);
        FadeTo(Notice, NoticeRise, speaking ? 1 : 0, outMs, inMs, inDelay, rise);
        FadeTo(Expanded, ExpandedRise, _isExpanded ? 1 : 0, outMs, inMs, inDelay, rise);
    }

    private static void FadeTo(UIElement element, TranslateTransform rise, double to,
                               int outMs, int inMs, int inDelay, double distance)
    {
        if (to > 0) Arrive(element, rise, inMs, inDelay, distance);
        else Leave(element, outMs);
    }

    /// <summary>
    /// Brings content in: up a few pixels as it fades up, finishing together.
    ///
    /// The rise is small enough that nobody could describe it afterwards, which is
    /// the right size for it. Its job is to say the content was placed rather than
    /// switched on; anything far enough to notice turns a panel opening into a panel
    /// sliding, which is a different and worse effect.
    /// </summary>
    private static void Arrive(UIElement element, TranslateTransform rise, int ms, int delay, double distance)
    {
        element.Visibility = Visibility.Visible;

        var begin = TimeSpan.FromMilliseconds(delay);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        element.BeginAnimation(OpacityProperty, new DoubleAnimation
        {
            To = 1,
            Duration = TimeSpan.FromMilliseconds(ms),
            BeginTime = begin,
            EasingFunction = ease,
        });

        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
        {
            From = distance,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(ms),
            BeginTime = begin,
            EasingFunction = ease,
        });
    }

    /// <summary>
    /// Takes content away, in place and immediately. Content on its way out does not
    /// move: a thing that fades while sliding reads as two separate events.
    /// </summary>
    private static void Leave(UIElement element, int ms)
    {
        var animation = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(ms),

            // Out of the way immediately, not gradually. An ease-in here holds the
            // content at nearly full opacity for the first half of its own fade,
            // which is exactly the half the shape is moving fastest through.
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };

        animation.Completed += (_, _) =>
        {
            if (element.Opacity == 0) element.Visibility = Visibility.Collapsed;
        };

        element.BeginAnimation(OpacityProperty, animation);
    }

    /// <summary>
    /// Puts something on the island for a few seconds.
    ///
    /// Only ever called from the watchers, and always on this thread — they do their
    /// disk and device work on the thread pool and come back here before they say
    /// anything, so nothing in here has to be defensive about which thread it is on.
    ///
    /// A second notice arriving while the first is up replaces it rather than queuing
    /// behind it. The island is 340 pixels of pill, not a notification area, and the
    /// case this is being traded away — two things finishing within eight seconds of
    /// each other — is rare enough that the second one simply being the one you see
    /// is a better answer than a queue nobody asked for.
    ///
    /// Internal rather than private so the harness beside this module can put a
    /// notice up and photograph it, the same bargain <see cref="StartExpanded"/>
    /// already makes: the island has no mouse in an offscreen render, and a feature
    /// nobody can take a picture of is a feature nobody can check.
    /// </summary>
    internal void ShowNotice(IslandNotice notice)
    {
        if (_notice is { CountsDownTo: { } moment } && notice.CountsDownTo is null && moment > DateTimeOffset.Now)
            _interrupted = _notice;

        _notice = notice;
        FillNotice(notice);

        NoticeRow.Visibility = Visibility.Visible;
        EnsureWindowFits();

        // Auto-hide is a preference about an idle island, not a reason to miss the
        // one moment it has something to say.
        if (_isHidden) SetHidden(false);

        RestartNoticeClock();
        AnimateShell(Move.Settling);

        // Said out loud, politely — at the next gap rather than across a sentence.
        // A download finishing or a battery running out is the one thing here that
        // somebody who is not looking at the island needs to be told.
        Announce(_isExpanded ? RowTitle : NoticeTitle);
    }

    private void DismissNotice()
    {
        if (_notice is null) return;

        var interrupted = _interrupted;
        _interrupted = null;

        _notice = null;
        _noticeTimer?.Stop();

        if (interrupted?.CountsDownTo > DateTimeOffset.Now)
        {
            ShowNotice(interrupted);
            return;
        }

        NoticeRow.Visibility = Visibility.Collapsed;
        AnimateShell(Move.Settling);
        EnsureWindowFits();

        NoticeIcon.Source = null;
        RowIcon.Source = null;
    }

    /// <summary>
    /// Fills both copies of the notice: the one in the pill and the one in the panel.
    ///
    /// Two copies rather than one element moved between them, because a UIElement has
    /// one visual parent and moving it would mean the pill and the panel could never
    /// both be part-way through a cross-fade — which is exactly what they are for a
    /// couple of hundred milliseconds every time somebody points at the island.
    /// </summary>
    private void FillNotice(IslandNotice notice)
    {
        // One shell call against a local file, costing a millisecond or two. It is on
        // this thread because the alternative — hopping to the pool and back — would
        // show the notice without its icon and then pop the icon in a frame later,
        // which looks like a bug.
        var icon = notice.FilePath is { } path ? FileIcon.For(path) : null;
        var hasIcon = icon is not null;

        NoticeIcon.Source = icon;
        RowIcon.Source = icon;

        NoticeIcon.Visibility = RowIcon.Visibility = hasIcon ? Visibility.Visible : Visibility.Collapsed;
        NoticeGlyph.Visibility = RowGlyph.Visibility = hasIcon ? Visibility.Collapsed : Visibility.Visible;

        NoticeGlyph.Text = RowGlyph.Text = notice.Glyph;
        NoticeTitle.Text = RowTitle.Text = notice.Title;

        var detail = notice.Detail;
        var words = notice.Detail;

        if (notice.CountsDownTo is { } moment)
        {
            detail = MeetingClock.CountdownText(moment - DateTimeOffset.Now);
            words = MeetingClock.CountdownWords(moment - DateTimeOffset.Now);
        }

        NoticeDetail.Text = RowDetail.Text = detail;

        // Both lines go on the title, because the title is the live region and one
        // announcement saying the whole thing beats two saying half of it each. The
        // detail keeps its own text, so somebody reading the island line by line
        // hears the second line twice — which is the lesser of the two.
        // For a countdown it is what was true when it went up: a name that moved every
        // second would be read out every second.
        var spoken = string.IsNullOrWhiteSpace(words)
            ? notice.Title
            : $"{notice.Title}. {words}";

        AutomationProperties.SetName(NoticeTitle, spoken);
        AutomationProperties.SetName(RowTitle, spoken);

        // A battery warning has nothing to open.
        RowActions.Visibility = notice.FilePath is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RestartNoticeClock()
    {
        // Built on first use. On a machine where nothing is ever announced — which is
        // every machine until somebody turns one of the watchers on — this timer does
        // not exist.
        _noticeTimer ??= BuildNoticeTimer();

        _noticeTimer.Stop();
        _noticeTimer.Interval = _notice?.CountsDownTo > DateTimeOffset.Now ? TimeSpan.FromSeconds(1) : NoticeDuration;
        _noticeTimer.Start();
    }

    private TimeSpan NoticeDuration => _extras?.NoticeDuration ?? TimeSpan.FromSeconds(8);

    private void OnNoticeTick()
    {
        if (_noticeTimer is null || _notice?.CountsDownTo is not { } moment || _noticeTimer.Interval == NoticeDuration)
        {
            DismissNotice();
            return;
        }

        // Checked every second because this one stays up. A presentation started in the
        // last minute before a meeting should not have a pill on top of it.
        if (QuietMoment.IsNow())
        {
            _interrupted = null;
            DismissNotice();
            return;
        }

        var left = moment - DateTimeOffset.Now;
        if (left > TimeSpan.Zero)
        {
            NoticeDetail.Text = RowDetail.Text = MeetingClock.CountdownText(left);
            return;
        }

        NoticeDetail.Text = RowDetail.Text = "Starting now";

        // From here it goes away like any other notice.
        _noticeTimer.Interval = NoticeDuration;
    }

    private DispatcherTimer BuildNoticeTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        timer.Tick += (_, _) => OnNoticeTick();
        return timer;
    }

    /// <summary>
    /// Show in folder, or open.
    ///
    /// Showing is the one the island does on its own if somebody simply clicks the
    /// pill, and opening is only ever reached through a button that says "Open".
    /// That asymmetry is deliberate: the file this is about arrived from the internet
    /// minutes ago, and a readout that runs downloaded files on a stray click is not
    /// something to put on top of every window on the machine. Explorer with the file
    /// selected does everything a click could reasonably mean and nothing it could
    /// not.
    /// </summary>
    private void ActOnNotice(bool reveal)
    {
        if (_notice?.FilePath is not { } path) return;

        try
        {
            if (reveal)
            {
                // /select wants the path quoted and the comma unspaced. A Windows
                // filename cannot contain a quotation mark, so there is nothing here
                // for a filename to break out of.
                Process.Start(new ProcessStartInfo("explorer.exe")
                {
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true,
                });
            }
            else
            {
                if (!File.Exists(path))
                {
                    Log.Write($"island: '{path}' is gone, not opening it");
                    DismissNotice();
                    return;
                }

                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            // A file type with nothing registered to open it, or a user who said no
            // to the "how do you want to open this" dialog. Neither is worth more
            // than a line.
            Log.Write($"island: could not {(reveal ? "show" : "open")} '{path}': {ex.Message}");
        }

        DismissNotice();
    }

    private void Refresh()
    {
        RefreshClock();
        RefreshBattery();
        if (_settings.IslandShowSystemStats) RefreshStats();
        RefreshNowPlaying();
        RefreshFans();
        IslandTimer.Refresh();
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
        if (reading is null || (!reading.HasFanSpeeds && reading.ThermalZoneC is null))
        {
            FanLine.Visibility = Visibility.Collapsed;
            return;
        }

        var parts = new List<string>(3);

        // Written twice: once with the symbols the eye reads at a glance, once with
        // the words a screen reader can say. "rpm" and "·" and "°C" are a shrug out
        // loud, and the degree sign in particular is read as nothing at all.
        var spoken = new List<string>(3);

        if (reading is { HasFanSpeeds: true, Fan1Rpm: > 0, Fan2Rpm: > 0 })
        {
            parts.Add($"Fans {reading.Fan1Rpm} / {reading.Fan2Rpm} rpm");
            spoken.Add($"Fans {reading.Fan1Rpm} and {reading.Fan2Rpm} revolutions per minute");
        }
        else if (reading is { HasFanSpeeds: true, Fan1Rpm: > 0 })
        {
            parts.Add($"Fan {reading.Fan1Rpm} rpm");
            spoken.Add($"Fan {reading.Fan1Rpm} revolutions per minute");
        }

        if (reading.ThermalZoneC is { } celsius)
        {
            parts.Add($"{celsius:F0} °C");
            spoken.Add($"{celsius:F0} degrees Celsius");
        }

        if (reading.MaxFan == true)
        {
            parts.Add("max");
            spoken.Add("fans at maximum");
        }

        FanLine.Text = string.Join("   ·   ", parts);
        AutomationProperties.SetName(FanLine, string.Join(", ", spoken));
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
    /// For the harness: run the media initialisation from whatever thread the caller
    /// is on. Nothing in the app calls this. It exists so a check can ask, on purpose,
    /// the question the app once asked by accident — see the note on threading in
    /// <see cref="InitialiseNowPlayingAsync"/>.
    /// </summary>
    internal Task InitialiseNowPlayingOffThread() => InitialiseNowPlayingAsync();

    /// <summary>
    /// Asks Windows for the media session once, in the background, so the island
    /// stays responsive instead of waiting on WinRT.
    ///
    /// Nothing after an await in here may assume it is on the UI thread, which is why
    /// both of them are <c>ConfigureAwait(false)</c> and the one line that touches the
    /// window marshals for itself. Depending on the ambient SynchronizationContext to
    /// carry the continuation home is what broke: when it is absent — and whether it is
    /// depends on timing and on how the island came to be open — <c>Refresh()</c> reaches
    /// into the visual tree from the thread pool, and WPF throws from a stack that names
    /// nothing in this file. It had already run twice without complaint in the same
    /// session before it did, so a clean run proves nothing here.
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

            // Its own copy of the island's settings file rather than a reach into
            // IslandExtras, which starts three seconds after the island and may not
            // have read it yet when somebody hovers at two. It is a few hundred
            // bytes of JSON and it is read on this background thread, once.
            _mediaOptions = await OptionsAsync().ConfigureAwait(false);

            _mediaReady = await NowPlaying.InitialiseAsync().ConfigureAwait(false);
            Log.Write($"Now playing: {(_mediaReady ? "ready" : "unavailable")}");

            // The window belongs to the dispatcher, so the hop back is explicit. The
            // shutdown guard is for the island being closed — by a settings change,
            // which rebuilds it — while WinRT was still thinking.
            if (_mediaReady && !Dispatcher.HasShutdownStarted)
            {
                await Dispatcher.InvokeAsync(Refresh);
            }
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

        RefreshProgress(track);

        TrackTitle.Text = track.Title;
        TrackArtist.Text = string.IsNullOrWhiteSpace(track.Artist) ? "Unknown artist" : track.Artist;

        // Pause glyph while playing, play glyph while paused: the button shows what
        // pressing it will do, which is the convention everywhere else.
        // Segoe's icon font, matching the glyphs set in XAML. The Unicode transport
        // characters render as boxed symbols in most UI fonts.
        PlayButton.Content = track.State == PlaybackState.Playing ? "" : "";

        var playing = track.State == PlaybackState.Playing;

        // The middle of the pill belongs to the countdown while there is one. See the
        // note beside PillPlaying in the XAML.
        PillPlaying.Visibility = playing && !TimerOnPill ? Visibility.Visible : Visibility.Collapsed;

        // The button's name follows its glyph: both say what pressing it will do
        // rather than what is happening, which is the convention everywhere else.
        AutomationProperties.SetName(PlayButton, playing ? "Pause" : "Play");

        // Title and artist are two elements and one sentence. The sentence goes on
        // the title, which is the live region; the artist keeps its own text.
        var spoken = $"{(playing ? "Playing" : "Paused")}. {TrackTitle.Text} by {TrackArtist.Text}";
        AutomationProperties.SetName(TrackTitle, spoken);

        ShowMediaRow(true);
        SyncLevelMeter(playing);

        // Only when the track actually changed. RefreshNowPlaying runs once a
        // second, and a live region that fires every second is a radio station.
        if (spoken == _announcedTrack) return;

        _announcedTrack = spoken;
        Announce(TrackTitle);
    }

    /// <summary>
    /// The elapsed and remaining times, and the bar between them.
    ///
    /// Everything interesting happens in <see cref="TrackClock"/>, which is a
    /// function over the three numbers Windows gives and the clock. This part puts
    /// the answer on screen and says it in words.
    /// </summary>
    private void RefreshProgress(Track track)
    {
        if (_mediaOptions?.ShowTrackProgress != true)
        {
            ProgressRow.Visibility = Visibility.Collapsed;
            return;
        }

        var progress = TrackClock.Read(
            NowPlaying.ReadTime(),
            track.State == PlaybackState.Playing,
            DateTimeOffset.Now);

        if (progress is not { } p)
        {
            ShowProgressRow(false);
            return;
        }

        ElapsedText.Text = p.ElapsedText;
        RemainingText.Text = p.RemainingText;

        // Said in words on the figures themselves. "1:23" is read as a time of day,
        // and the minus sign on the remaining figure is read as nothing at all.
        AutomationProperties.SetName(ElapsedText, TrackProgress.Words(p.Elapsed) + " in");
        AutomationProperties.SetName(RemainingText,
            p.HasLength ? TrackProgress.Words(p.Remaining) + " left" : "");

        if (p.HasLength && ProgressTrack.ActualWidth > 0)
            ProgressBar.Width = ProgressTrack.ActualWidth * p.Fraction;
        else
            ProgressBar.Width = 0;

        // A live stream has a position and no end. The figure is real; the bar and
        // the time left would be invented, so neither is drawn.
        ProgressTrack.Visibility = p.HasLength ? Visibility.Visible : Visibility.Hidden;

        ShowProgressRow(true);
    }

    private void ShowProgressRow(bool show)
    {
        var wanted = show ? Visibility.Visible : Visibility.Collapsed;
        if (ProgressRow.Visibility == wanted) return;

        ProgressRow.Visibility = wanted;
        if (MediaRow.Visibility == Visibility.Visible) Resize();
    }

    /// <summary>
    /// Starts the level bars when there is something to show them for, and stops
    /// them dead the rest of the time.
    ///
    /// The rest of the time is nearly all of it. The bars cost a COM call every
    /// 50 ms and seven layout passes with it, and that is only worth paying while
    /// the island is open, the media row is on screen, the player is playing, and
    /// the setting is on. Any one of those going false stops the timer; the timer
    /// not running is the whole of the saving.
    /// </summary>
    private void SyncLevelMeter(bool playing)
    {
        var wanted = playing
                     && _isExpanded
                     && _mediaOptions?.ShowLevelBars == true
                     && MediaRow.Visibility == Visibility.Visible;

        if (wanted) StartLevelMeter();
        else StopLevelMeter();
    }

    private void StartLevelMeter()
    {
        if (_levelTimer?.IsEnabled == true) return;

        var hertz = Math.Clamp(_mediaOptions?.LevelBarsHertz ?? 10, 4, 30);

        _bars ??= new LevelBars(hertz);
        _meter ??= new AudioLevelMeter();
        _barShapes ??= BuildBarShapes();

        // Ten a second by default, and the frame rate is nearly the whole cost:
        // the island is a layered window, so WPF repaints all of it every frame
        // rather than the thirty-three pixels that moved. See LevelBarsHertz.
        _levelTimer ??= new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1.0 / hertz),
        };

        _silenceLimit = hertz * 3;

        _levelTimer.Tick -= OnLevelTick;
        _levelTimer.Tick += OnLevelTick;

        _bars.Reset();
        LevelRow.Visibility = Visibility.Visible;
        _levelTimer.Start();
    }

    private void StopLevelMeter()
    {
        if (_levelTimer is null && _meter is null) return;

        _levelTimer?.Stop();
        LevelRow.Visibility = Visibility.Collapsed;

        // The COM object goes too. Holding an endpoint open for the hours between
        // one listen and the next buys nothing: reopening it costs well under a
        // millisecond, and it is the only way the bars pick up a new default output
        // device after the user plugs in headphones.
        _meter?.Forget();
    }

    private void OnLevelTick(object? sender, EventArgs e)
    {
        if (_bars is null || _meter is null || _barShapes is null) return;

        _bars.Push(_meter.Read());

        // Three seconds of exact silence while something claims to be playing is
        // not a quiet passage, it is a meter watching a device nobody is listening
        // to — which is what is left after the default output changes under it.
        // Dropping the endpoint costs a fraction of a millisecond and the next tick
        // opens whatever is the default now.
        if (_bars.SilentTicks >= _silenceLimit)
        {
            _bars.ClearSilence();
            _meter.Forget();
        }

        var heights = _bars.Heights;
        for (var i = 0; i < _barShapes.Length; i++)
        {
            // Scaled, not resized. Height is a layout property: setting it twenty
            // times a second puts the whole island through measure and arrange
            // twenty times a second, and measured on this machine that alone was
            // 4.3% of a core — two thirds of everything the bars cost. A transform
            // is not a layout property, and the same movement comes out free.
            // README.md has the figures.
            //
            // The floor keeps two pixels showing, so a quiet passage leaves a row
            // of dots rather than a hole where the bars were.
            ((ScaleTransform)_barShapes[i].RenderTransform).ScaleY =
                (2 + (heights[i] * (BarHeight - 2))) / BarHeight;
        }
    }

    /// <summary>How tall a level bar is when the music is at its loudest.</summary>
    private const double BarHeight = 18;

    private Border[] BuildBarShapes()
    {
        var shapes = new Border[LevelBars.Count];

        for (var i = 0; i < shapes.Length; i++)
        {
            var bar = new Border
            {
                Width = 3,
                Height = BarHeight,
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, i == shapes.Length - 1 ? 0 : 2, 0),

                // Scaled from the bottom edge, so a bar grows upwards the way a
                // meter does rather than outwards from its middle.
                RenderTransformOrigin = new Point(0.5, 1),
                RenderTransform = new ScaleTransform(1, 2 / BarHeight),
            };

            // The theme's accent, by reference rather than by value, so the bars
            // follow a theme change like everything else on the island does.
            bar.SetResourceReference(Border.BackgroundProperty, "Accent");

            LevelRow.Children.Add(bar);
            shapes[i] = bar;
        }

        return shapes;
    }

    private void ShowMediaRow(bool show)
    {
        var wanted = show ? Visibility.Visible : Visibility.Collapsed;

        if (!show)
        {
            ProgressRow.Visibility = Visibility.Collapsed;
            StopLevelMeter();
        }

        if (MediaRow.Visibility == wanted) return;

        MediaRow.Visibility = wanted;
        Resize();
    }

    /// <summary>
    /// The panel is a different height now. If it is open, grow or shrink it rather
    /// than leaving the content clipped or floating in empty space.
    /// </summary>
    private void Resize()
    {
        if (!_isExpanded || _settling) return;

        Shell.BeginAnimation(HeightProperty, new DoubleAnimation
        {
            To = ExpandedHeight,
            Duration = ShapeDuration(Move.Settling),
            EasingFunction = ShapeEase(Move.Settling),
        });
    }

    // ---- the focus timer ----

    /// <summary>
    /// Whether the countdown is taking the middle of the collapsed pill. The pill is
    /// 196 pixels wide with a clock at one end and a battery at the other, so the one
    /// slot in the middle goes to whichever of the two things that want it was asked
    /// for on purpose.
    /// </summary>
    private bool TimerOnPill => _timer.IsRunning && !_timer.IsPaused && ShowTimer;

    /// <summary>
    /// Whether the island shows a timer at all.
    ///
    /// Until the settings file has been read, a running block shows and an idle row
    /// does not. That is the right way round for the twenty milliseconds it lasts: a
    /// countdown somebody started is worth showing before the preference about
    /// whether to offer one has arrived, and the row that merely offers can wait.
    /// </summary>
    private bool ShowTimer =>
        (IslandTimer.IsAvailable || _timer.IsRunning) &&
        (_mediaOptions is { } options ? options.ShowPomodoro : _timer.IsRunning);

    /// <summary>
    /// The one read of the island's own settings file, whoever asks for it first.
    ///
    /// Both callers are late: the media row asks on the first hover and the timer
    /// asks when a block starts. Neither is anywhere near the startup budget, and
    /// sharing the task is what keeps a machine where both happen at once from
    /// reading and parsing the same few hundred bytes twice.
    /// </summary>
    private Task<IslandExtrasOptions> OptionsAsync() =>
        _optionsLoad ??= MediaOptions is { } supplied
            ? Task.FromResult(supplied)
            : Task.Run(IslandExtrasOptions.Load);

    /// <summary>
    /// Makes sure the settings are in hand, and redraws once they are. Returns at
    /// once; nothing waits on it.
    /// </summary>
    private void EnsureOptions()
    {
        if (_mediaOptions is not null) return;

        _ = FetchOptionsAsync();
    }

    private async Task FetchOptionsAsync()
    {
        try
        {
            var options = await OptionsAsync().ConfigureAwait(false);

            // The island is rebuilt whenever its settings are applied, so the window
            // this started on may be gone by now.
            if (Dispatcher.HasShutdownStarted) return;

            await Dispatcher.InvokeAsync(() =>
            {
                _mediaOptions ??= options;
                ApplyTimer();

                // The progress row and the level bars come out of the same file, so
                // whatever it says about them lands at the same moment the timer's
                // switch does rather than on the next tick.
                if (_mediaReady) RefreshNowPlaying();
            });
        }
        catch (Exception ex)
        {
            // Detached from anything that would surface it: without this a failure
            // here is a task nobody awaits and nothing in the log.
            Log.Write($"island: could not read the island settings for the timer: {ex}");
        }
    }

    /// <summary>
    /// A timer module published a reading. Published on the UI thread by the module,
    /// so there is nothing to marshal here.
    /// </summary>
    private void OnTimerChanged(object? sender, IslandTimerState state)
    {
        var wasRunning = _timer.IsRunning;
        _timer = state;

        // The first block of a session is what makes the switch matter, so that is
        // when the file is worth reading if nothing else has read it yet.
        if (state.IsRunning && !wasRunning) EnsureOptions();

        ApplyTimer();
    }

    /// <summary>
    /// A block ended. Said on the island the same way a finished download is — the
    /// notice pill, with its own clock — rather than through a second mechanism.
    /// </summary>
    private void OnTimerAnnounced(object? sender, IslandTimerAnnouncement announcement)
    {
        if (!ShowTimer) return;

        ShowNotice(new IslandNotice(announcement.Glyph, announcement.Title, announcement.Detail));
    }

    /// <summary>
    /// Draws whatever the timer last said, in both places it appears.
    ///
    /// Called once a second while a block runs, so everything in here is a property
    /// set against a value that has usually not moved. The one expensive thing — the
    /// panel growing or shrinking — happens only when the row appears or goes away.
    /// </summary>
    private void ApplyTimer()
    {
        var show = ShowTimer;
        var state = _timer;

        // The pill carries a countdown and nothing else: no label, no buttons, and
        // nothing at all when the block is held or over. A pill that keeps saying
        // "5:00, paused" is a pill that has stopped getting out of the way.
        var onPill = TimerOnPill;

        // From ten hours the seconds would run into the battery, and nobody is counting them.
        PillTimer.Text = !onPill ? "" : state.Remaining.TotalHours >= 10 ? $"{(int)state.Remaining.TotalHours} h" : state.Clock;
        PillTimer.Visibility = PillTimerGlyph.Visibility = onPill ? Visibility.Visible : Visibility.Collapsed;

        // A break and a focus block both read as "0:58" and are opposite instructions,
        // so the pill has to say which without a word: a stopwatch in the accent for
        // work, a cup in the battery's green for a break. On a machine where the two
        // colours are indistinguishable the glyph still differs, and the expanded
        // panel says it in words.
        var working = state.Phase == IslandTimerPhase.Focus;

        // Any other timer is a bell, because a bell is what it ends in, and in neither colour.
        var other = state.Phase == IslandTimerPhase.Countdown;
        var colour = other ? "AccentAlt" : working ? "Accent" : "Good";

        PillTimerGlyph.Text = other ? "\uEA8F" : working ? "\uE916" : "\uEC32";
        PillTimerGlyph.SetResourceReference(ForegroundProperty, colour);
        PomodoroBar.SetResourceReference(BackgroundProperty, colour);

        // Only ever the countdown, and only while it is counting: the glyph beside it
        // says which kind of block without a word, and a name that changed every
        // second would be read out every second.
        AutomationProperties.SetName(PillTimer, onPill ? Spoken(state) : "");

        // The expanded row is shown for a running block, a held one, and for nothing
        // at all — because starting a block is one of the three ways in, and the
        // other two are a tray entry and a shortcut nobody has bound yet.
        var wanted = show ? Visibility.Visible : Visibility.Collapsed;
        var changed = PomodoroRow.Visibility != wanted;

        PomodoroRow.Visibility = wanted;

        if (show) FillTimerRow(state);

        // The running row is taller than the idle one, so a block starting or ending
        // resizes the panel as surely as the row appearing does.
        if (changed || _timerRowWasRunning != state.IsRunning)
        {
            _timerRowWasRunning = state.IsRunning;
            EnsureWindowFits();
            Resize();
        }
    }

    /// <summary>Whether the row was last drawn in its taller, running form.</summary>
    private bool _timerRowWasRunning;

    /// <summary>
    /// True while the panel's rows are being brought up to date for a move that is
    /// about to be started. A row appearing in here must not start a height animation
    /// of its own: the move that follows covers it, and two of them would fight.
    /// </summary>
    private bool _settling;

    private void FillTimerRow(IslandTimerState state)
    {
        var running = state.IsRunning;

        PomodoroTime.Text = running ? state.Clock : "Focus timer";
        PomodoroTime.FontSize = running ? 17 : 13;

        PomodoroPhase.Text = running
            ? state.IsPaused ? state.Label + ", held" : state.Label
            : "";

        PomodoroTrack.Visibility = running ? Visibility.Visible : Visibility.Collapsed;

        if (running && PomodoroTrack.ActualWidth > 0)
            PomodoroBar.Width = PomodoroTrack.ActualWidth * state.Fraction;
        else
            PomodoroBar.Width = 0;

        PomodoroPrimary.Content = state switch
        {
            { IsRunning: false } => "Start",
            { IsPaused: true } => "Carry on",
            _ => "Pause",
        };

        // Which timer, for one of somebody's own: "Carry on" beside a tea timer has nothing
        // to do with a focus block, and only the name says so to somebody who cannot see it.
        var countdown = state.Phase == IslandTimerPhase.Countdown;
        var whose = countdown ? ": " + state.Label : "";

        AutomationProperties.SetName(PomodoroPrimary, (PomodoroPrimary.Content as string ?? "Start") + whose);

        // Skip means "I have finished with this block, go on to the next part".
        // Meaningless with nothing running, or with nothing to go on to.
        PomodoroSkip.Visibility = state.CanSkip ? Visibility.Visible : Visibility.Collapsed;
        PomodoroStop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;

        AutomationProperties.SetName(PomodoroSkip,
            state.Phase == IslandTimerPhase.Focus ? "Skip to the break" : "Skip to the next focus block");

        AutomationProperties.SetName(PomodoroStop, countdown ? "Stop" + whose : "Stop the focus timer");

        // Only when there is another one to look at.
        PomodoroNext.Visibility = IslandTimer.Next is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(PomodoroNext,
            $"Show the next timer: {(IslandTimer.Next is { Length: > 0 } next ? next : "Focus timer")}");

        // The figure is the live region, and it is renamed only when the minute moves
        // or the phase does. The seconds are on screen for anyone watching them; a
        // name that changed with them would be read aloud once a second.
        var spoken = running
            ? Spoken(state) +
              (state.CompletedBlocks > 0 ? $". {state.CompletedBlocks} done" : "")
            : "Focus timer, not running";

        if (spoken == _timerSpoken) return;

        // With the comma for a name, because one can be the beginning of another. And the
        // offer of a focus block is worth saying to somebody who went looking for it.
        var phaseChanged = running
            ? !_timerSpoken.StartsWith(countdown ? state.Label + "," : state.Label, StringComparison.Ordinal)
            : IslandTimer.Next is not null;

        _timerSpoken = spoken;
        AutomationProperties.SetName(PomodoroTime, spoken);

        // Out loud only when the block itself changed, not every minute.
        if (phaseChanged) Announce(PomodoroTime);
    }

    private static string Spoken(IslandTimerState state)
    {
        var left = Words(state.Remaining);

        // A focus block is in minutes however long it is. A timer can be set for days.
        if (state.Phase == IslandTimerPhase.Countdown && state.Remaining.TotalMinutes > 59)
        {
            var minutes = (int)Math.Ceiling(state.Remaining.TotalMinutes);
            var hours = minutes / 60 == 1 ? "1 hour" : $"{minutes / 60} hours";
            left = minutes % 60 == 0 ? hours : $"{hours} {Words(TimeSpan.FromMinutes(minutes % 60))}";
        }

        return $"{state.Label}, {left} left";
    }

    /// <summary>
    /// A duration in words, because "18:04" is read as a time of day.
    ///
    /// Rounded up to the minute above about a minute: a screen reader user does not
    /// need "seventeen minutes and fifty-nine seconds", and "eighteen minutes" is
    /// both shorter to say and what the figure on screen is about to read.
    /// </summary>
    private static string Words(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;

        var seconds = (int)Math.Ceiling(left.TotalSeconds);

        if (seconds < 60) return seconds == 1 ? "1 second" : $"{seconds} seconds";

        var minutes = (int)Math.Ceiling(seconds / 60d);
        return minutes == 1 ? "1 minute" : $"{minutes} minutes";
    }

    /// <summary>
    /// Takes the settings again without being rebuilt.
    ///
    /// The island used to answer every settings change by closing this window and
    /// opening another one, which is a blunt instrument and visibly so: tick a box
    /// and the pill vanishes, a new one fades in somewhere, and anything that was on
    /// it — a notice half read, a focus block's countdown, the Watch module's live
    /// region — went through a teardown to come back looking the same. It also meant
    /// the one piece of the island that must not be interrupted, the timer, was
    /// interrupted by somebody looking at a checkbox; the timer survives because it
    /// belongs to its module, but the window around it did not have to be thrown away
    /// to find that out.
    ///
    /// So everything that is only about what the island draws is applied in place.
    /// Two things still want a rebuild and are left to it, because both are decided
    /// in the constructor: auto-hide, which is a timer that either exists or does
    /// not, and the two watchers, which hold a FileSystemWatcher and a device poll.
    /// </summary>
    internal void ApplyLive()
    {
        ApplyReadoutVisibility();

        // Read the island's own file again rather than trusting what is in hand: the
        // settings page has just written to it.
        _optionsLoad = null;
        _mediaOptions = null;
        EnsureOptions();
        _ = _extras?.ReloadAsync();

        _timer = IslandTimer.State;
        ApplyTimer();

        Refresh();
        Reposition();
        EnsureWindowFits();
        Resize();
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

        var screen = Screens.Resolve(_settings.IslandDisplay);
        if (screen is null) return;

        // GetCursorPos is in physical pixels; everything in WPF here is in DIUs, so
        // the comparison has to happen in one of them. Converting the island's
        // rectangle is cheaper than converting the pointer every tick.
        var source = PresentationSource.FromVisual(this);
        var scale = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        if (scale <= 0) scale = 1.0;

        // The pointer's coordinates span the whole virtual desktop; this window's do
        // not, and the two only mean the same thing on the monitor the island is on.
        // Dividing a pointer position on another screen by this screen's scale gives
        // a number that can land inside the reveal strip by arithmetic alone, so the
        // other screens are ruled out in physical pixels before anything is divided.
        var onThisScreen = screen.Bounds.Contains(point.X, point.Y);

        var cursorX = point.X / scale;
        var cursorY = point.Y / scale;

        var shellLeft = Left + (Width - Shell.ActualWidth) / 2;
        var shellRight = shellLeft + Shell.ActualWidth;

        // While hidden, the target is a strip at the screen edge roughly as wide as
        // the island. Aiming at a 2-pixel sliver would be miserable, so the strip is
        // taller than what is visible.
        const double RevealDepth = 6;
        var atTop = _settings.IslandAnchor != IslandAnchor.BottomCentre;

        var screenTop = screen.Bounds.Top / scale;
        var screenBottom = screen.Bounds.Bottom / scale;

        var inX = cursorX >= shellLeft - 20 && cursorX <= shellRight + 20;
        var inY = _isHidden
            ? (atTop ? cursorY <= screenTop + RevealDepth : cursorY >= screenBottom - RevealDepth)
            : cursorY >= Top && cursorY <= Top + Shell.ActualHeight + 4;

        var pointerIsHere = onThisScreen && inX && inY;

        if (pointerIsHere)
        {
            _pointerLeftAt = DateTime.MaxValue;
            if (_isHidden) SetHidden(false);
            return;
        }

        // Open, or saying something: either way, not a moment to slide away.
        if (_isExpanded || _notice is not null) { _pointerLeftAt = DateTime.MaxValue; return; }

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

        var clock = now.ToString(format, culture);
        var date = now.ToString("dddd, d MMMM", culture);

        PillClock.Text = clock;
        BigClock.Text = clock;
        BigDate.Text = date;

        // "2:32 PM" on its own is a number read out of context. What it is comes
        // first, the way every other readout here does it.
        AutomationProperties.SetName(PillClock, $"Time {clock}");
        AutomationProperties.SetName(BigClock, $"Time {clock}");
        AutomationProperties.SetName(BigDate, $"Date {date}");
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

            // "AC" and the lightning bolt are both unsayable, and WPF has no way to
            // keep a TextBlock out of the automation tree short of a custom peer —
            // so the icon is named instead of hidden.
            AutomationProperties.SetName(PillBatteryIcon, "Mains power");
            AutomationProperties.SetName(PillBattery, "Running on mains power");
            AutomationProperties.SetName(BigBattery, "Running on mains power");
            AutomationProperties.SetName(BigBatteryDetail, "No battery detected");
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

        var level = $"Battery {battery.PercentRemaining} percent";
        AutomationProperties.SetName(PillBattery, level);
        AutomationProperties.SetName(BigBattery, level);

        // The collapsed pill has no room for the detail line, so whether the
        // machine is charging is a thing only the icon knows. Read aloud, "▮" is
        // nothing at all; named, it is the one fact the pill was otherwise
        // keeping to itself.
        AutomationProperties.SetName(PillBatteryIcon,
            battery.IsCharging ? "Charging" : "On battery");

        // The number and the sentence are two elements, so the sentence has to say
        // what it is about: heard on its own, "2 hours 10 minutes left" of what?
        AutomationProperties.SetName(BigBatteryDetail, battery switch
        {
            { IsCharging: true } => "Charging",
            { Source: PowerSource.Mains } => "Plugged in",
            { TimeRemaining: { } left } => $"{(int)left.TotalHours} hours {left.Minutes} minutes left",
            _ => "On battery",
        });

        // Keys, not brushes: the palette underneath is exchanged when Windows
        // changes between light and dark, and a pastel green that reads well on a
        // dark pill disappears on a light one.
        PillBatteryIcon.SetResourceReference(TextBlock.ForegroundProperty, battery.PercentRemaining switch
        {
            <= 10 => "Bad",
            <= 25 => "Warn",
            _ => "Good",
        });
    }

    private void RefreshStats()
    {
        var stats = SystemStats.Read();

        CpuValue.Text = $"{stats.CpuPercent:0}%";
        MemoryValue.Text = $"{SystemStats.FormatBytes(stats.MemoryUsedBytes)} of " +
                           $"{SystemStats.FormatBytes(stats.MemoryTotalBytes)}";

        // The bars carry the word "CPU" and "Memory" beside them for the eye. The
        // number on its own carries neither, so the name says both it and its unit.
        AutomationProperties.SetName(CpuValue, $"Processor {stats.CpuPercent:0} percent in use");
        AutomationProperties.SetName(MemoryValue,
            $"Memory {SystemStats.FormatBytes(stats.MemoryUsedBytes)} in use " +
            $"of {SystemStats.FormatBytes(stats.MemoryTotalBytes)}");

        SetBar(CpuBar, CpuTrack, stats.CpuPercent);
        SetBar(MemoryBar, MemoryTrack, stats.MemoryPercent);

        // Warning colour above 85%, so a pegged CPU is noticeable without reading
        // the number.
        CpuBar.SetResourceReference(Border.BackgroundProperty,
            stats.CpuPercent >= 85 ? "Warn" : "Accent");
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

        // One exception to "the island is a readout, not a button": a click on the
        // pill while it is saying that a file arrived shows that file in Explorer.
        // In practice the pointer has already expanded the island by the time a
        // click lands, and the panel's own buttons take it — this is for the click
        // that gets there first.
        if (!_isExpanded && _notice?.FilePath is not null) ActOnNotice(reveal: true);

        // Swallow the rest. The island is a readout, not a button — yet.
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

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    /// <summary>
    /// A request, not an instruction — Windows refuses it from a process that has
    /// not had the user's attention. Both calls here are made from inside the
    /// keystroke that asked for them, which is one of the cases it allows.
    /// </summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindow(IntPtr hWnd);
}

/// <summary>
/// Turns a height into the corner radius that makes that height a pill.
///
/// Bound to the shell's own ActualHeight, so the radius is exactly half the height
/// in every frame of every move, not only at the two ends of one. A radius that is
/// anything but half the height is the single most reliable way to make a rounded
/// rectangle look wrong, and nobody can ever say why — the eye reads the straight
/// section between the two arcs even when it is one pixel long.
///
/// <see cref="Max"/> is where the shape stops being a pill. The open panel is 440
/// wide and 158 tall and a stadium that shape is a cough sweet, so the radius tops
/// out and the panel keeps ends that are round rather than semicircular.
///
/// <see cref="Inset"/> is for anything drawn inside the shell's hairline: one pixel
/// in, the radius it has to follow is one pixel smaller.
/// </summary>
public sealed class PillRadius : IValueConverter
{
    public double Max { get; set; } = 26;

    public double Inset { get; set; }

    public object Convert(object? value, Type? targetType, object? parameter, CultureInfo? culture)
    {
        // NaN before the first measure pass, which is a real value here rather than
        // an error: the island is laid out once before anything has a height.
        var height = value is double number && !double.IsNaN(number) ? number : 0;

        return new CornerRadius(Math.Clamp(height / 2 - Inset, 0, Max));
    }

    public object ConvertBack(object? value, Type? targetType, object? parameter, CultureInfo? culture) =>
        throw new NotSupportedException("The radius follows the height, never the other way about.");
}

/// <summary>
/// A damped spring, as an easing function.
///
/// WPF ships eleven easing functions and every one of them is monotonic: they can be
/// fast then slow, or slow then fast, but none of them can arrive, go slightly too
/// far and come back. That last part is most of what separates something that moves
/// from something that is merely resized, and BackEase — the one that does overshoot
/// — overshoots on a parabola, which looks like a mistake rather than a settle.
///
/// This is the textbook position of a mass on a spring released from rest:
///
///     x(t) = 1 − e^(−ζωt) · (cos ω_d t + (ζω / ω_d) · sin ω_d t)
///
/// with the frequency chosen so that <see cref="Cycles"/> whole oscillations fit in
/// the duration. That choice is what makes it usable: at t = 1 the cosine is back at
/// 1 and the remainder is e^(−ζω), which at the damping used here is four parts in
/// ten thousand. The animation lands on its target rather than a pixel short of it,
/// with no clamping and no special case at the end.
///
/// <see cref="Damping"/> sets how far it goes past. 0.78 overshoots by about 2% —
/// five pixels on the island's width — and is back inside half a pixel by the time
/// it is two thirds through. Below about 0.6 it starts to look like a toy.
///
/// EasingFunctionBase applies EaseInCore directly in EaseIn mode and mirrors it in
/// the other two, and mirroring a spring puts the wobble at the start, where it is
/// nonsense. So the mode is EaseIn and the curve below is the whole of the motion —
/// the name is a quirk of the base class, not a description.
/// </summary>
public sealed class SpringEase : EasingFunctionBase
{
    public double Damping { get; set; } = 0.78;

    public double Cycles { get; set; } = 1;

    public SpringEase() => EasingMode = EasingMode.EaseIn;

    protected override Freezable CreateInstanceCore() => new SpringEase { Damping = Damping, Cycles = Cycles };

    protected override double EaseInCore(double normalizedTime)
    {
        if (normalizedTime <= 0) return 0;
        if (normalizedTime >= 1) return 1;

        // Critically damped and beyond have no oscillation to describe, and the
        // formula below divides by zero at exactly 1. Fall back to the plain
        // exponential settle, which is what a spring that cannot overshoot does.
        var zeta = Math.Clamp(Damping, 0.05, 0.999);

        var damped = 2 * Math.PI * Math.Max(0.25, Cycles);
        var natural = damped / Math.Sqrt(1 - zeta * zeta);

        var decay = Math.Exp(-zeta * natural * normalizedTime);
        var phase = damped * normalizedTime;

        return 1 - decay * (Math.Cos(phase) + zeta * natural / damped * Math.Sin(phase));
    }
}
