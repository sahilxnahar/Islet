// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Automations;

/// <summary>What sets a rule off. The names are in the saved file, so they never change.</summary>
internal enum Happening
{
    Unplugged,
    PluggedIn,
    BatteryBelow,
    BatteryAbove,
    AppStarts,
    AppCloses,
    AppInFront,
    TimeOfDay,
    Unlocked,
    Woke,
    Idle,
    BackFromIdle,
    MonitorConnected,
    MonitorDisconnected,
    SoundDeviceAppears,
    SoundDeviceGoes,
    WifiJoined,
    WifiLeft,
    IsletStarts,
}

/// <summary>The "when" of a rule. Which of the fields count depends on <see cref="On"/>.</summary>
internal sealed record Trigger
{
    public Happening On { get; init; }

    /// <summary>A percentage of the battery, or minutes without anybody there.</summary>
    public int Number { get; init; }

    /// <summary>
    /// Which one: a program's file name in small letters, a monitor's or a sound device's id,
    /// or the name of a network. Empty for any, except for an app, where there is no "any".
    /// </summary>
    public string Key { get; init; } = "";

    /// <summary>What to call it.</summary>
    public string Name { get; init; } = "";

    public TimeOnly At { get; init; }

    /// <summary>None means every day.</summary>
    public IReadOnlyList<DayOfWeek> Days { get; init; } = [];

    internal bool IsApp => On is Happening.AppStarts or Happening.AppCloses or Happening.AppInFront;

    internal bool IsBattery => On is Happening.BatteryBelow or Happening.BatteryAbove;

    internal bool IsIdle => On is Happening.Idle or Happening.BackFromIdle;

    internal bool IsMonitor => On is Happening.MonitorConnected or Happening.MonitorDisconnected;

    internal bool IsSound => On is Happening.SoundDeviceAppears or Happening.SoundDeviceGoes;

    internal bool IsWifi => On is Happening.WifiJoined or Happening.WifiLeft;

    /// <summary>
    /// Whether something a rule does could bring this about. Nothing a rule can do pulls out a
    /// cable, unlocks the PC or changes the time.
    /// </summary>
    internal bool CanBeCausedByARule => IsApp || IsMonitor || IsSound || IsWifi || On is Happening.BackFromIdle;
}

internal enum PowerIs
{
    Either,
    OnBattery,
    PluggedIn,
}

/// <summary>The "if" of a rule. Everything that is filled in has to be true.</summary>
internal sealed record Conditions
{
    public PowerIs Power { get; init; }

    /// <summary>Both or neither. A range that ends before it begins goes over midnight.</summary>
    public TimeOnly? From { get; init; }

    public TimeOnly? To { get; init; }

    /// <summary>None means every day.</summary>
    public IReadOnlyList<DayOfWeek> Days { get; init; } = [];

    /// <summary>The file name of a program that has to be running, or empty.</summary>
    public string App { get; init; } = "";

    public string AppName { get; init; } = "";

    internal bool HasHours => From is not null && To is not null;
}

internal enum StepKind
{
    Command,
    Open,
    Notice,
}

/// <summary>One thing a rule does.</summary>
internal sealed record Step
{
    public StepKind Do { get; init; }

    /// <summary>Seconds to wait first.</summary>
    public int Wait { get; init; }

    /// <summary>The module that offers the command, and what it was called.</summary>
    public string Module { get; init; } = "";

    public string ModuleName { get; init; } = "";

    /// <summary>The command's own id.</summary>
    public string Command { get; init; } = "";

    /// <summary>
    /// What the command said it would do when it was chosen. Kept because one id can mean two
    /// opposite things: see <see cref="KnownCommands"/>.
    /// </summary>
    public string Title { get; init; } = "";

    /// <summary>A whole path that somebody picked. Never anything after it.</summary>
    public string Path { get; init; } = "";

    public string Text { get; init; } = "";
}

internal sealed record Rule
{
    internal const int MostRules = 100, MostSteps = 20, LongestName = 60, LongestText = 200, LongestWait = 3600;

    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Empty when nobody gave it one; <see cref="Wording.NameOf"/> has something to say either way.</summary>
    public string Name { get; init; } = "";

    /// <summary>The switch. False for anything new that nobody has looked at.</summary>
    public bool On { get; init; }

    public Trigger When { get; init; } = new();

    public Conditions If { get; init; } = new();

    public IReadOnlyList<Step> Do { get; init; } = [];

    /// <summary>What is missing before this can be a rule, or null. Said to the person writing it.</summary>
    internal string? Missing()
    {
        if (When.IsApp && When.Key.Length == 0) return "Choose which app sets it off.";
        if (If.App.Length == 0 && If.AppName.Length > 0) return "Choose which app has to be running.";
        if (Do.Count == 0) return "Add at least one thing for it to do.";

        for (var i = 0; i < Do.Count; i++)
        {
            var step = Do[i];
            if (step.Do == StepKind.Notice && step.Text.Length == 0) return $"Step {i + 1} is a notice with nothing in it. Write what it should say.";
            if (step.Do == StepKind.Open && !Opener.IsWholePath(step.Path)) return $"Step {i + 1} does not say what to open.";
            if (step.Do == StepKind.Command && (step.Command.Length == 0 || step.Module.Length == 0)) return $"Step {i + 1} does not say what to do.";
        }

        return null;
    }

    /// <summary>JSON can put null anywhere, whatever the types say, and any number.</summary>
    internal Rule Tidied()
    {
        var when = When ?? new Trigger();
        var also = If ?? new Conditions();
        var hours = also is { From: not null, To: not null };

        return this with
        {
            Id = Id == Guid.Empty ? Guid.NewGuid() : Id,
            Name = Line(Name, LongestName),
            When = when with
            {
                Number = when.IsBattery ? Math.Clamp(when.Number, 1, 99) : when.IsIdle ? Math.Clamp(when.Number, 1, 24 * 60) : 0,
                Key = when.IsApp ? Apps.KeyOf(when.Key) ?? "" : Line(when.Key, 1000),
                Name = Line(when.Name, LongestText),
                Days = Week(when.Days),
            },
            If = also with
            {
                From = hours ? also.From : null,
                To = hours ? also.To : null,
                Days = Week(also.Days),
                App = Apps.KeyOf(also.App) ?? "",
                AppName = Line(also.AppName, LongestText),
            },
            Do =
            [
                .. (Do ?? []).Where(s => s is not null).Take(MostSteps).Select(s => s with
                {
                    Wait = Math.Clamp(s.Wait, 0, LongestWait),
                    Module = Line(s.Module, LongestText),
                    ModuleName = Line(s.ModuleName, LongestText),
                    Command = Line(s.Command, LongestText),
                    Title = Line(s.Title, LongestText),
                    Path = (s.Path ?? "").Trim(),
                    Text = Line(s.Text, LongestText),
                }),
            ],
        };
    }

    private static DayOfWeek[] Week(IReadOnlyList<DayOfWeek>? days)
    {
        var chosen = (days ?? []).Where(Enum.IsDefined).Distinct().Order().ToArray();
        return chosen.Length == 7 ? [] : chosen;
    }

    /// <summary>One line, without anything that would not show.</summary>
    internal static string Line(string? text, int longest)
    {
        var line = new string([.. (text ?? "").Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
        return line.Length <= longest ? line : line[..longest].TrimEnd();
    }
}
