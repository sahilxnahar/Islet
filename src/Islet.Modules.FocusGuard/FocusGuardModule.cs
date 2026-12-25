// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using Islet.Modules.Usage;

namespace Islet.Modules.FocusGuard;

/// <summary>What the notice looks like. Nothing at all in the checks.</summary>
internal interface IGuardView : IDisposable
{
    void Say(Saying saying);
}

/// <summary>
/// Notices a program that somebody chose as a distraction, while they are in a focus block, and
/// offers to put it away. It never closes one.
///
/// While the module is off, or on and no block is, nothing listens for windows and nothing ticks.
/// </summary>
public sealed partial class FocusGuardModule : IModule, IConfigurableModule, IDisposable
{
    private FocusGuardOptions? _options;
    private IFocusSource? _source;
    private IGuardView? _view;

    public string Id => "focus-guard";

    public string Name => Tr("Focus guard");

    public string Description => Tr("Pick the apps that distract you. During a focus block it offers to put one away when it comes to the front.");

    public bool EnabledByDefault => false;

    // ---- the outside world, replaced by the checks ----

    internal Func<IGuardWorld> OpenWorld { get; init; } = static () => new WindowsGuardWorld();

    internal Func<IFocusSource> OpenSource { get; init; } = static () => new IslandFocus();

    internal Func<FocusGuardModule, IGuardView> OpenView { get; init; } = static module => new GuardNotice(module);

    /// <summary>Says that a block started here is over.</summary>
    internal Action SayOver { get; init; } = static () => OverNotice.ShowOne();

    internal Func<IReadOnlyList<ProgramId>> OpenPrograms { get; init; } = OpenApps.Now;

    // ---- what the page reads ----

    /// <summary>Null while the module is off.</summary>
    internal GuardEngine? Engine { get; private set; }

    internal FocusGuardOptions Options => _options ??= FocusGuardOptions.Load();

    /// <summary>False when the last change could not be written down.</summary>
    internal bool IsSaved { get; private set; } = true;

    internal event Action? Changed;

    public void Start()
    {
        if (Engine is not null) return;
        Engine = new GuardEngine(OpenWorld, Options);
        Engine.Changed += Draw;
        Engine.Finished += SayOver;
        _source = OpenSource();
        _source.Changed += Follow;
        AddShortcuts();
        Follow();
        Changed?.Invoke();
    }

    public void Stop()
    {
        if (Engine is null) return;
        RemoveShortcuts();
        _source!.Changed -= Follow;
        _source.Dispose();
        _source = null;
        Engine.Dispose();
        Engine.Changed -= Draw;
        Engine.Finished -= SayOver;
        Engine = null;
        Draw();
    }

    public void Dispose() => Stop();

    public object CreateSettingsView() => new FocusGuardSettingsView(this);

    private void Follow() => Engine!.Follow(_source!.Now, _source.Left);

    private void Draw()
    {
        if (Engine?.Saying is { } saying)
        {
            _view ??= OpenView(this);
            _view.Say(saying);
        }
        else if (_view is { } view)
        {
            _view = null;
            view.Dispose();
        }

        Changed?.Invoke();
    }

    internal void Change(FocusGuardOptions options)
    {
        if (ReferenceEquals(options, Options)) return;
        _options = options;
        IsSaved = options.Save();
        Engine?.Apply(options);
        Changed?.Invoke();
    }

    /// <param name="minutes">Null for the length on the page.</param>
    /// <returns>What to say when nothing is going to happen, or null.</returns>
    internal string? StartBlock(int? minutes = null)
    {
        if (Engine is null) return null;
        Engine.StartOwn(TimeSpan.FromMinutes(Math.Clamp(minutes ?? Options.Minutes, 1, FocusGuardOptions.Longest)));
        return Options.Programs.Count == 0 ? Tr("The block is on, but no apps are chosen yet. Choose them on the Focus guard page.") : null;
    }
}
