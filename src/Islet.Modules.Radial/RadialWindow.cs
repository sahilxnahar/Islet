// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Radial;

/// <summary>Why the ring closed, so the module knows whether to run anything.</summary>
internal enum RadialClose
{
    Cancelled,
    Chosen,
}

/// <summary>
/// The ring itself: a layered, transparent, topmost window drawn at the pointer.
///
/// Three things decide how this is written, and all three are the brief rather
/// than taste.
///
/// **It has to be there before you have finished pressing the shortcut.** So
/// nothing is computed on the way in. The slot labels come from the saved
/// settings, not from building the palette's command list — that list reads the
/// Recycle Bin's size and the TCP table, which is tens of milliseconds and would
/// be visible. The list is built once, after a release, on the way to running
/// something. There is no fade, no scale, no transition of any kind: a window that
/// animates in is a window you wait for.
///
/// **It is software-rendered.** Layered windows always are, and the app sets
/// <c>RenderMode.SoftwareOnly</c> globally besides. So: no blur, no drop shadow, no
/// opacity animation, no effect of any kind. The ring is a dozen frozen
/// <see cref="Path"/>s built once per open; moving the pointer swaps two
/// <see cref="Brush"/>es and touches nothing else.
///
/// **Where it is empty, it is not there.** The root panel has a null background
/// rather than a transparent one, which in WPF is the difference between "paint
/// nothing" and "paint nothing but catch the mouse". Clicks between the ring and
/// the corners of the window go to whatever is underneath.
///
/// The pointer is read by polling <c>GetCursorPos</c> rather than by handling
/// mouse moves, and that is deliberate too. Selection has to keep following the
/// pointer when it has flicked right out of the window — which, with a window this
/// small and a wrist this fast, is most of the time — and the same tick is already
/// reading the keyboard to notice the chord being let go.
/// </summary>
internal sealed partial class RadialWindow : Window
{
    // ---- interop ----

    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;


    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoZOrder = 0x0004;

    private const int VkLeftButton = 0x01;
    private const int VkRightButton = 0x02;
    private const int VkEscape = 0x1B;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkAlt = 0x12;
    private const int VkLeftWindows = 0x5B;
    private const int VkRightWindows = 0x5C;

    private const uint MonitorDefaultToNearest = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int virtualKey);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static partial int SetWindowLong(IntPtr window, int index, int value);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(
        IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    // ---- layout, in device-independent units ----

    /// <summary>Thickness of the ring itself, outside the dead zone.</summary>
    private const double RingThickness = 112;

    /// <summary>Room outside the ring for the border not to be clipped.</summary>
    private const double RingMargin = 14;

    /// <summary>A hair of empty angle on each side of a wedge, so they read as petals.</summary>
    private const double WedgeGapDegrees = 1.1;

    private readonly Canvas _canvas = new();
    private readonly DispatcherTimer _tick;
    private readonly List<Path> _wedges = [];
    private readonly List<TextBlock> _labels = [];
    private readonly List<TextBlock> _glyphs = [];
    private readonly TextBlock _centreText = new();
    private readonly TextBlock _centreHint = new();
    private readonly Ellipse _hub = new();

    private RadialOptions _options = new();
    private IReadOnlyList<RadialSlot> _ring = [];
    private IReadOnlyList<RadialSlot>? _parentRing;
    private string? _parentTitle;

    private NativePoint _centre;
    private double _scale = 1.0;
    private double _outerRadius = 150;
    private double _innerRadius = RadialGeometry.DefaultDeadZone;

    private int _selected = -1;
    private bool _armed;
    private bool _leftWasDown;
    private bool _closing;
    private bool _opening;
    private Core.HotKeyModifiers _chord;
    private IntPtr _previousForeground;

    /// <summary>Raised once, as the ring closes, with the command to run or null.</summary>
    internal event EventHandler<string?>? Dismissed;

    internal RadialWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;

        // Null, not Transparent. Transparent is painted and hit-tested; null is
        // neither, which is what makes the empty corners click through.
        Background = null;

        ShowInTaskbar = false;
        Topmost = true;
        Title = "Islet radial menu";
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        Content = _canvas;

        _tick = new DispatcherTimer(DispatcherPriority.Input)
        {
            // About a frame. The tick does two P/Invokes and, when the slot has
            // changed, swaps a brush — and it only runs while the ring is up.
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _tick.Tick += OnTick;

        SourceInitialized += (_, _) => MakeToolWindow();
        KeyDown += OnKeyDown;

        // A click that does land on a wedge is a perfectly good way to choose, for
        // anyone who would rather point than flick.
        MouseLeftButtonUp += (_, _) => Commit();
        MouseRightButtonDown += (_, e) => { e.Handled = true; Cancel(); };

        // Losing the foreground means something else took over — another app, or
        // the user clicking away. Either way the ring has no business staying up.
        // The guard is for the handover between Show() and the window really having
        // focus, during which a Deactivated sometimes arrives and would otherwise
        // close the ring before it had been seen.
        Deactivated += (_, _) => { if (!_closing && !_opening) Cancel(); };
    }

    /// <summary>
    /// Puts the ring on screen, centred on the pointer, now.
    /// </summary>
    /// <param name="options">Slot count, dead zone and the top-level ring.</param>
    /// <param name="chord">
    /// The modifiers of the shortcut that opened it. Letting all of them go is what
    /// runs the selected slot — the flick-and-release the whole thing is for. Empty
    /// when it was opened some other way, and then it waits for a click or a key.
    /// </param>
    internal void Open(RadialOptions options, Core.HotKeyModifiers chord)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _chord = chord;
        _parentRing = null;
        _parentTitle = null;
        _closing = false;
        _opening = true;
        _armed = false;
        _leftWasDown = false;
        _selected = -1;

        if (!GetCursorPos(out _centre)) { _opening = false; return; }

        _previousForeground = GetForegroundWindow();
        _scale = ScaleAt(_centre);

        _innerRadius = RadialGeometry.ClampDeadZone(options.DeadZone);
        _outerRadius = _innerRadius + RingThickness;

        var side = (2 * (_outerRadius + RingMargin));
        _canvas.Width = side;
        _canvas.Height = side;
        Width = side;
        Height = side;

        BuildRing(options.Items);
        Show();

        // After Show, so the handle exists. Physical pixels: WPF would place this
        // using the DPI of whichever monitor it currently thinks the window is on,
        // which is the wrong one by definition while it is being put on another.
        PlaceOverCursor(side);

        // Activate() is a request Windows refuses when the foreground belongs to
        // another process; it allows this one because the user just pressed a hot
        // key this process owns. Same pattern as the palette.
        Activate();
        TakeForeground();
        Focus();

        Update();
        _tick.Start();

        // Cleared once this message has been dealt with, by which point the
        // activation handover is over.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _opening = false);
    }

    private void TakeForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) SetForegroundWindow(handle);
    }

    // ---- the tick ----

    private void OnTick(object? sender, EventArgs e)
    {
        if (_closing) return;

        // Right-click and Escape are read from the keyboard state rather than from
        // events, so that they still work in the case where Windows refused us the
        // foreground: a ring that cannot be dismissed would be a trap, and it must
        // not depend on having won a focus handover.
        if ((GetAsyncKeyState(VkRightButton) & 0x8000) != 0 ||
            ((GetAsyncKeyState(VkEscape) & 0x8000) != 0 && _parentRing is null))
        {
            Cancel();
            return;
        }

        Update();

        // The left button is a second way in for anyone pointing rather than
        // flicking, and it is polled for the same reason the pointer is: by the
        // time you have travelled far enough to mean it, you are outside a window
        // this small.
        var leftDown = (GetAsyncKeyState(VkLeftButton) & 0x8000) != 0;
        if (leftDown) _leftWasDown = true;
        else if (_leftWasDown) { Commit(); return; }

        if (_chord == Core.HotKeyModifiers.None || !_options.CommitOnRelease) return;

        // Arming only once the pointer has left the dead zone is what tells a flick
        // apart from a tap. Tap the shortcut and let go without moving and the ring
        // stays up to be clicked; hold it, flick, and let go and it runs. Without
        // this, every tap would open and close the menu in the same frame.
        if (!_armed)
        {
            if (_selected >= 0) _armed = true;
            return;
        }

        if (!ChordStillHeld()) Commit();
    }

    private bool ChordStillHeld()
    {
        var mods = _chord;

        if (mods.HasFlag(Core.HotKeyModifiers.Control) && Down(VkControl)) return true;
        if (mods.HasFlag(Core.HotKeyModifiers.Shift) && Down(VkShift)) return true;
        if (mods.HasFlag(Core.HotKeyModifiers.Alt) && Down(VkAlt)) return true;
        if (mods.HasFlag(Core.HotKeyModifiers.Windows) && (Down(VkLeftWindows) || Down(VkRightWindows))) return true;

        return false;

        static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    }

    /// <summary>
    /// Reads the pointer and repaints only what changed.
    ///
    /// The selection is the angle and nothing else, which is the point of the whole
    /// exercise: forty pixels out in the right direction selects exactly what four
    /// hundred would.
    /// </summary>
    private void Update()
    {
        if (!GetCursorPos(out var now)) return;

        // Physical pixels into device-independent ones, so a dead zone of 44 is the
        // same distance under the hand on a 4K laptop panel as on a 1080p monitor.
        var dx = (now.X - _centre.X) / _scale;
        var dy = (now.Y - _centre.Y) / _scale;

        var hit = RadialGeometry.HitTest(dx, dy, _ring.Count, _innerRadius);
        if (hit.Slot == _selected) return;

        _selected = hit.Slot;
        Paint();
    }

    // ---- choosing ----

    private void Commit()
    {
        if (_closing) return;

        if (_selected < 0 || _selected >= _ring.Count) { Cancel(); return; }

        var slot = _ring[_selected];

        if (slot.IsSubMenu)
        {
            Descend(slot);
            return;
        }

        if (slot.IsEmpty) { Cancel(); return; }

        Finish(RadialClose.Chosen, slot.CommandId);
    }

    /// <summary>
    /// Opens a slot's sub-ring in place, around the same centre.
    ///
    /// One level, and the type system is not what stops a second: the sub-ring's
    /// own slots have had their children stripped by
    /// <see cref="RadialOptions.Normalise"/> before they ever reach here, so
    /// <see cref="RadialSlot.IsSubMenu"/> is false for every one of them and this
    /// branch cannot be taken twice.
    /// </summary>
    private void Descend(RadialSlot slot)
    {
        _parentRing = _ring;
        _parentTitle = slot.Label;

        BuildRing(slot.Children!);

        // The pointer is out at the rim, pointing at the slot that was just chosen.
        // Re-arming from there would run whatever the sub-ring happens to have in
        // that direction the instant the chord is let go, which is not a choice
        // anybody made. So the sub-ring starts disarmed: come back through the
        // middle, then flick again.
        _selected = -1;
        _armed = false;
        _leftWasDown = false;
        Paint();
    }

    private void Ascend()
    {
        if (_parentRing is null) { Cancel(); return; }

        var parent = _parentRing;
        _parentRing = null;
        _parentTitle = null;

        BuildRing(parent);
        _selected = -1;
        _armed = false;
        _leftWasDown = false;
        Paint();
    }

    private void Cancel() => Finish(RadialClose.Cancelled, null);

    private void Finish(RadialClose how, string? commandId)
    {
        if (_closing) return;
        _closing = true;

        _tick.Stop();
        Hide();

        // Hand the foreground back on a cancel. On a choice we do not: the command
        // may well be opening a window of its own, and fighting it for the
        // foreground would be the one thing worse than taking it in the first place.
        if (how == RadialClose.Cancelled && _previousForeground != IntPtr.Zero)
        {
            SetForegroundWindow(_previousForeground);
        }

        Dismissed?.Invoke(this, how == RadialClose.Chosen ? commandId : null);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;

                // In a sub-ring, Escape is a step back rather than a way out: the
                // ring you came from is one key away and cancelling from there is
                // one more. Right-click always leaves outright.
                if (_parentRing is not null) Ascend();
                else Cancel();
                return;

            case Key.Enter or Key.Space:
                e.Handled = true;
                Commit();
                return;

            case Key.Back:
                e.Handled = true;
                if (_parentRing is not null) Ascend();
                return;
        }

        // 1 to 9, round the ring from twelve o'clock. Not an advertised feature so
        // much as the thing that makes the menu usable without a mouse at all.
        var index = e.Key switch
        {
            >= Key.D1 and <= Key.D9 => e.Key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad9 => e.Key - Key.NumPad1,
            _ => -1,
        };

        if (index < 0 || index >= _ring.Count) return;

        e.Handled = true;
        _selected = index;
        Paint();
        Commit();
    }

    // ---- drawing ----

    /// <summary>
    /// Lays out one ring. Called on open and once more if a sub-ring is entered,
    /// and never from the tick: the per-frame cost has to stay at two brushes.
    /// </summary>
    private void BuildRing(IReadOnlyList<RadialSlot> slots)
    {
        _ring = slots;

        // The two hub labels outlive a rebuild, and clearing the canvas does not
        // detach them from the panel that held them — so the second BuildRing, the
        // one that opens a sub-ring, threw "already the logical child of another
        // element" and took the whole sub-ring feature with it. The live harness
        // found this; nothing in the checks could have, because the checks never
        // build a visual tree.
        Detach(_centreText);
        Detach(_centreHint);

        _canvas.Children.Clear();
        _wedges.Clear();
        _labels.Clear();
        _glyphs.Clear();

        var centre = _outerRadius + RingMargin;
        var count = Math.Max(slots.Count, RadialGeometry.MinimumSlots);
        var labelRadius = _innerRadius + ((_outerRadius - _innerRadius) * 0.56);

        for (var i = 0; i < slots.Count; i++)
        {
            var (start, sweep) = RadialGeometry.Wedge(i, count);

            var path = new Path
            {
                Data = WedgeGeometry(
                    centre, centre, _innerRadius + 3, _outerRadius,
                    start + WedgeGapDegrees, sweep - (2 * WedgeGapDegrees)),
                StrokeThickness = 1,
            };

            path.SetResourceReference(Shape.StrokeProperty, "GlassLine");
            _canvas.Children.Add(path);
            _wedges.Add(path);

            var (lx, ly) = RadialGeometry.PointAt(centre, centre, labelRadius, RadialGeometry.CentreAngle(i, count));

            var glyph = new TextBlock
            {
                Text = string.IsNullOrEmpty(slots[i].Glyph) ? "\uE700" : slots[i].Glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 17,
                TextAlignment = TextAlignment.Center,
                Width = 86,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(glyph, lx - 43);
            Canvas.SetTop(glyph, ly - 25);
            _canvas.Children.Add(glyph);
            _glyphs.Add(glyph);

            var label = new TextBlock
            {
                Text = slots[i].Label ?? "—",
                FontSize = TypeScale.Caption,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 32,
                Width = 92,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(label, lx - 46);
            Canvas.SetTop(label, ly - 1);
            _canvas.Children.Add(label);
            _labels.Add(label);
        }

        // The hub last, so it sits over the inner edge of the wedges. It is drawn,
        // not empty, because the dead zone has to be visible to be trusted: you
        // have to be able to see the place where letting go does nothing.
        _hub.Width = _innerRadius * 2;
        _hub.Height = _innerRadius * 2;
        _hub.StrokeThickness = 1;
        _hub.SetResourceReference(Shape.FillProperty, "Glass");
        _hub.SetResourceReference(Shape.StrokeProperty, "GlassBorder");
        Canvas.SetLeft(_hub, centre - _innerRadius);
        Canvas.SetTop(_hub, centre - _innerRadius);
        _canvas.Children.Add(_hub);

        // Both lines in a panel that centres itself inside the hub, rather than at
        // two measured offsets from the middle. The first version did it by hand
        // and the hint came out clipped to "let go here to canc", because the text
        // that has to fit is longer than the circle at every dead-zone size.
        _centreText.FontSize = TypeScale.Caption;
        _centreText.TextAlignment = TextAlignment.Center;
        _centreText.TextWrapping = TextWrapping.Wrap;
        _centreText.IsHitTestVisible = false;
        _centreText.SetResourceReference(TextBlock.ForegroundProperty, "GlassInk");

        _centreHint.FontSize = 9.5;
        _centreHint.TextAlignment = TextAlignment.Center;
        _centreHint.TextWrapping = TextWrapping.Wrap;
        _centreHint.Margin = new Thickness(0, 2, 0, 0);
        _centreHint.IsHitTestVisible = false;
        _centreHint.SetResourceReference(TextBlock.ForegroundProperty, "GlassMuted");

        // A square inside the circle would be the radius times root two, which is
        // too mean for two lines of text; a little over it is fine, because the
        // wedges behind are the same near-opaque Glass and a word that reaches the
        // rim still reads.
        var hubWidth = (_innerRadius * 2) - 10;

        var hubStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        hubStack.Children.Add(_centreText);
        hubStack.Children.Add(_centreHint);

        var hubHolder = new Grid
        {
            Width = hubWidth,
            Height = _innerRadius * 2,
            IsHitTestVisible = false,
        };
        hubHolder.Children.Add(hubStack);

        Canvas.SetLeft(hubHolder, centre - (hubWidth / 2));
        Canvas.SetTop(hubHolder, centre - _innerRadius);
        _canvas.Children.Add(hubHolder);

        Paint();
    }

    /// <summary>Takes an element out of whatever panel is currently holding it.</summary>
    private static void Detach(UIElement element)
    {
        if (LogicalTreeHelper.GetParent(element) is Panel parent) parent.Children.Remove(element);
    }

    /// <summary>
    /// Repaints the selection. Everything here is a brush swap on visuals that
    /// already exist — no geometry is rebuilt, nothing is measured again, and the
    /// layered surface is redrawn once.
    /// </summary>
    private void Paint()
    {
        for (var i = 0; i < _wedges.Count; i++)
        {
            var chosen = i == _selected;

            _wedges[i].SetResourceReference(Shape.FillProperty, chosen ? "AccentSoft" : "Glass");
            _labels[i].SetResourceReference(TextBlock.ForegroundProperty, chosen ? "GlassInk" : "GlassMuted");
            _glyphs[i].SetResourceReference(TextBlock.ForegroundProperty, chosen ? "Accent" : "GlassMuted");
            _labels[i].FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal;
        }

        if (_selected >= 0 && _selected < _ring.Count)
        {
            var slot = _ring[_selected];
            _centreText.Text = slot.Label ?? "—";
            _centreHint.Text = slot.IsSubMenu ? "opens a sub-ring" : "let go to run";
        }
        else
        {
            _centreText.Text = _parentTitle ?? "Flick";
            _centreHint.Text = _parentRing is null ? "let go here\nto cancel" : "Esc goes back";
        }
    }

    /// <summary>
    /// One wedge: out along the start edge, round the outside, in, and back round
    /// the inside. Built as a frozen geometry — this is the one thing in the file
    /// that is genuinely a little expensive, and it happens once per slot per open.
    /// </summary>
    private static StreamGeometry WedgeGeometry(
        double cx, double cy, double inner, double outer, double start, double sweep)
    {
        var end = start + sweep;
        var large = sweep > 180;

        var (ix1, iy1) = RadialGeometry.PointAt(cx, cy, inner, start);
        var (ox1, oy1) = RadialGeometry.PointAt(cx, cy, outer, start);
        var (ox2, oy2) = RadialGeometry.PointAt(cx, cy, outer, end);
        var (ix2, iy2) = RadialGeometry.PointAt(cx, cy, inner, end);

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(ix1, iy1), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(ox1, oy1), isStroked: true, isSmoothJoin: false);
            ctx.ArcTo(new Point(ox2, oy2), new Size(outer, outer), 0, large,
                      SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(ix2, iy2), isStroked: true, isSmoothJoin: false);
            ctx.ArcTo(new Point(ix1, iy1), new Size(inner, inner), 0, large,
                      SweepDirection.Counterclockwise, isStroked: true, isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    // ---- placement ----

    private void PlaceOverCursor(double sideInUnits)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        var sidePx = (int)Math.Round(sideInUnits * _scale);

        // Deliberately not clamped to the monitor. A ring nudged away from the
        // pointer so that it fits on screen is a ring whose directions no longer
        // mean what they look like, and direction is the only thing it has. Near an
        // edge some wedges fall off the screen and stay perfectly selectable,
        // because the angle is what is being read, not the pixels.
        SetWindowPos(
            handle, IntPtr.Zero,
            _centre.X - (sidePx / 2), _centre.Y - (sidePx / 2),
            sidePx, sidePx,
            SwpNoActivate | SwpNoZOrder);
    }

    /// <summary>
    /// The scale factor of the monitor the pointer is on. Asked of the monitor
    /// rather than of the window, because the window has not been moved there yet
    /// when this is needed.
    /// </summary>
    private static double ScaleAt(NativePoint point)
    {
        try
        {
            var monitor = MonitorFromPoint(point, MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0 && dpiX > 0)
            {
                return dpiX / 96.0;
            }
        }
        catch (DllNotFoundException)
        {
            // shcore arrived in 8.1 and the floor here is 1809, so this is only
            // reachable on something very odd. A scale of 1 is wrong but usable.
        }

        return 1.0;
    }

    private void MakeToolWindow()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        // ToolWindow keeps it out of Alt+Tab. NoActivate is *not* set: unlike a
        // dimming sheet this window needs the keyboard, for Escape at the very
        // least, and a window that cannot be activated cannot have it.
        var style = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, style | WsExToolWindow);

    }

    protected override void OnClosed(EventArgs e)
    {
        _tick.Stop();
        base.OnClosed(e);
    }
}
