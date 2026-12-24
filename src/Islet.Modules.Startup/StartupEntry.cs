// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Startup;

/// <summary>Where Windows was told to start something.</summary>
internal enum StartupSource
{
    UserRun,
    UserRun32,
    UserRunOnce,
    MachineRun,
    MachineRun32,
    MachineRunOnce,
    UserPolicyRun,
    MachinePolicyRun,
    UserFolder,
    CommonFolder,
    PackagedApp,
    ScheduledTask,
}

/// <summary>Which page of Windows can change an entry Islet cannot.</summary>
internal enum WindowsPage
{
    StartupApps,
    TaskScheduler,
}

/// <summary>Why switching something off deserves a second thought.</summary>
internal enum Caution
{
    None,
    Security,
    DeviceHelper,
}

/// <summary>One thing that starts at sign-in.</summary>
internal sealed record StartupEntry
{
    internal required StartupSource Source { get; init; }

    /// <summary>What it is called where it is registered: a value name, a file name, a task path.</summary>
    internal required string Key { get; init; }

    internal required string Name { get; init; }

    /// <summary>What the file says about itself. Not a checked signature.</summary>
    internal string? Publisher { get; init; }

    /// <summary>The command exactly as registered, with its variables expanded.</summary>
    internal string Command { get; init; } = "";

    internal ParsedCommand? Parsed { get; init; }

    internal bool IsOn { get; init; } = true;

    internal DateTime? SwitchedOffAt { get; init; }

    /// <summary>A packaged app's own folders. Everything in them belongs to the app.</summary>
    internal IReadOnlyList<string> PackageFolders { get; init; } = [];

    /// <summary>How long after sign-in Windows waits before starting it, when it was told to wait.</summary>
    internal TimeSpan? Delay { get; init; }

    /// <summary>One of the tasks Windows ships with, rather than something that was installed.</summary>
    internal bool IsPartOfWindows { get; init; }

    internal Caution Caution { get; init; }

    /// <summary>A plain fact worth a sentence of its own, such as a policy holding it on.</summary>
    internal string? Note { get; init; }

    internal bool RunsOnce => Source is StartupSource.UserRunOnce or StartupSource.MachineRunOnce;

    /// <summary>Registered, and the program it names is not there any more.</summary>
    internal bool IsLeftover => Parsed is { Presence: FilePresence.Missing };

    internal string Id => $"{Source}|{Key}";

    /// <summary>
    /// Whether this module will switch it. Only the two places where the record is in
    /// the user's own part of the registry and the switch has been proved.
    /// </summary>
    internal bool CanChange => Source is StartupSource.UserRun or StartupSource.UserFolder;

    /// <summary>Null when no page of Windows shows it either: one-time jobs and policies.</summary>
    internal WindowsPage? Page => Source switch
    {
        StartupSource.ScheduledTask => WindowsPage.TaskScheduler,
        StartupSource.UserRunOnce or StartupSource.MachineRunOnce
            or StartupSource.UserPolicyRun or StartupSource.MachinePolicyRun => null,
        _ => WindowsPage.StartupApps,
    };
}
