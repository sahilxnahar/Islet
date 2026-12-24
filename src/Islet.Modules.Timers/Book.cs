// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.Json.Serialization;

namespace Islet.Modules.Timers;

/// <summary>
/// A moment a given length of time from when it was set.
///
/// Kept twice. While Islet runs, <see cref="At"/> is the truth: it counts on a clock nobody
/// can set. That clock starts again with the computer, so the file has the date instead.
/// </summary>
internal sealed class Deadline
{
    public DateTime Utc { get; set; }

    [JsonIgnore]
    internal TimeSpan At { get; private set; }

    internal static Deadline After(TimeSpan length, IClock clock) =>
        new() { Utc = clock.UtcNow + length, At = clock.Elapsed + length };

    internal TimeSpan Left(IClock clock) => At - clock.Elapsed;

    /// <summary>Just read from the file: the date is all there is to go by.</summary>
    internal void Anchor(IClock clock)
    {
        Utc = Book.AsUtc(Utc);
        At = clock.Elapsed + (Utc - clock.UtcNow);
    }

    /// <summary>The clock on the wall may have moved. True when the date had to follow it.</summary>
    internal bool Follow(IClock clock)
    {
        var utc = clock.UtcNow + Left(clock);
        if ((utc - Utc).Duration() < TimeSpan.FromSeconds(1)) return false;
        Utc = utc;
        return true;
    }
}

/// <summary>A countdown.</summary>
internal sealed class Countdown
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>What somebody called it, or empty.</summary>
    public string Name { get; set; } = "";

    public TimeSpan Length { get; set; }

    /// <summary>When it ends, or ended. Null while it is held.</summary>
    public Deadline? Ends { get; set; }

    /// <summary>What was left when it was held.</summary>
    public TimeSpan Held { get; set; }

    [JsonIgnore]
    internal bool IsHeld => Ends is null;

    [JsonIgnore]
    internal string Title => Name.Length > 0 ? Name : Lengths.NameFor(Length);

    internal TimeSpan Left(IClock clock) => Ends?.Left(clock) ?? Held;

    internal bool IsOver(IClock clock) => Ends is { } ends && ends.Left(clock) <= TimeSpan.Zero;
}

/// <summary>Something to be told at a time.</summary>
internal sealed class Reminder
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Text { get; set; } = "";

    public TimeOnly Time { get; set; }

    /// <summary>The day, for one that happens once.</summary>
    public DateOnly? Date { get; set; }

    /// <summary>The days of the week, for one that repeats.</summary>
    public List<DayOfWeek> Days { get; set; } = [];

    /// <summary>False while a repeating one is switched off.</summary>
    public bool On { get; set; } = true;

    /// <summary>
    /// The last day that has been dealt with. A day and not a moment, so that Monday's
    /// reminder does not come a second time for somebody who flies west on Monday.
    /// </summary>
    public DateOnly HandledThrough { get; set; }

    /// <summary>When that was, to notice a clock that has since been put back.</summary>
    public DateTime HandledAtUtc { get; set; }

    /// <summary>Due since then, and nobody has answered. It is on disk so that a crash cannot lose it.</summary>
    public DateTime? WaitingSinceUtc { get; set; }

    /// <summary>How many times it came due without an answer.</summary>
    public int WaitingTimes { get; set; }

    public Deadline? Snoozed { get; set; }

    [JsonIgnore]
    internal bool Repeats => Days.Count > 0;

    /// <summary>Due, and not snoozed.</summary>
    [JsonIgnore]
    internal bool IsWaiting => WaitingSinceUtc is not null && Snoozed is null;
}

/// <summary>The stopwatch. Like <see cref="Deadline"/>, it is kept on both clocks.</summary>
internal sealed class Laps
{
    internal const int Most = 999;

    /// <summary>Counted before the last pause.</summary>
    public TimeSpan Before { get; set; }

    /// <summary>When it was last started. Null while it is not running.</summary>
    public DateTime? SinceUtc { get; set; }

    /// <summary>What it said at each lap.</summary>
    public List<TimeSpan> Marks { get; set; } = [];

    [JsonIgnore]
    internal TimeSpan Since { get; set; }

    [JsonIgnore]
    internal bool IsRunning => SinceUtc is not null;

    [JsonIgnore]
    internal bool IsClear => !IsRunning && Before == TimeSpan.Zero;

    internal TimeSpan Read(IClock clock) => IsRunning ? Before + (clock.Elapsed - Since) : Before;
}

/// <summary>Everything that has to survive a restart. The file is <c>reminders.json</c>.</summary>
internal sealed class Book
{
    public List<Countdown> Timers { get; set; } = [];

    public List<Reminder> Reminders { get; set; } = [];

    public Laps Stopwatch { get; set; } = new();

    [JsonIgnore]
    internal bool IsEmpty => Timers.Count == 0 && Reminders.Count == 0 && Stopwatch.IsClear;

    internal static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    /// <summary>Drops what a hand-edited file could contain and this could not live with.</summary>
    internal void Tidy()
    {
        Timers = [.. (Timers ?? []).Where(t => t is not null)];
        Reminders = [.. (Reminders ?? []).Where(r => r is not null)];
        Stopwatch ??= new Laps();
        Stopwatch.Marks ??= [];
        if (Stopwatch.Before < TimeSpan.Zero) Stopwatch.Before = TimeSpan.Zero;
        if (Stopwatch.SinceUtc is { } since) Stopwatch.SinceUtc = AsUtc(since);

        foreach (var timer in Timers)
        {
            timer.Name ??= "";
            timer.Length = Within(timer.Length);
            timer.Held = Within(timer.Held);
        }

        foreach (var reminder in Reminders)
        {
            reminder.Text ??= "";
            reminder.Days = [.. (reminder.Days ?? []).Where(Enum.IsDefined).Distinct()];
            reminder.HandledAtUtc = AsUtc(reminder.HandledAtUtc);
            if (reminder.WaitingSinceUtc is { } waiting) reminder.WaitingSinceUtc = AsUtc(waiting);
            else reminder.Snoozed = null;
        }

        static TimeSpan Within(TimeSpan length) =>
            length < Lengths.Shortest ? Lengths.Shortest : length > Lengths.Longest ? Lengths.Longest : length;
    }
}
