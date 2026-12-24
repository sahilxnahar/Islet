// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Usage.Tests;

/// <summary>A computer with one screen, somebody who comes and goes, and a clock.</summary>
internal sealed class FakeDesk(DateTime utc, TimeZoneInfo zone) : IDesk
{
    private TimeSpan _elapsed = TimeSpan.FromHours(9);
    private TimeSpan _touched = TimeSpan.FromHours(9);
    private TimeSpan? _due;
    private ProgramId? _front;

    /// <summary>How often it was woken by its own timer. A poll would show up here.</summary>
    internal int Wakes { get; private set; }

    internal bool IsWaiting => _due is not null;

    internal bool Disposed { get; private set; }

    public Moment Now => new(_elapsed, _elapsed - _touched);

    public DateTime UtcNow { get; private set; } = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

    public TimeZoneInfo Zone { get; private set; } = zone;

    public bool IsScreenHeldOn { get; set; }

    public bool IsDoNotDisturb { get; set; }

    public event Action? Fronted;

    public event Action<Absence, bool, Moment>? Absent;

    public event Action? ClockChanged;

    public event Action? Woke;

    public ProgramId? Front() => _front;

    public void WakeAfter(TimeSpan? time) => _due = _elapsed + time;

    public void Dispose()
    {
        Disposed = true;
        _due = null;
    }

    internal void Touch() => _touched = _elapsed;

    /// <summary>Somebody switches to a program, by hand.</summary>
    internal void Open(ProgramId? program)
    {
        Touch();
        Pop(program);
    }

    /// <summary>A program comes to the front by itself.</summary>
    internal void Pop(ProgramId? program, bool tells = true)
    {
        _front = program;
        if (tells) Fronted?.Invoke();
    }

    /// <summary>Time goes by with somebody typing.</summary>
    internal void Work(TimeSpan time) => Pass(time, touching: true);

    /// <summary>Time goes by and nobody touches anything.</summary>
    internal void Rest(TimeSpan time) => Pass(time, touching: false);

    private void Pass(TimeSpan time, bool touching)
    {
        var until = _elapsed + time;
        while (_due is { } due && due <= until)
        {
            Move(due > _elapsed ? due - _elapsed : TimeSpan.Zero);
            if (touching) Touch();
            _due = null;
            Wakes++;
            Woke?.Invoke();
        }

        Move(until - _elapsed);
        if (touching) Touch();
    }

    internal void Tell(Absence what, bool began) => Absent?.Invoke(what, began, Now);

    /// <param name="time">How long it is shut.</param>
    /// <param name="tells">False for a Windows that says nothing about it.</param>
    /// <param name="late">Told, but asleep before anybody could deal with it.</param>
    internal void Sleep(TimeSpan time, bool tells = true, bool late = false)
    {
        var at = Now;
        if (tells && !late) Absent?.Invoke(Absence.Asleep, true, at);
        Move(time);
        if (late)
        {
            // The key that woke it is heard before the message that it was going to sleep.
            Touch();
            Absent?.Invoke(Absence.Asleep, true, at);
        }

        if (tells) Tell(Absence.Asleep, false);
    }

    internal void SetWall(TimeSpan by)
    {
        UtcNow += by;
        ClockChanged?.Invoke();
    }

    internal void Fly(TimeZoneInfo to)
    {
        Zone = to;
        ClockChanged?.Invoke();
    }

    private void Move(TimeSpan by)
    {
        _elapsed += by;
        UtcNow += by;
    }
}
