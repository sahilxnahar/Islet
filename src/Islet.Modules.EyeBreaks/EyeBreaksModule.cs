// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.EyeBreaks;

/// <summary>What a break looks like. Nothing at all in the checks.</summary>
internal interface IBreakView : IDisposable
{
    void Say(TimeSpan left);
}

/// <summary>
/// A gentle reminder to look away from the screen now and then.
///
/// While it is off there is nothing of it but this small object. While it is on there is one
/// timer, four times a minute, which asks Windows how long nobody has touched anything. The rest
/// is asked only when a break is due. During a break the same timer ticks each second.
/// </summary>
public sealed partial class EyeBreaksModule : IModule, IConfigurableModule, IDisposable
{
    private EyeBreakOptions? _options;
    private DispatcherTimer? _timer;
    private IBreakView? _view;

    public string Id => "eye-breaks";

    public string Name => Tr("Eye breaks");

    public string Description => Tr("A gentle reminder to look away from the screen now and then. It waits during films, calls and games.");

    public bool EnabledByDefault => false;

    // ---- the outside world, replaced by the checks ----

    internal Func<IWorld> OpenWorld { get; init; } = static () => new WindowsWorld();

    internal Func<EyeBreaksModule, bool, IBreakView> OpenView { get; init; } = static (module, isLong) => new BreakView(module, isLong);

    // ---- what the page reads ----

    /// <summary>Null while the module is off.</summary>
    internal BreakEngine? Engine { get; private set; }

    internal EyeBreakOptions Options => _options ??= EyeBreakOptions.Load();

    internal TimeSpan? TimerInterval => _timer is { IsEnabled: true } ? _timer.Interval : null;

    internal event Action? Changed;

    public void Start()
    {
        if (Engine is not null) return;
        Engine = new BreakEngine(OpenWorld(), Options);
        Engine.Changed += Follow;
        _timer = new DispatcherTimer(DispatcherPriority.Background);
        _timer.Tick += OnTick;
        AddShortcuts();
        Follow();
    }

    public void Stop()
    {
        if (Engine is null) return;
        RemoveShortcuts();
        _timer!.Stop();
        _timer = null;
        Engine.Changed -= Follow;
        Engine = null;
        Follow();
    }

    public void Dispose() => Stop();

    public object CreateSettingsView() => new EyeBreaksSettingsView(this);

    private void OnTick(object? sender, EventArgs e) => Engine?.Tick();

    /// <summary>The screen and the timer, as the rules have it now.</summary>
    private void Follow()
    {
        if (Engine is { Phase: Phase.Break } engine)
        {
            _view ??= OpenView(this, engine.IsLong);
            _view.Say(engine.Left);
        }
        else if (_view is not null)
        {
            _view.Dispose();
            _view = null;
        }

        if (_timer is not null)
        {
            // Setting it starts it again from nothing, so only when it is different.
            if (_timer.Interval != Engine!.Next) _timer.Interval = Engine.Next;
            _timer.IsEnabled = Engine.Phase != Phase.Paused;
        }

        Changed?.Invoke();
    }

    internal void Change(EyeBreakOptions options)
    {
        if (options == Options) return;
        _options = options;
        options.Save();
        Engine?.Apply(options);
    }

    private sealed class BreakView : IBreakView
    {
        private readonly SoftSheet? _sheet;
        private readonly BreakNotice _notice;

        internal BreakView(EyeBreaksModule module, bool isLong)
        {
            // The sheet first, so that the notice and its buttons are bright on top of it.
            if (module.Options.Way == Way.Dim) _sheet = new SoftSheet(SoftSheet.Everything(Screens.All()));
            _notice = new BreakNotice(isLong, () => module.Engine?.Skip(), () => module.Engine?.Later());
            _notice.Show();
        }

        public void Say(TimeSpan left) => _notice.Say(left);

        public void Dispose()
        {
            _sheet?.Dispose();
            _notice.Close();
        }
    }
}
