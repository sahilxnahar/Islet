// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>
/// Owns the modules and is the only thing that calls into them.
///
/// Every call is wrapped, because modules share this process: a module that throws
/// on Start should end up marked Failed in the settings list, not take the tray icon
/// and every other feature down with it.
/// </summary>
public sealed class ModuleHost
{
    private readonly List<IModule> _modules = [];
    private readonly Dictionary<string, ModuleState> _state = [];

    public IReadOnlyList<IModule> Modules => _modules;

    /// <summary>
    /// A module was started, was stopped, or failed to start. Raised by whatever asked for
    /// it, on that thread, after <see cref="StateOf"/> has the new answer.
    /// </summary>
    public event Action<IModule>? StateChanged;

    public void Register(IModule module)
    {
        ArgumentNullException.ThrowIfNull(module);

        if (_state.ContainsKey(module.Id))
            throw new InvalidOperationException($"Duplicate module id '{module.Id}'.");

        _modules.Add(module);
        _state[module.Id] = module.IsAvailable ? ModuleState.Stopped : ModuleState.Unavailable;

        if (!module.IsAvailable)
            Log.Write($"{module.Id} unavailable: {module.UnavailableReason}");
    }

    public ModuleState StateOf(string id) =>
        _state.TryGetValue(id, out var state) ? state : ModuleState.Stopped;

    public bool IsRunning(string id) => StateOf(id) == ModuleState.Running;

    public void Start(IModule module)
    {
        if (!module.IsAvailable || _state[module.Id] == ModuleState.Running) return;

        try
        {
            // Timed because at login this loop is the app. Warm it is under a second
            // for all of them; cold it is most of what somebody waits for, and
            // without a number per module there is no way to know which one to move
            // off the startup path.
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            module.Start();
            var took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;

            _state[module.Id] = ModuleState.Running;
            Log.Write($"{module.Id} started in {took,5:n0} ms");
        }
        catch (Exception ex)
        {
            _state[module.Id] = ModuleState.Failed;
            Log.Write($"{module.Id} failed to start: {ex}");
        }

        StateChanged?.Invoke(module);
    }

    public void Stop(IModule module)
    {
        if (_state[module.Id] != ModuleState.Running) return;

        try
        {
            module.Stop();
            Log.Write($"{module.Id} stopped");
        }
        catch (Exception ex)
        {
            Log.Write($"{module.Id} threw while stopping: {ex}");
        }
        finally
        {
            _state[module.Id] = ModuleState.Stopped;
        }

        StateChanged?.Invoke(module);
    }

    public void Toggle(IModule module)
    {
        if (IsRunning(module.Id)) Stop(module); else Start(module);
    }

    public void StartAll()
    {
        foreach (var module in _modules) Start(module);
    }

    public void StopAll()
    {
        foreach (var module in _modules) Stop(module);
    }
}
