// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Timers.Tests;

/// <summary>
/// A computer's two clocks and one alarm. The alarm goes by the clock on the wall, as Windows'
/// does, and is silent during sleep and goes off on waking.
/// </summary>
internal sealed class FakeClock(DateTime utc, TimeZoneInfo zone) : IClock, IAlarm
{
    public DateTime UtcNow { get; private set; } = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

    public TimeZoneInfo Zone { get; private set; } = zone;

    public TimeSpan Elapsed { get; private set; } = TimeSpan.FromHours(5);

    internal bool Listening { get; private set; }

    internal DateTime? Due { get; private set; }

    /// <summary>How many times it went off. A poll would show up here.</summary>
    internal int Rings { get; private set; }

    public event Action? Jumped;

    public event Action? Rang;

    public void Listen(bool on) => Listening = on;

    public void Set(DateTime at) => Due = at;

    public void Clear() => Due = null;

    public void Dispose() => Due = null;

    internal string Local => TimeZoneInfo.ConvertTimeFromUtc(UtcNow, Zone).ToString("ddd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Time goes by with the computer awake.</summary>
    internal void Pass(TimeSpan time)
    {
        var until = UtcNow + time;
        while (Due is { } due && due <= until)
        {
            Move(due > UtcNow ? due - UtcNow : TimeSpan.Zero);
            Ring();
        }

        Move(until - UtcNow);
    }

    /// <summary>Awake until a time of day comes round.</summary>
    internal void PassUntil(int hour, int minute = 0)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(UtcNow, Zone);
        var next = local.Date.AddHours(hour).AddMinutes(minute);
        if (next <= local) next = next.AddDays(1);
        Pass(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(next, DateTimeKind.Unspecified), Zone) - UtcNow);
    }

    /// <summary>Shut, and opened again after a while.</summary>
    internal void Sleep(TimeSpan time, bool tellsOnWaking = true)
    {
        Move(time);
        if (Due <= UtcNow) Ring();
        if (tellsOnWaking && Listening) Jumped?.Invoke();
    }

    /// <summary>Somebody, or a time server, sets the clock on the wall. No time passes.</summary>
    internal void SetWall(TimeSpan by)
    {
        UtcNow += by;
        if (Listening) Jumped?.Invoke();
        if (Due <= UtcNow) Ring();
    }

    internal void Fly(TimeZoneInfo to)
    {
        Zone = to;
        if (Listening) Jumped?.Invoke();
    }

    /// <summary>The same moment, on a computer that has been started again.</summary>
    internal FakeClock Restarted(TimeSpan after) => new(UtcNow + after, Zone) { Elapsed = TimeSpan.FromSeconds(40) };

    private void Move(TimeSpan by)
    {
        UtcNow += by;
        Elapsed += by;
    }

    private void Ring()
    {
        Due = null;
        Rings++;
        Rang?.Invoke();
    }
}

internal sealed class FakeBell : IBell
{
    internal int Rung { get; private set; }

    internal bool Ringing { get; private set; }

    internal bool Again { get; private set; }

    public bool IsQuiet { get; set; }

    public void Ring(bool again)
    {
        Rung++;
        Ringing = true;
        Again = again;
    }

    public void Stop() => Ringing = false;
}
