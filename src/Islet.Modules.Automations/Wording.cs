// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;

namespace Islet.Modules.Automations;

/// <summary>A rule in a sentence, and the other things the page says about one.</summary>
internal static class Wording
{
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>"When unplugged, dim every screen and turn battery mode on."</summary>
    internal static string Sentence(Rule rule)
    {
        var sentence = $"{When(rule.When)}{If(rule.If)}, {Do(rule.Do)}";

        // A notice at the end can bring its own full stop.
        return sentence.EndsWith(".”", StringComparison.Ordinal) ? sentence : sentence + ".";
    }

    /// <summary>What somebody called it, or what sets it off and the first thing it does.</summary>
    internal static string NameOf(Rule rule)
    {
        if (rule.Name.Length > 0) return rule.Name;
        return rule.Do.Count == 0 ? When(rule.When) : $"{When(rule.When)}, {What(rule.Do[0])}{(rule.Do.Count > 1 ? " and more" : "")}";
    }

    internal static string When(Trigger when) => when.On switch
    {
        Happening.Unplugged => "When unplugged",
        Happening.PluggedIn => "When plugged in",
        Happening.BatteryBelow => $"When the battery falls below {when.Number}%",
        Happening.BatteryAbove => $"When the battery rises above {when.Number}%",
        Happening.AppStarts => $"When {App(when.Key, when.Name)} starts",
        Happening.AppCloses => $"When {App(when.Key, when.Name)} closes",
        Happening.AppInFront => $"When {App(when.Key, when.Name)} comes to the front",
        Happening.TimeOfDay => $"At {Time(when.At)} {OnDays(when.Days)}",
        Happening.Unlocked => "When this PC is unlocked",
        Happening.Woke => "When this PC wakes up",
        Happening.Idle => $"When nobody has touched this PC for {Minutes(when.Number)}",
        Happening.BackFromIdle => $"When somebody is back after {Minutes(when.Number)} or more",
        Happening.MonitorConnected => $"When {Which(when, "a monitor")} is connected",
        Happening.MonitorDisconnected => $"When {Which(when, "a monitor")} is disconnected",
        Happening.SoundDeviceAppears => $"When {Which(when, "a sound device")} appears",
        Happening.SoundDeviceGoes => $"When {Which(when, "a sound device")} goes away",
        Happening.WifiJoined => when.Key.Length > 0 ? $"When Wi-Fi joins “{when.Key}”" : "When Wi-Fi joins any network",
        Happening.WifiLeft => when.Key.Length > 0 ? $"When Wi-Fi leaves “{when.Key}”" : "When Wi-Fi leaves any network",
        _ => "When Islet starts",
    };

    /// <summary>For the list of things to choose from, before any of the details.</summary>
    internal static string Kind(Happening on) => on switch
    {
        Happening.Unplugged => "The laptop is unplugged",
        Happening.PluggedIn => "The laptop is plugged in",
        Happening.BatteryBelow => "The battery falls below a level",
        Happening.BatteryAbove => "The battery rises above a level",
        Happening.AppStarts => "An app starts",
        Happening.AppCloses => "An app closes",
        Happening.AppInFront => "An app comes to the front",
        Happening.TimeOfDay => "It is a time of day",
        Happening.Unlocked => "This PC is unlocked",
        Happening.Woke => "This PC wakes up",
        Happening.Idle => "Nobody has touched this PC for a while",
        Happening.BackFromIdle => "Somebody is back after a while",
        Happening.MonitorConnected => "A monitor is connected",
        Happening.MonitorDisconnected => "A monitor is disconnected",
        Happening.SoundDeviceAppears => "A sound device appears",
        Happening.SoundDeviceGoes => "A sound device goes away",
        Happening.WifiJoined => "Wi-Fi joins a network",
        Happening.WifiLeft => "Wi-Fi leaves a network",
        _ => "Islet starts",
    };

    private static string If(Conditions also)
    {
        var parts = new List<string>();
        if (also.Power == PowerIs.OnBattery) parts.Add("it is on battery");
        if (also.Power == PowerIs.PluggedIn) parts.Add("it is plugged in");
        if (also is { From: { } from, To: { } to }) parts.Add($"it is between {Time(from)} and {Time(to)}");
        if (also.Days.Count > 0) parts.Add($"it is {Days(also.Days, "or")}");
        if (also.App.Length > 0) parts.Add($"{App(also.App, also.AppName)} is running");
        return parts.Count == 0 ? "" : ", if " + Join(parts);
    }

    private static string Do(IReadOnlyList<Step> steps) => steps.Count == 0
        ? "do nothing yet"
        : Join([.. steps.Select(s => s.Wait > 0 ? $"{Seconds(s.Wait)} later {What(s)}" : What(s))]);

    /// <summary>One step in the middle of a sentence.</summary>
    internal static string What(Step step) => step.Do switch
    {
        StepKind.Open => $"open {FileName(step.Path)}",
        StepKind.Notice => $"say “{step.Text}”",
        _ => InASentence(step.Title),
    };

    /// <summary>One step on a line of its own.</summary>
    internal static string Line(Step step) => step.Do switch
    {
        StepKind.Open => $"Open {step.Path}",
        StepKind.Notice => $"Show the notice “{step.Text}”",
        _ => step.Title,
    };

    /// <summary>The end of a path, and the whole of a drive.</summary>
    internal static string FileName(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        return name.Length > 0 ? name : path;
    }

    /// <summary>"Dim every screen" to "dim every screen", and "GIF of a recording" left alone.</summary>
    private static string InASentence(string title) =>
        title.Length > 1 && char.IsUpper(title[0]) && char.IsLower(title[1]) ? char.ToLower(title[0], Culture) + title[1..] : title;

    internal static string App(string key, string name) => name.Length > 0 ? name : key.Length > 0 ? key : "an app";

    private static string Which(Trigger when, string any) => when.Key.Length == 0 ? any : when.Name.Length > 0 ? when.Name : any;

    internal static string Time(TimeOnly time) => time.ToString("t", Culture);

    /// <summary>The days of the week in the order this person's calendar has them.</summary>
    internal static IEnumerable<DayOfWeek> Week()
    {
        var first = (int)Culture.DateTimeFormat.FirstDayOfWeek;
        return Enumerable.Range(first, 7).Select(d => (DayOfWeek)(d % 7));
    }

    private static readonly DayOfWeek[] Weekdays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    private static string OnDays(IReadOnlyList<DayOfWeek> days) =>
        days.Count is 0 or 7 ? "every day"
        : IsWeekdays(days) ? "on weekdays"
        : IsWeekend(days) ? "at the weekend"
        : "on " + Days(days, "and");

    private static string Days(IReadOnlyList<DayOfWeek> days, string word) =>
        IsWeekdays(days) ? "a weekday"
        : IsWeekend(days) ? "the weekend"
        : Join([.. Week().Where(days.Contains).Select(Culture.DateTimeFormat.GetDayName)], word);

    private static bool IsWeekdays(IReadOnlyList<DayOfWeek> days) => days.Count == 5 && Weekdays.All(days.Contains);

    private static bool IsWeekend(IReadOnlyList<DayOfWeek> days) =>
        days.Count == 2 && days.Contains(DayOfWeek.Saturday) && days.Contains(DayOfWeek.Sunday);

    internal static string Join(IReadOnlyList<string> parts, string word = "and") => parts.Count switch
    {
        0 => "",
        1 => parts[0],
        _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} {word} {parts[^1]}",
    };

    internal static string Minutes(int minutes) =>
        minutes % 60 == 0 && minutes > 0 ? Count(minutes / 60, "hour") : Count(minutes, "minute");

    internal static string Seconds(int seconds) =>
        seconds % 60 == 0 && seconds > 0 ? Minutes(seconds / 60) : Count(seconds, "second");

    internal static string Count(int number, string thing) => $"{number.ToString(Culture)} {thing}{(number == 1 ? "" : "s")}";

    /// <summary>"today at 14:02", "yesterday at 09:00", "on 3 March at 09:00".</summary>
    internal static string Ago(DateTime utc, DateTime nowUtc, TimeZoneInfo zone)
    {
        var then = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        var today = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone).Date;
        var day = then.Date == today ? "today" : then.Date == today.AddDays(-1) ? "yesterday" : $"on {then.ToString("d MMMM", Culture)}";
        return $"{day} at {then.ToString("t", Culture)}";
    }
}
