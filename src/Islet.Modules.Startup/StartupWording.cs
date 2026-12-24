// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Startup;

/// <summary>
/// Every sentence and every number the page shows, over plain data.
///
/// The rule for all of it: a figure is never shown without what it covers. "4 min of
/// processor time" is alarming or trivial depending on whether that is since this
/// morning or since last week.
/// </summary>
internal static class StartupWording
{
    internal static string Duration(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;

        // Rounded first, so 59.97 s reads as a minute and not as "60 s".
        if (time.TotalSeconds < 9.95) return string.Create(CultureInfo.CurrentCulture, $"{time.TotalSeconds:0.0} s");

        var seconds = (long)Math.Round(time.TotalSeconds);
        if (seconds < 60) return $"{seconds} s";
        if (seconds < 3600) return seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds / 60} min {seconds % 60} s";

        var minutes = seconds / 60;
        return minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
    }

    internal static string Bytes(long bytes)
    {
        const double Mega = 1024 * 1024;
        var mega = Math.Max(0, bytes) / Mega;
        return mega >= 1024 ? string.Create(CultureInfo.CurrentCulture, $"{mega / 1024:0.0} GB")
            : mega >= 1 ? string.Create(CultureInfo.CurrentCulture, $"{mega:0} MB")
            : "under 1 MB";
    }

    internal static string Where(StartupEntry entry) => entry.Source switch
    {
        StartupSource.UserRun => $"Your Run key in the registry, as \u201c{entry.Key}\u201d",
        StartupSource.UserRun32 => $"Your 32-bit Run key in the registry, as \u201c{entry.Key}\u201d",
        StartupSource.UserRunOnce => $"Your RunOnce key in the registry, as \u201c{entry.Key}\u201d",
        StartupSource.MachineRun => $"Everybody's Run key in the registry, as \u201c{entry.Key}\u201d",
        StartupSource.MachineRun32 => $"Everybody's 32-bit Run key in the registry, as \u201c{entry.Key}\u201d",
        StartupSource.MachineRunOnce => $"Everybody's RunOnce key in the registry, as \u201c{entry.Key}\u201d",
        StartupSource.UserPolicyRun or StartupSource.MachinePolicyRun => $"A policy in the registry, as \u201c{entry.Key}\u201d",
        StartupSource.UserFolder => $"Your Startup folder, as \u201c{entry.Key}\u201d",
        StartupSource.CommonFolder => $"Everybody's Startup folder, as \u201c{entry.Key}\u201d",
        StartupSource.PackagedApp => "The app's own manifest",
        _ => $"Task Scheduler, as {entry.Key}",
    };

    /// <summary>Why there is no switch, or null when there is one.</summary>
    internal static string? WhyNoSwitch(StartupEntry entry) => entry.Source switch
    {
        StartupSource.UserRun or StartupSource.UserFolder => null,

        StartupSource.MachineRun or StartupSource.MachineRun32 or StartupSource.CommonFolder =>
            "This one is registered for everybody who uses this computer, so switching it needs administrator, which Islet never asks for.",

        StartupSource.UserRunOnce or StartupSource.MachineRunOnce =>
            "It runs once and Windows then removes it by itself, so there is nothing to switch off.",

        StartupSource.UserPolicyRun or StartupSource.MachinePolicyRun =>
            "It is set by policy, which only an administrator can change.",

        StartupSource.PackagedApp =>
            "Windows keeps this switch with the app itself. Islet reads it but does not write it: Windows' own page does.",

        StartupSource.ScheduledTask when entry.IsPartOfWindows =>
            "It is part of Windows. Changing it needs administrator, and is rarely a good idea.",

        StartupSource.ScheduledTask =>
            "Most scheduled tasks need administrator to change, so Islet leaves them all to Task Scheduler.",

        _ => "Islet has never seen Windows act on this kind of entry, so it does not offer to switch it.",
    };

    internal static string PageButton(WindowsPage page) =>
        page == WindowsPage.TaskScheduler ? "Open Task Scheduler" : "Open Windows' startup page";

    /// <summary>What is said before switching off something that might matter. Null when nothing is.</summary>
    internal static string? Warning(StartupEntry entry) => entry.Caution switch
    {
        Caution.Security =>
            $"{entry.Name} looks like security software. With it off, this computer may be less protected from the next time you sign in, and nothing will remind you.",
        Caution.DeviceHelper =>
            $"{entry.Name} comes from a hardware maker{(entry.Publisher is { } maker ? $", {maker}" : "")}. Special keys, sound, the touchpad or lighting may stop working until it is switched back on.",
        _ => null,
    };

    /// <summary>The one figure here that is a start-up cost, with its history if there is any.</summary>
    internal static string Launch(MeasuredEntry entry)
    {
        var launch = entry.Launch!;
        var text = $"Windows took {Duration(launch.Took)} to start it at your last sign-in, and everything after it waited.";
        if (entry.Earlier.Count == 0) return text;

        var least = entry.Earlier.Min(l => l.Took);
        var most = entry.Earlier.Max(l => l.Took);
        return entry.Earlier.Count == 1
            ? $"{text} The time before, it took {Duration(least)}."
            : $"{text} In the {entry.Earlier.Count} sign-ins before that it took between {Duration(least)} and {Duration(most)}.";
    }

    internal static string WhyNoLaunch(StartupEntry entry, bool logWasRead)
    {
        if (!LaunchLog.IsLogged(entry)) return "Windows does not record how long this kind of entry takes to start.";
        if (!logWasRead) return "Windows' record of start times could not be read.";
        return "Windows has no record of starting it at your last sign-in, perhaps because it was added since.";
    }

    /// <summary>What the running processes have used, and since when.</summary>
    internal static string Running(MeasuredEntry entry, DateTime now, DateTime? signedIn)
    {
        var cost = entry.Running;
        if (cost is null) return NotRunning(entry.Entry);

        var age = now - cost.StartedUtc;
        var text = $"{Count(cost.Processes)} running. {Duration(cost.Processor)} of processor time is everything since " +
                   $"{(cost.Processes == 1 ? "it" : "each")} started, over {Duration(age)}, not just the start.";

        // Hours of processor time mean little to most people; a share of one core means something.
        var share = age > TimeSpan.FromMinutes(1) ? cost.Processor / age : 0;
        if (share >= 0.01) text += string.Create(CultureInfo.CurrentCulture, $" That averages {share * 100:0}% of one processor core.");

        if (signedIn is { } since && cost.StartedUtc - since > TimeSpan.FromMinutes(30))
        {
            text += $" The oldest of these started {Duration(cost.StartedUtc - since)} after you signed in, so none of this is from signing in.";
        }

        if (!entry.Entry.IsOn) text += " It is switched off here, so something else started it.";

        if (cost.AlsoStarted.Count > 0)
        {
            text += $" It also started {List(cost.AlsoStarted)}, not counted here.";
        }

        return text;
    }

    private static string NotRunning(StartupEntry entry)
    {
        if (entry.IsLeftover) return "The program it names is not there any more, so nothing starts.";
        if (entry.Parsed is { IsHosted: true })
            return $"It runs inside {CommandLine.FileName(entry.Parsed.Program)}, which many things share, so nothing running can be credited to it.";
        if (entry.Parsed is null && entry.Source == StartupSource.ScheduledTask)
            return "It runs inside Windows' own task host, so it has no figures of its own.";
        return "Nothing of its own is running now, so there is no processor time or memory to show. It may have finished its work and gone.";
    }

    private static string Count(int processes) => processes == 1 ? "One process" : $"{processes} processes";

    internal static string List(IReadOnlyList<string> names)
    {
        const int Shown = 4;
        if (names.Count == 1) return names[0];
        if (names.Count > Shown) return $"{string.Join(", ", names.Take(Shown))} and {names.Count - Shown} more";
        return $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
    }

    internal static string Leftover(StartupEntry entry) =>
        $"A leftover: {entry.Parsed!.Subject} is not there any more. " +
        (entry.IsOn ? "Windows still tries to start it each time you sign in." : "It is switched off, so Windows does not try.");

    internal static string Summary(StartupReport report)
    {
        var on = report.Entries.Count(e => e.Entry is { IsOn: true, IsPartOfWindows: false, IsLeftover: false });
        var text = on == 1 ? "One thing starts when you sign in" : $"{on} things start when you sign in";
        text += ", besides Windows' own tasks.";

        if (report.Queue.Count == 0) return text;

        var total = TimeSpan.FromTicks(report.Queue.Sum(l => l.Took.Ticks));
        var slowest = report.Queue.OrderByDescending(l => l.Took).Take(2)
            .Select(l => $"{NameOf(report, l)} ({Duration(l.Took)})").ToList();

        return $"{text} At your last sign-in Windows spent {Duration(total)} starting {report.Queue.Count} of them one after another. " +
               $"The slowest {(slowest.Count == 1 ? "was" : "were")} {List(slowest)}.";
    }

    internal static string NameOf(StartupReport report, LaunchRecord launch) =>
        report.Entries.FirstOrDefault(e => e.Launch == launch)?.Entry.Name ?? launch.Command.Split('"')[0];

    /// <summary>What a screen reader hears for the whole row, in the order it matters.</summary>
    internal static string Spoken(MeasuredEntry entry, DateTime now, DateTime? signedIn, bool logWasRead) =>
        string.Join(' ', new[]
        {
            entry.Entry.IsLeftover ? Leftover(entry.Entry) : null,
            entry.Launch is null ? WhyNoLaunch(entry.Entry, logWasRead) : Launch(entry),
            entry.Entry.IsLeftover ? null : Running(entry, now, signedIn),
            entry.Running is null ? null : $"Memory {Bytes(entry.Running.PrivateBytes)}.",
            WhyNoSwitch(entry.Entry),
        }.Where(s => s is not null));
}
