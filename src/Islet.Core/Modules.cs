namespace Islet.Core;

/// <summary>
/// What every feature in the suite implements.
///
/// Modules live in ONE process, not one process each. That is the whole memory
/// strategy: PowerToys runs a process per module and ends up in the hundreds of
/// megabytes, which is exactly the outcome this project exists to avoid. The cost
/// of sharing a process is that a module which throws can take the host down with
/// it, so <see cref="ModuleHost"/> isolates every call it makes into one.
/// </summary>
public interface IModule
{
    /// <summary>Stable identifier. Used as a settings key, so never change it.</summary>
    string Id { get; }

    /// <summary>Shown in the settings list.</summary>
    string Name { get; }

    /// <summary>One line, plain language, no jargon.</summary>
    string Description { get; }

    /// <summary>
    /// False when the machine cannot run this module at all — a feature needing
    /// Windows 11 rounded corners on a Windows 10 box, say. An unavailable module is
    /// shown greyed with <see cref="UnavailableReason"/> rather than hidden, because
    /// silently missing features look like bugs.
    /// </summary>
    bool IsAvailable => true;

    string? UnavailableReason => null;

    /// <summary>
    /// Whether this module runs on a fresh install, before anyone has chosen
    /// anything. True for a module that only shows you something. False for any
    /// module that changes how the machine behaves: a first run must not silently
    /// swap your power plan, mute your notifications or move your windows about.
    /// </summary>
    bool EnabledByDefault => true;

    /// <summary>
    /// Switch the module on. Called on the UI thread. Nothing expensive should happen
    /// before this: a module the user has not enabled must cost nothing but the few
    /// bytes of its own instance.
    /// </summary>
    void Start();

    /// <summary>Switch it off and release everything it holds.</summary>
    void Stop();
}

/// <summary>A module that contributes a page to the settings window.</summary>
public interface IConfigurableModule : IModule
{
    object CreateSettingsView();
}

public enum ModuleState
{
    Stopped = 0,
    Running = 1,
    /// <summary>Start() threw. The module is off and the host has logged why.</summary>
    Failed = 2,
    Unavailable = 3,
}
