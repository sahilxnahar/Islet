// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>
/// For lessons, calls and demos: draw on the screen, zoom in, dim everything but the window in
/// use, and show where the pointer is and which shortcuts are pressed.
///
/// With none of it on it holds one small object and its shortcuts: no window, no hook, no timer
/// and no thread. All of those come with the first thing that is switched on and go with the
/// last. Escape ends everything, and so does Islet closing, however it closes: the zoom is a
/// window and the dimming is a window, and Windows removes the windows of a program that died.
/// </summary>
public sealed partial class PresenterModule : IModule, IConfigurableModule, IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Lock _gate = new();
    private readonly StageThread _tools;
    private PresenterOptions? _options;
    private bool _started;

    public PresenterModule() => _tools = new StageThread(Make, change => Change(change));

    public string Id => "presenter";

    public string Name => Tr("Presenter tools");

    public string Description => Tr("Draw on the screen, zoom in, dim everything but the window in use, and show clicks and shortcut keys.");

    public bool EnabledByDefault => false;

    /// <summary>For the checks, which have a pretend Windows.</summary>
    internal Func<IScenery> OpenScenery { get; init; } = static () => new Scenery();

    internal StageThread Tools => _tools;

    internal bool IsStarted => _started;

    internal PresenterOptions Options
    {
        get
        {
            lock (_gate) return _options ??= PresenterOptions.Load();
        }
    }

    /// <summary>Raised on the app's own thread.</summary>
    internal event Action? Changed;

    private Stage Make(Action<Func<PresenterOptions, PresenterOptions>> change)
    {
        var scenery = OpenScenery();
        var stage = new Stage(scenery, Options, change);
        if (scenery is Scenery real) real.ScreensChanged = stage.ScreensChanged;
        return stage;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _tools.Changed += Tell;
        AddShortcuts();
        Tell();
    }

    public void Stop()
    {
        if (!_started) return;
        _started = false;
        RemoveShortcuts();
        _tools.End(TimeSpan.FromSeconds(2));
        _tools.Changed -= Tell;
        Tell();
    }

    public void Dispose() => Stop();

    public object CreateSettingsView() => new PresenterSettingsView(this);

    /// <summary>Never waited for: the tools must not stand still because the app is busy.</summary>
    private void Tell() => _dispatcher.BeginInvoke(() => Changed?.Invoke());

    /// <summary>From the page or from the toolbar, which is on another thread.</summary>
    internal void Change(Func<PresenterOptions, PresenterOptions> how)
    {
        PresenterOptions changed;
        lock (_gate)
        {
            changed = how(_options ??= PresenterOptions.Load());
            if (changed == _options) return;
            _options = changed;
            changed.Save();
        }

        _tools.Do(stage => stage.Apply(changed), onlyIfRunning: true);
        Tell();
    }
}
