// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Power;

/// <summary>A module that battery mode could stop.</summary>
/// <param name="IsEnabled">Whether the user has it switched on, running or not.</param>
public sealed record PausableModule(string Id, string Name, bool IsEnabled);

/// <summary>
/// How battery mode stops other modules. The app supplies it, through
/// <see cref="PowerModule.Connect"/>, because a module cannot reach the host.
///
/// Stopping a module this way is not switching it off: nothing is saved, so a restart
/// finds every module as the user left it. That is also why battery mode keeps no note on
/// disk about modules. There is nothing for one to undo.
/// </summary>
public interface IModulePauser
{
    IReadOnlyList<PausableModule> Candidates();

    /// <summary>
    /// Stops a running module. True only if this call is why it is stopped, because only
    /// then may it be started again later.
    /// </summary>
    bool Pause(string id);

    /// <summary>
    /// Starts a module that <see cref="Pause"/> stopped, unless the user has started it or
    /// switched it off in the meantime. May do so a moment later.
    /// </summary>
    void Resume(string id);
}

/// <summary>The contract, kept with the real <see cref="ModuleHost"/>. The app needs one line.</summary>
public sealed class ModulePauser : IModulePauser
{
    /// <summary>
    /// Itself, for the obvious reason, and game mode, which is something somebody switches
    /// on for an hour and not something that runs.
    /// </summary>
    private static readonly HashSet<string> Never = new(StringComparer.Ordinal) { PowerModule.ModuleId, "game-mode" };

    private readonly ModuleHost _host;
    private readonly Func<IModule, bool> _isEnabled;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    /// <summary>Asked to start again, and not started yet.</summary>
    private readonly HashSet<string> _waiting = new(StringComparer.Ordinal);

    /// <param name="host">Every module.</param>
    /// <param name="isEnabled">Whether the user has a module switched on, from the saved settings.</param>
    public ModulePauser(ModuleHost host, Func<IModule, bool> isEnabled)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _isEnabled = isEnabled ?? throw new ArgumentNullException(nameof(isEnabled));
    }

    public IReadOnlyList<PausableModule> Candidates() =>
    [
        .. _host.Modules
            .Where(m => !Never.Contains(m.Id) && _host.StateOf(m.Id) != ModuleState.Unavailable)
            .Select(m => new PausableModule(m.Id, m.Name, _isEnabled(m)))
            .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase),
    ];

    public bool Pause(string id)
    {
        if (Never.Contains(id) || Find(id) is not { } module) return false;

        // It was about to be started again and has not been. It is still ours.
        if (_waiting.Remove(id) && !_host.IsRunning(id)) return true;

        if (!_host.IsRunning(id)) return false;
        _host.Stop(module);
        return true;
    }

    /// <summary>
    /// Not at once. When Islet closes, the host stops every module in turn, and starting
    /// one from in there would leave it running after its own turn had passed. Work left
    /// for the dispatcher is never reached when the app is closing, and is reached straight
    /// away when it is not.
    /// </summary>
    public void Resume(string id)
    {
        if (Find(id) is not { } module || !_waiting.Add(id)) return;

        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!_waiting.Remove(id)) return;
            if (_host.StateOf(id) == ModuleState.Stopped && _isEnabled(module)) _host.Start(module);
        });
    }

    private IModule? Find(string id) => _host.Modules.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
}
