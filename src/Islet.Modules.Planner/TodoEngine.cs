// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Modules.Timers;

namespace Islet.Modules.Planner;

/// <summary>Something that has come due and is on the notice.</summary>
/// <param name="Missed">How many times it came round before this.</param>
internal sealed record DueTodo(Guid Id, string Text, DateOnly Day, TimeOnly? Time, bool IsLate, int Missed);

/// <summary>
/// The list, what is due on it, and the one alarm that is set for whatever comes next.
///
/// Like the reminders of the Timers module it can be asked to look at any moment: when the
/// alarm rings, on waking, after a restart, when the clock is changed. What has come due since
/// is said, once, and late if it is late. That it was said is on the disk before it is on the
/// screen, so a restart does not say it again, and neither does a clock that is put back.
/// </summary>
internal sealed class TodoEngine : IDisposable
{
    /// <summary>Later than this and it is called late.</summary>
    private static readonly TimeSpan OnTime = TimeSpan.FromMinutes(1);

    private const int MostUndo = 20;

    /// <summary>Something that can be put back: each to-do as it was, and where.</summary>
    /// <param name="What">For the button. Never what the to-do says.</param>
    private sealed record Step(string What, List<(Guid Id, Todo? Before, int At)> Changes);

    private readonly IClock _clock;
    private readonly IAlarm _alarm;
    private readonly Func<TodoBook, bool> _save;
    private readonly Func<TimeOnly?> _morning;
    private readonly List<Step> _steps = [];
    private readonly List<DueTodo> _due = [];
    private bool _disposed;

    /// <param name="morning">When a to-do without a time is said. Null for never.</param>
    internal TodoEngine(IClock clock, IAlarm alarm, TodoBook book, Func<TodoBook, bool> save, Func<TimeOnly?> morning)
    {
        (_clock, _alarm, Book, _save, _morning) = (clock, alarm, book, save, morning);
        _alarm.Rang += Look;
        _clock.Jumped += Look;
    }

    internal TodoBook Book { get; }

    internal IClock Clock => _clock;

    internal DateOnly Today => Moments.Today(_clock.UtcNow, _clock.Zone);

    /// <summary>On the notice, oldest first.</summary>
    internal IReadOnlyList<DueTodo> Due { get; private set; } = [];

    /// <summary>True when the last change is not on disk.</summary>
    internal bool SaveFailed { get; private set; }

    internal DateTime? NextUtc { get; private set; }

    /// <summary>What "undo" would put back, or null.</summary>
    internal string? CanUndo => _steps.Count > 0 ? _steps[^1].What : null;

    internal event Action? Changed;

    /// <summary>Something has just come due. After <see cref="Changed"/>.</summary>
    internal event Action? Rang;

    // ---- what the views show ----

    /// <summary>
    /// What is for today: today's, what is left from before, and what has no day. In the order
    /// somebody put them.
    /// </summary>
    internal List<Todo> ForToday() => [.. Book.Items.Where(t => !t.IsDone && (t.Day is null || t.Day <= Today))];

    /// <summary>By day and time. There is no other order that would make sense of a week.</summary>
    internal List<Todo> ForLater() =>
        [.. Book.Items.Where(t => !t.IsDone && t.Day > Today).OrderBy(t => t.Day).ThenBy(t => t.Time ?? TimeOnly.MinValue)];

    internal List<Todo> Done() => [.. Book.Items.Where(t => t.IsDone).OrderByDescending(t => t.DoneUtc)];

    /// <summary>For the calendar: what is on a day, and for one that repeats, the days it will be on.</summary>
    internal List<Todo> On(DateOnly day) =>
    [
        .. Book.Items
            .Where(t => !t.IsDone && t.Day is { } first && (first == day || (day > first && t.Repeat?.OnOrAfter(day) == day)))
            .OrderBy(t => t.Time ?? TimeOnly.MinValue),
    ];

    // ---- changes ----

    internal Todo Add(Reading reading)
    {
        var todo = Of(new Todo(), reading);
        Book.Items.Add(todo);
        Save();
        return todo;
    }

    /// <summary>The same to-do, saying something else.</summary>
    internal void Change(Guid id, Reading reading)
    {
        if (Book.Find(id) is not { } todo) return;
        Remember(Tr("Undo the change"), id);
        Forget(id);
        Put(Of(todo with { Missed = 0, AgainUtc = null }, reading));
        Save();
    }

    private Todo Of(Todo todo, Reading reading)
    {
        var made = todo with { Text = reading.Text, Day = reading.Day, Time = reading.Time, Repeat = reading.Repeat, AgainUtc = reading.ExactUtc };

        // For today, and it is past nine: whoever is writing it down knows.
        return made with { Said = reading.ExactUtc is not null || HasCome(made) };
    }

    /// <summary>
    /// Done. One that repeats leaves a copy among what is done and moves on to its next day.
    /// </summary>
    internal void Tick(Guid id)
    {
        Follow();
        if (Book.Find(id) is not { IsDone: false } todo) return;

        if (todo is { Repeat: { } repeat, Day: { } day })
        {
            var copy = todo with { Id = Guid.NewGuid(), Repeat = null, DoneUtc = _clock.UtcNow, AgainUtc = null, Missed = 0, Said = true };
            Remember(Tr("Undo the tick"), id, copy.Id);

            // From the day it was on, which is the last one that has come. Done early, that is
            // the one after; done late, the next one there is.
            Put(todo with { Day = repeat.NextAfter(day), Said = false, AgainUtc = null, Missed = 0 });
            Book.Items.Add(copy);
        }
        else
        {
            Remember(Tr("Undo the tick"), id);
            Put(todo with { DoneUtc = _clock.UtcNow, AgainUtc = null });
        }

        foreach (var old in Done().Skip(TodoBook.MostDone)) Book.Items.Remove(old);
        Forget(id);
        Save();
    }

    /// <summary>Not done after all. Nothing is said about it again.</summary>
    internal void Untick(Guid id)
    {
        if (Book.Find(id) is not { IsDone: true } todo) return;
        var back = todo with { DoneUtc = null };
        Put(back with { Said = HasCome(back) });
        Save();
    }

    internal void Delete(Guid id)
    {
        if (Book.Find(id) is not { } todo) return;
        Remember(Tr("Undo the delete"), id);
        Book.Items.Remove(todo);
        Forget(id);
        Save();
    }

    internal void ClearDone()
    {
        var done = Done().ConvertAll(t => t.Id).ToArray();
        if (done.Length == 0) return;
        Remember(Tr("Undo the clearing"), done);
        Book.Items.RemoveAll(t => t.IsDone);
        Save();
    }

    /// <summary>Puts one just before another, or just after it when it comes from above.</summary>
    internal bool Move(Guid id, Guid to)
    {
        var (from, at) = (Book.Items.FindIndex(t => t.Id == id), Book.Items.FindIndex(t => t.Id == to));
        if (from < 0 || at < 0 || from == at) return false;

        var todo = Book.Items[from];
        Book.Items.RemoveAt(from);
        Book.Items.Insert(at, todo);
        Save();
        return true;
    }

    // ---- undo ----

    private void Remember(string what, params Guid[] ids)
    {
        _steps.Add(new Step(what, [.. ids.Select(id => (id, Book.Find(id), Book.Items.FindIndex(t => t.Id == id)))]));
        if (_steps.Count > MostUndo) _steps.RemoveAt(0);
    }

    /// <summary>
    /// Puts back what the last step changed, and nothing else: what was added since stays.
    /// Until Islet is closed, because what was deleted is not kept on the disk.
    /// </summary>
    internal bool Undo()
    {
        if (_steps.Count == 0) return false;
        var step = _steps[^1];
        _steps.RemoveAt(_steps.Count - 1);

        // In the order they were in, so that each finds its place.
        foreach (var (id, before, at) in step.Changes.OrderBy(c => c.At))
        {
            var now = Book.Items.FindIndex(t => t.Id == id);
            if (before is null)
            {
                if (now >= 0) Book.Items.RemoveAt(now);
            }
            else if (now >= 0)
            {
                Book.Items[now] = before;
            }
            else
            {
                Book.Items.Insert(Math.Min(at, Book.Items.Count), before);
            }

            Forget(id);
        }

        Save();
        return true;
    }

    // ---- answers ----

    /// <summary>Off the notice, still on the list.</summary>
    internal void Close(params Guid[] ids)
    {
        foreach (var id in ids) Forget(id);
        Look();
    }

    internal void Snooze(TimeSpan length, params Guid[] ids)
    {
        foreach (var id in ids)
        {
            Forget(id);
            if (Book.Find(id) is { IsDone: false } todo) Put(todo with { Said = true, AgainUtc = _clock.UtcNow + length });
        }

        Save();
    }

    // ---- looking ----

    private void Put(Todo todo)
    {
        var at = Book.Items.FindIndex(t => t.Id == todo.Id);
        if (at >= 0) Book.Items[at] = todo;
    }

    private void Forget(Guid id) => _due.RemoveAll(d => d.Id == id);

    /// <summary>When it is said, or null for one that never is.</summary>
    private DateTime? SaidAt(Todo todo) =>
        todo.Day is { } day && (todo.Time ?? _morning()) is { } time ? Moments.ToUtc(day, time, _clock.Zone) : null;

    private bool HasCome(Todo todo) => SaidAt(todo) <= _clock.UtcNow;

    private void Save() => Look(changed: true);

    internal void Look() => Look(changed: false);

    /// <summary>Moves those that repeat on to the last day that has come. True if any moved.</summary>
    private bool Follow()
    {
        var moved = false;
        var today = Today;
        for (var i = 0; i < Book.Items.Count; i++)
        {
            if (Book.Items[i] is not { IsDone: false, Repeat: { } repeat, Day: { } day } todo) continue;

            var missed = 0;
            for (var next = repeat.NextAfter(day); next <= today; next = repeat.NextAfter(day))
            {
                // Today's has not come until its time has. Until then it is yesterday's that is open.
                if (next == today && todo.Time is { } time && Moments.ToUtc(next, time, _clock.Zone) > _clock.UtcNow) break;
                day = next;
                missed++;
            }

            if (missed == 0) continue;
            Forget(todo.Id);
            Book.Items[i] = todo with { Day = day, Said = false, AgainUtc = null, Missed = todo.Missed + missed };
            moved = true;
        }

        return moved;
    }

    private void Look(bool changed)
    {
        if (_disposed) return;

        var now = _clock.UtcNow;
        var today = Today;
        var fresh = false;
        DateTime? next = null;

        changed |= Follow();
        for (var i = 0; i < Book.Items.Count; i++)
        {
            var todo = Book.Items[i];
            if (todo.IsDone || todo.Day is not { } day) continue;

            if ((todo.AgainUtc ?? (todo.Said ? null : SaidAt(todo))) is { } at)
            {
                if (at > now)
                {
                    Wait(at);
                }
                else
                {
                    // One without a time is for the whole day, so it is late tomorrow.
                    var late = todo.AgainUtc is null && (todo.Time is null ? day < today : now - at >= OnTime);
                    Forget(todo.Id);
                    _due.Add(new DueTodo(todo.Id, todo.Text, day, todo.Time, late, todo.Missed));
                    Book.Items[i] = todo with { Said = true, AgainUtc = null };
                    (changed, fresh) = (true, true);
                }
            }

            // The next time round, if nobody ticks this one off.
            if (todo.Repeat is { } repeat && SaidAt(todo with { Day = repeat.NextAfter(day) }) is { } again) Wait(again);
        }

        _due.RemoveAll(d => Book.Find(d.Id) is not { IsDone: false });
        _due.Sort((a, b) => (a.Day, a.Time ?? TimeOnly.MinValue).CompareTo((b.Day, b.Time ?? TimeOnly.MinValue)));
        Due = [.. _due];

        NextUtc = next;
        if (next is { } soonest) _alarm.Set(soonest);
        else _alarm.Clear();

        // Waking and a changed clock matter only when something is waited for.
        _clock.Listen(next is not null);

        // Before anybody is told, so that what is said is on the disk as said.
        if (changed) SaveFailed = !_save(Book);

        Changed?.Invoke();
        if (fresh) Rang?.Invoke();

        void Wait(DateTime utc)
        {
            if (next is null || utc < next) next = utc;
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
