// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>The real Windows. Made and used on the thread of the tools.</summary>
internal sealed class Scenery : IScenery, IDisposable
{
    private const string EscapeId = "presenter.escape";
    private const int Escape = 0x1B;

    private DispatcherTimer? _listening;
    private PlainWindow? _watcher;
    private DispatcherTimer? _settling;

    internal Action? ScreensChanged { get; set; }

    public IReadOnlyList<ScreenInfo> Screens() => Core.Screens.All();

    public (int X, int Y) Pointer => NativeMethods.GetCursorPos(out var at) ? (at.X, at.Y) : default;

    public void TakeEscape(Action pressed)
    {
        Watch();
        if (HotKeys.Shared.Register(EscapeId, new HotKey(HotKeyModifiers.None, Escape), pressed).Ok) return;

        // Another program has it already. Looked at instead, many times a second, for as long
        // as something is on: there must always be a way out.
        Log.Write("presenter: Escape belongs to another program, so it is watched for instead");
        _listening = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(50) };
        _listening.Tick += (_, _) =>
        {
            if ((NativeMethods.GetAsyncKeyState(Escape) & 0x8001) != 0) pressed();
        };
        _ = NativeMethods.GetAsyncKeyState(Escape);
        _listening.Start();
    }

    public void LeaveEscape()
    {
        if (_listening is null) HotKeys.Shared.Unregister(EscapeId);
        _listening?.Stop();
        _listening = null;
        _settling?.Stop();
        _settling = null;
        _watcher?.Dispose();
        _watcher = null;
    }

    public void Dispose() => LeaveEscape();

    /// <summary>A window nobody sees, because Windows tells only windows that a screen changed.</summary>
    private void Watch()
    {
        _settling = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(400) };
        _settling.Tick += (_, _) =>
        {
            _settling?.Stop();
            ScreensChanged?.Invoke();
        };
        _watcher = new PlainWindow(Tr("Islet: presenter tools"), default, 0)
        {
            Hears = (message, _, _) =>
            {
                if (message == NativeMethods.WmDisplayChange)
                {
                    // Several come in a row. The last one counts.
                    _settling?.Stop();
                    _settling?.Start();
                }

                return null;
            },
        };
    }

    public IMarks Marks(IReadOnlyList<ScreenInfo> screens, Stage stage) => new MarksLayer(screens, stage);

    public IZoom? Zoom(ScreenInfo screen, (int X, int Y) pointer, Stage stage)
    {
        // Twice, because the first one may already have been on its way with our windows in it.
        _ = NativeMethods.DwmFlush();
        _ = NativeMethods.DwmFlush();
        if (Picture.OfScreen(screen.Bounds) is not { } picture) return null;
        if (ZoomView.Open(screen.Bounds, picture, pointer) is not { } view) return null;
        view.Turned += stage.Turn;
        view.OutWanted += () => stage.ZoomTo(1);
        return view;
    }

    public IDisposable? Dim(ScreenRect everything, double amount) => new DimSheet(everything, amount);

    public IPart? Rings(IReadOnlyList<ScreenInfo> screens, bool ring, bool clicks)
    {
        var rings = new PointerRings(screens, ring, clicks);
        if (rings.IsWorking) return rings;
        rings.Dispose();
        return null;
    }

    public IPart? Keys() => new KeyWatch(Core.Screens.FromCursor);

    public IToolbar Toolbar(Stage stage) => new ToolbarWindow(stage, Core.Screens.FromCursor() ?? Core.Screens.Primary());
}
