// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>Something the stage puts on the screen.</summary>
internal interface IPart : IDisposable
{
    /// <summary>In front of everything else that is always on top.</summary>
    void Raise();

    /// <summary>Not on the screen for a moment, while a picture is taken of what is behind it.</summary>
    void Veil(bool on);
}

internal interface IMarks : IPart
{
    /// <summary>Catches the pointer, or lets every click through.</summary>
    void Use(Tool tool);

    void See(ScreenRect screen, View view);

    void Refresh();
}

internal interface IToolbar : IPart
{
    bool HasKeyboard { get; }

    void TakeKeyboard();

    void ReturnKeyboard();

    void Refresh();
}

/// <summary>Everything the stage needs from Windows, so that the checks can give it a pretend one.</summary>
internal interface IScenery
{
    IReadOnlyList<ScreenInfo> Screens();

    (int X, int Y) Pointer { get; }

    /// <summary>From now on Escape comes here and nowhere else.</summary>
    void TakeEscape(Action pressed);

    void LeaveEscape();

    IMarks Marks(IReadOnlyList<ScreenInfo> screens, Stage stage);

    /// <summary>Null when Windows would not. Takes its picture of the screen at once.</summary>
    IZoom? Zoom(ScreenInfo screen, (int X, int Y) pointer, Stage stage);

    IDisposable? Dim(ScreenRect everything, double amount);

    IPart? Rings(IReadOnlyList<ScreenInfo> screens, bool ring, bool clicks);

    IPart? Keys();

    IToolbar Toolbar(Stage stage);
}

/// <summary>What is on at one moment, for whoever is on another thread.</summary>
internal sealed record StageState(
    bool Toolbar, Tool Tool, bool Zoomed, bool Dimmed, bool Rings, bool Keys, bool HasMarks, bool CanUndo)
{
    internal static readonly StageState Nothing = new(false, Tool.Mouse, false, false, false, false, false, false);

    internal bool IsAnything => this != Nothing;
}

/// <summary>
/// Which of the tools are on, and the one rule above all others: Escape ends everything, always.
///
/// Escape is borrowed from the whole of Windows for as long as anything at all is on, also when
/// it is only a ring round the pointer. "It depends on what is on" is not something to work out
/// with a covered screen and people watching.
/// </summary>
internal sealed class Stage(IScenery scenery, PresenterOptions options, Action<Func<PresenterOptions, PresenterOptions>> change)
{
    private IMarks? _marks;
    private IZoom? _zoom;
    private IDisposable? _dim;
    private IPart? _rings;
    private IPart? _keys;
    private IToolbar? _toolbar;
    private bool _escape;

    /// <summary>Put away on purpose, so starting to draw does not bring it back.</summary>
    private bool _toolbarHidden;
    /// <summary>What drawing begins with again.</summary>
    internal Tool LastTool { get; private set; } = Tool.Pen;

    private StageState _state = StageState.Nothing;

    internal PresenterOptions Options { get; private set; } = options;

    internal Sketch Sketch { get; } = new();

    internal Tool Tool { get; private set; }

    internal StageState State => _state;

    /// <summary>A picture that is on its way back to its real size still covers the screen.</summary>
    internal bool IsActive => _state.IsAnything || _zoom is not null;

    internal double ZoomLevel => _zoom?.Level ?? 1;

    /// <summary>What is on is different.</summary>
    internal event Action? Changed;

    /// <summary>For the choices made on the toolbar, which are kept.</summary>
    internal void Change(Func<PresenterOptions, PresenterOptions> how) => change(how);

    // ---- the toolbar ----

    /// <summary>One shortcut for it: shows it, then brings the keyboard to it, then takes the keyboard back.</summary>
    internal void Summon()
    {
        if (_toolbar is null) ShowToolbar(true);
        else if (_toolbar.HasKeyboard) _toolbar.ReturnKeyboard();
        else _toolbar.TakeKeyboard();
    }

    internal void ShowToolbar(bool on)
    {
        _toolbarHidden = !on;
        if (on == _toolbar is not null) return;
        if (on)
        {
            _toolbar = Try("toolbar", () => scenery.Toolbar(this));
        }
        else
        {
            Close(ref _toolbar);
        }

        Settle();
    }

    // ---- drawing ----

    /// <summary>The drawing tool used last, or the mouse again.</summary>
    internal void ToggleDrawing() => Use(Tool == Tool.Mouse ? LastTool : Tool.Mouse);

    internal void Use(Tool tool)
    {
        if (tool == Tool) return;
        Tool = tool;
        if (tool != Tool.Mouse)
        {
            LastTool = tool;

            // The colours are on it. Whoever hid it knows what they are doing.
            if (_toolbar is null && !_toolbarHidden) _toolbar = Try("toolbar", () => scenery.Toolbar(this));
        }

        if (_zoom is not null) _zoom.IsHeld = tool != Tool.Mouse;
        Settle();
    }

    internal void Add(Mark mark)
    {
        Sketch.Add(mark);
        Settle();
    }

    internal void Undo()
    {
        Sketch.Undo();
        Settle();
    }

    internal void Clear()
    {
        Sketch.Clear();
        Settle();
    }

    // ---- zoom ----

    internal void ToggleZoom()
    {
        if (_zoom is null || _zoom.Level <= 1) ZoomTo(Options.ZoomLevel);
        else ZoomTo(1);
    }

    internal void ZoomTo(double level)
    {
        if (_zoom is null)
        {
            if (level <= 1) return;
            OpenZoom();
        }

        _zoom?.To(level);
        Settle();
    }

    /// <summary>A quarter larger or smaller for each step of the wheel.</summary>
    internal void Turn(int notches)
    {
        if (_zoom is null || notches == 0) return;
        var level = _zoom.Level * Math.Pow(1.25, notches / 120.0);

        // Close to its real size is its real size. Otherwise one is left just off it, wondering.
        ZoomTo(level < 1.1 ? 1 : level);
    }

    private void OpenZoom()
    {
        var pointer = scenery.Pointer;
        var screens = scenery.Screens();
        if (screens.Count == 0) return;
        var screen = screens.FirstOrDefault(s => s.Bounds.Contains(pointer.X, pointer.Y)) ?? screens[0];

        // The picture is of what is behind these. They are drawn on top of it, larger.
        IPart?[] ours = [_marks, _rings, _keys, _toolbar];
        foreach (var part in ours) Quietly("veil", () => part?.Veil(true));
        try
        {
            _zoom = Try("zoom", () => scenery.Zoom(screen, pointer, this));
        }
        finally
        {
            foreach (var part in ours) Quietly("veil", () => part?.Veil(false));
        }

        if (_zoom is null) return;
        _zoom.IsHeld = Tool != Tool.Mouse;
        _zoom.Changed += SeeZoomed;
        _zoom.Over += CloseZoom;
    }

    private void SeeZoomed()
    {
        if (_zoom is not null) _marks?.See(_zoom.Screen, _zoom.View);
    }

    private void CloseZoom()
    {
        if (_zoom is not { } zoom) return;
        _zoom = null;
        Quietly("zoom", zoom.Dispose);
        _marks?.See(zoom.Screen, View.Whole(zoom.Screen));
        Settle();
    }

    // ---- the rest ----

    internal void Dim(bool on)
    {
        if (on == _dim is not null) return;
        if (on) _dim = MakeDim();
        else Close(ref _dim);
        Settle();
    }

    internal void ShowRings(bool on)
    {
        if (on == _rings is not null) return;
        if (on) _rings = MakeRings();
        else Close(ref _rings);
        Settle();
    }

    internal void ShowKeys(bool on)
    {
        if (on == _keys is not null) return;
        if (on) _keys = Try("keys", scenery.Keys);
        else Close(ref _keys);
        Settle();
    }

    private IDisposable? MakeDim() => Try("dim", () => scenery.Dim(Everything(scenery.Screens()), Options.DimAmount));

    // With both switched off on the page the button would do nothing, so then it is the ring.
    private IPart? MakeRings() => Try("rings", () => scenery.Rings(
        scenery.Screens(), Options.RingRoundPointer || !Options.RingOnClicks, Options.RingOnClicks));

    internal static ScreenRect Everything(IReadOnlyList<ScreenInfo> screens) => screens.Count == 0 ? default : new ScreenRect(
        screens.Min(s => s.Bounds.Left), screens.Min(s => s.Bounds.Top),
        screens.Max(s => s.Bounds.Right), screens.Max(s => s.Bounds.Bottom));

    internal void Apply(PresenterOptions options)
    {
        var before = Options;
        Options = options;
        if (_dim is not null && before.DimAmount != options.DimAmount)
        {
            Close(ref _dim);
            _dim = MakeDim();
        }

        if (_rings is not null && (before.RingOnClicks, before.RingRoundPointer) != (options.RingOnClicks, options.RingRoundPointer))
        {
            Close(ref _rings);
            _rings = MakeRings();
        }

        Settle();
    }

    /// <summary>
    /// A screen came, went or changed its size. A picture of how it was is no use to anybody, and
    /// everything else is made again for the screens there are.
    /// </summary>
    internal void ScreensChanged()
    {
        CloseZoom();
        if (_marks is not null) Close(ref _marks);
        if (_dim is not null)
        {
            Close(ref _dim);
            _dim = MakeDim();
        }

        if (_rings is not null)
        {
            Close(ref _rings);
            _rings = MakeRings();
        }

        if (_toolbar is not null)
        {
            Close(ref _toolbar);
            _toolbar = Try("toolbar", () => scenery.Toolbar(this));
        }

        Settle();
    }

    /// <summary>
    /// Everything off, the screen as it was, and what was drawn forgotten. One that goes wrong
    /// does not keep the others: what covers the most goes first.
    /// </summary>
    internal void End()
    {
        Close(ref _zoom);
        Close(ref _marks);
        Close(ref _dim);
        Close(ref _rings);
        Close(ref _keys);
        Close(ref _toolbar);
        Tool = Tool.Mouse;
        _toolbarHidden = false;
        Sketch.Forget();
        Settle();
    }

    /// <summary>Brings what is there in line with what was asked for.</summary>
    private void Settle()
    {
        var needed = Tool != Tool.Mouse || Sketch.Marks.Count > 0;
        if (needed && _marks is null)
        {
            _marks = Try("marks", () => scenery.Marks(scenery.Screens(), this));

            // Drawing with nothing to draw on would leave a tool chosen that does nothing.
            if (_marks is null) Tool = Tool.Mouse;
            SeeZoomed();
        }
        else if (!needed && _marks is not null)
        {
            Close(ref _marks);
        }

        Quietly("marks", () => _marks?.Use(Tool));
        Quietly("marks", () => _marks?.Refresh());

        _state = new StageState(
            _toolbar is not null, Tool, _zoom is { Level: > 1 }, _dim is not null, _rings is not null, _keys is not null,
            Sketch.Marks.Count > 0, Sketch.CanUndo);

        if (IsActive && !_escape)
        {
            _escape = true;
            Quietly("escape", () => scenery.TakeEscape(End));
        }
        else if (!IsActive && _escape)
        {
            _escape = false;
            Quietly("escape", scenery.LeaveEscape);
        }

        // The toolbar on top, or a covered screen would have no way out for a mouse.
        IPart?[] order = [_marks, _keys, _rings, _toolbar];
        foreach (var part in order) Quietly("order", () => part?.Raise());
        Quietly("toolbar", () => _toolbar?.Refresh());
        Changed?.Invoke();
    }

    private static void Close<T>(ref T? part) where T : class, IDisposable
    {
        var old = part;
        part = null;
        if (old is not null) Quietly(typeof(T).Name, old.Dispose);
    }

    private static T? Try<T>(string what, Func<T?> make) where T : class
    {
        try
        {
            return make();
        }
        catch (Exception ex)
        {
            // Without it the others still work, and an exception here would leave them half on.
            Log.Write($"presenter: no {what} ({ex.GetType().Name}: {ex.Message})");
            return null;
        }
    }

    private static void Quietly(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Write($"presenter: {what} went wrong ({ex.GetType().Name}: {ex.Message})");
        }
    }
}
