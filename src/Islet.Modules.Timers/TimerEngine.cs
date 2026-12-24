// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Timers;

/// <summary>Something that is due and has not been answered.</summary>
/// <param name="DueUtc">When it was meant to be, however late it is.</param>
/// <param name="Late">How late Islet was in saying so. Zero when it was on time.</param>
/// <param name="Times">How many times it came due without an answer.</param>
internal sealed record DueItem(Guid Id, bool IsReminder, string Title, DateTime DueUtc, TimeSpan Late, int Times);

/// <summary>
/// The timers, the stopwatch and the reminders, and the one alarm that is set for whichever
/// comes next.
///
/// It can be asked to look at any moment: when the alarm rings, on waking, after a restart,
/// when the clock is changed. What has come due since is due, and nothing comes due twice.
/// What is due stays due, on disk as well, until somebody answers.
/// </summary>
internal sealed class TimerEngine : IDisposable
{
    /// <summary>Later than this and it is called late.</summary>
    internal static readonly TimeSpan OnTime = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How far the clock may go back without anything coming due again. Windows puts the clock
    /// right by a second or two all the time.
    /// </summary>
    private static readonly TimeSpan SmallCorrection = TimeSpan.FromMinutes(5);

    private readonly IClock _clock;
    private readonly IAlarm _alarm;
    private readonly Func<Book, bool> _save;

    /// <summary>What has been said already, and how late it was.</summary>
    private readonly Dictionary<Guid, TimeSpan> _said = [];

    private bool _disposed;

    internal TimerEngine(IClock clock, IAlarm alarm, Book book, Func<Book, bool> save)
    {
        _clock = clock;
        _alarm = alarm;
        _save = save;
        Book = book;

        foreach (var timer in book.Timers) timer.Ends?.Anchor(clock);
        foreach (var reminder in book.Reminders) reminder.Snoozed?.Anchor(clock);
        if (book.Stopwatch.SinceUtc is { } since) book.Stopwatch.Since = clock.Elapsed - Later(clock.UtcNow - since);

        _alarm.Rang += Look;
        _clock.Jumped += Look;

        // A clock that went back while Islet was closed must not make a stopwatch negative.
        static TimeSpan Later(TimeSpan passed) => passed < TimeSpan.Zero ? TimeSpan.Zero : passed;
    }

    internal Book Book { get; }

    internal IClock Clock => _clock;

    /// <summary>Oldest first.</summary>
    internal IReadOnlyList<DueItem> Due { get; private set; } = [];

    /// <summary>True when the last change is not on disk.</summary>
    internal bool SaveFailed { get; private set; }

    /// <summary>When the alarm is set for, or null when nothing is waited for.</summary>
    internal DateTime? NextUtc { get; private set; }

    /// <summary>Something is different: a timer, a reminder, or what is due.</summary>
    internal event Action? Changed;

    /// <summary>Something has just come due. After <see cref="Changed"/>.</summary>
    internal event Action? Rang;

    // ---- timers ----

    internal Countdown StartTimer(TimeSpan length, string? name = null)
    {
        var timer = new Countdown { Name = (name ?? "").Trim(), Length = length, Ends = Deadline.After(length, _clock) };
        Book.Timers.Add(timer);
        Save();
        return timer;
    }

    internal void Hold(Guid id) => Timer(id, timer =>
    {
        if (timer.IsHeld || timer.IsOver(_clock)) return;
        timer.Held = timer.Left(_clock);
        timer.Ends = null;
    });

    internal void Resume(Guid id) => Timer(id, timer =>
    {
        if (timer.IsHeld) timer.Ends = Deadline.After(timer.Held, _clock);
    });

    /// <summary>From the beginning, whether it was running, held or over.</summary>
    internal void Restart(Guid id) => Timer(id, timer =>
    {
        _said.Remove(id);
        timer.Ends = Deadline.After(timer.Length, _clock);
    });

    private void Timer(Guid id, Action<Countdown> change)
    {
        if (Book.Timers.Find(t => t.Id == id) is not { } timer) return;
        change(timer);
        Save();
    }

    // ---- the stopwatch ----

    internal void ToggleStopwatch()
    {
        var watch = Book.Stopwatch;
        if (watch.IsRunning)
        {
            watch.Before = watch.Read(_clock);
            watch.SinceUtc = null;
        }
        else
        {
            watch.Since = _clock.Elapsed;
            watch.SinceUtc = _clock.UtcNow;
        }

        Save();
    }

    internal void Lap()
    {
        var watch = Book.Stopwatch;
        if (!watch.IsRunning || watch.Marks.Count >= Laps.Most) return;
        watch.Marks.Add(watch.Read(_clock));
        Save();
    }

    internal void ClearStopwatch()
    {
        Book.Stopwatch = new Laps();
        Save();
    }

    // ---- reminders ----

    /// <summary>Adds it, or replaces the one with the same id. It counts from now.</summary>
    internal void Put(Reminder reminder)
    {
        FromNow(reminder);
        reminder.WaitingSinceUtc = null;
        reminder.WaitingTimes = 0;
        reminder.Snoozed = null;
        _said.Remove(reminder.Id);

        var at = Book.Reminders.FindIndex(r => r.Id == reminder.Id);
        if (at < 0) Book.Reminders.Add(reminder);
        else Book.Reminders[at] = reminder;
        Save();
    }

    /// <summary>
    /// Off keeps it and says nothing. Back on, it counts from now: whoever switched it off did
    /// not want to be told on switching it on what they had missed.
    /// </summary>
    internal void Switch(Guid id, bool on)
    {
        if (Book.Reminders.Find(r => r.Id == id) is not { } reminder || reminder.On == on) return;
        reminder.On = on;
        if (on) FromNow(reminder);
        Save();
    }

    private void FromNow(Reminder reminder)
    {
        reminder.HandledAtUtc = _clock.UtcNow;
        reminder.HandledThrough = reminder.Repeats
            ? ReminderTimes.PassedThrough(reminder.Time, _clock.UtcNow, _clock.Zone)
            : (reminder.Date ?? DateOnly.MinValue.AddDays(1)).AddDays(-1);
    }

    /// <summary>Takes a timer or a reminder away altogether.</summary>
    internal void Remove(Guid id)
    {
        _said.Remove(id);
        Book.Timers.RemoveAll(t => t.Id == id);
        Book.Reminders.RemoveAll(r => r.Id == id);
        Save();
    }

    // ---- answers ----

    /// <summary>Dealt with. A repeating reminder comes again on its next day; anything else is finished.</summary>
    internal void Answer(params Guid[] ids)
    {
        foreach (var id in ids)
        {
            _said.Remove(id);
            Book.Timers.RemoveAll(t => t.Id == id);

            if (Book.Reminders.Find(r => r.Id == id) is not { } reminder) continue;
            reminder.WaitingSinceUtc = null;
            reminder.WaitingTimes = 0;
            reminder.Snoozed = null;
            if (!reminder.Repeats) Book.Reminders.Remove(reminder);
        }

        Save();
    }

    internal void Snooze(TimeSpan length, params Guid[] ids)
    {
        foreach (var id in ids)
        {
            _said.Remove(id);
            if (Book.Timers.Find(t => t.Id == id) is { } timer) timer.Ends = Deadline.After(length, _clock);
            if (Book.Reminders.Find(r => r.Id == id) is { WaitingSinceUtc: not null } reminder) reminder.Snoozed = Deadline.After(length, _clock);
        }

        Save();
    }

    // ---- looking ----

    private void Save() => Look(changed: true);

    /// <summary>Finds what has come due, and sets the alarm for what comes next.</summary>
    internal void Look() => Look(changed: false);

    private void Look(bool changed)
    {
        if (_disposed) return;

        var now = _clock.UtcNow;
        var fresh = false;
        var due = new List<DueItem>();
        DateTime? next = null;

        foreach (var timer in Book.Timers)
        {
            if (timer.Ends is not { } ends) continue;
            changed |= ends.Follow(_clock);

            if (timer.IsOver(_clock)) due.Add(new DueItem(timer.Id, false, timer.Title, ends.Utc, Say(timer.Id, ends.Utc), 1));
            else Wait(ends.Utc);
        }

        foreach (var reminder in Book.Reminders)
        {
            if (reminder.Snoozed is { } snoozed) changed |= snoozed.Follow(_clock);
            if (reminder.On) ComeDue(reminder);

            var rings = reminder.WaitingSinceUtc;
            if (reminder.Snoozed is { } until)
            {
                if (until.Left(_clock) > TimeSpan.Zero)
                {
                    Wait(until.Utc);
                }
                else
                {
                    rings = until.Utc;
                    reminder.Snoozed = null;
                    changed = true;
                }
            }

            if (reminder.IsWaiting)
            {
                due.Add(new DueItem(reminder.Id, true, reminder.Text, reminder.WaitingSinceUtc!.Value,
                    Say(reminder.Id, rings!.Value), Math.Max(1, reminder.WaitingTimes)));
            }

            if (ReminderTimes.Next(reminder, now, _clock.Zone) is { } later) Wait(later);
        }

        if (Book.Stopwatch is { IsRunning: true } watch)
        {
            var since = now - (_clock.Elapsed - watch.Since);
            if ((since - watch.SinceUtc!.Value).Duration() >= TimeSpan.FromSeconds(1))
            {
                watch.SinceUtc = since;
                changed = true;
            }
        }

        due.Sort((a, b) => a.DueUtc.CompareTo(b.DueUtc));
        Due = due;

        NextUtc = next;
        if (next is { } at) _alarm.Set(at);
        else _alarm.Clear();

        // While something waits for an answer as well: the notice says when it finished, and
        // that has to stay true if the clock is put right.
        _clock.Listen(next is not null || due.Count > 0 || Book.Stopwatch.IsRunning);

        // Before anybody is told, so that what is on the screen is on the disk.
        if (changed) SaveFailed = !_save(Book);

        Changed?.Invoke();
        if (fresh) Rang?.Invoke();

        void Wait(DateTime utc)
        {
            if (next is null || utc < next) next = utc;
        }

        void ComeDue(Reminder reminder)
        {
            // Handled at a moment that has not come yet: the clock has been put back.
            if (reminder.Repeats && reminder.HandledAtUtc > now + SmallCorrection)
            {
                FromNow(reminder);
                changed = true;
            }

            if (ReminderTimes.Due(reminder, now, _clock.Zone) is not { } missed) return;

            reminder.WaitingTimes = (reminder.WaitingSinceUtc is null ? 0 : reminder.WaitingTimes) + missed.Times;
            reminder.WaitingSinceUtc = missed.LastUtc;
            reminder.Snoozed = null;
            reminder.HandledThrough = missed.LastDay;
            reminder.HandledAtUtc = now;
            _said.Remove(reminder.Id);
            changed = true;
        }

        // How late it was the first time it was said, which is what it goes on saying.
        TimeSpan Say(Guid id, DateTime rang)
        {
            if (_said.TryGetValue(id, out var late)) return late;
            late = now - rang;
            if (late < OnTime) late = TimeSpan.Zero;
            _said[id] = late;
            fresh = true;
            return late;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _alarm.Rang -= Look;
        _clock.Jumped -= Look;
        _clock.Listen(false);
        _alarm.Dispose();
    }
}
