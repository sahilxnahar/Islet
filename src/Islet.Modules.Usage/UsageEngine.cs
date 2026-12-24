// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Usage;

/// <summary>
/// Adds up how long each program is in front while somebody is there.
///
/// Windows says when another program comes to the front. In between, this looks up once in
/// a few minutes, which is when it saves, and when it asks how long ago a key was last pressed.
///
/// Time is certain only up to the last key press or movement of the mouse. What comes after
/// waits: the next one makes it certain, and none for long enough means that nobody was
/// there, and it is dropped. So an absence is never counted and then taken back.
/// </summary>
internal sealed class UsageEngine : IDisposable
{
    /// <summary>The most a crash can lose, and the most often anything is written.</summary>
    internal static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(5);

    /// <summary>How soon somebody who comes back and changes no window is noticed.</summary>
    internal static readonly TimeSpan BackCheck = TimeSpan.FromMinutes(1);

    /// <summary>A wake-up this late means the computer was stopped in between.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(30);

    private readonly IDesk _desk;
    private readonly UsageOptions _options;
    private readonly Choices _choices;

    /// <summary>In front before the present one, and not certain yet.</summary>
    private readonly List<Piece> _waiting = [];

    private ProgramId? _front;

    /// <summary>Where the part of the present program's time that is not certain begins.</summary>
    private TimeSpan _since;

    private Absence _absent;
    private bool _away;

    /// <summary>The last sign of somebody before they went.</summary>
    private TimeSpan _leftAt;

    private TimeSpan _due;
    private TimeSpan _savedAt;

    private DateOnly _day;
    private DayRecord _record = new();
    private bool _loaded;
    private bool _dirty;

    internal UsageEngine(IDesk desk, UsageOptions options, Choices choices)
    {
        _desk = desk;
        _options = options;
        _choices = choices;
        _savedAt = desk.Now.Elapsed;
        if (options.Paused) _absent = Absence.Paused;

        Open(Today);
        UsageStore.Prune(Today.AddDays(1 - options.KeepDays));

        desk.Fronted += OnFronted;
        desk.Absent += OnAbsent;
        desk.ClockChanged += Look;
        desk.Woke += Look;
        Begin();
    }

    /// <summary>A program reached its limit for the day. Once a day for each.</summary>
    internal event Action<ProgramId, TimeSpan>? LimitReached;

    internal bool SaveFailed { get; private set; }

    internal DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(_desk.UtcNow, _desk.Zone));

    /// <summary>Today as far as it goes, with the time that is not certain yet.</summary>
    internal DayRecord Current()
    {
        Look();
        var record = new DayRecord();
        record.Add(_record);
        foreach (var piece in _waiting) record.Add(piece.Program, piece.To - piece.From);
        if (Unsure is { } time && time > TimeSpan.Zero) record.Add(_front!.Value, time);
        return record;
    }

    // ---- what can happen ----

    /// <summary>Brings everything up to now.</summary>
    internal void Look()
    {
        if (_absent == Absence.None)
        {
            CatchUp(_desk.Now);
            Turn();
            Mention();
        }

        if (Today != _day) Open(Today);
        if (_desk.Now.Elapsed - _savedAt >= SaveEvery) Save();
        Arrange();
    }

    private void OnFronted()
    {
        // A program came to the front and somebody pressed something. Whatever Windows did
        // not say, the computer is awake.
        if (_absent == Absence.Asleep && _desk.Now.Idle < TimeSpan.FromSeconds(5)) _absent = Absence.None;

        if (_absent != Absence.None) return;
        Look();
    }

    private void OnAbsent(Absence what, bool began, Moment at)
    {
        if (began)
        {
            if (_absent == Absence.None) CatchUp(at);
            _absent |= what;
            _waiting.Clear();
            _front = null;
            Save();
            Arrange();
        }
        else if ((_absent & what) != 0)
        {
            _absent &= ~what;
            if (_absent == Absence.None) Begin();
        }
    }

    internal void Pause(bool on) => OnAbsent(Absence.Paused, on, _desk.Now);

    private void Begin()
    {
        _waiting.Clear();
        _away = false;
        _front = null;
        _since = _desk.Now.Elapsed;
        if (Today != _day) Open(Today);
        if (_absent == Absence.None) Turn();
        Arrange();
    }

    /// <summary>Notes which program is in front now.</summary>
    private void Turn()
    {
        var next = _desk.Front();
        if (next is { } program && _choices.LeftOut.ContainsKey(program.Key)) next = null;
        if (next?.Key == _front?.Key) return;

        var now = _desk.Now.Elapsed;
        if (Unsure is { } time && time > TimeSpan.Zero) _waiting.Add(new Piece(_front!.Value, _since, _since + time));
        _front = next;
        _since = now;
    }

    /// <summary>Time since <see cref="_since"/> with a program in front and somebody perhaps there.</summary>
    private TimeSpan? Unsure => _front is null || _away || _absent != Absence.None ? null : _desk.Now.Elapsed - _since;

    /// <summary>A film or a call counts as somebody there, for whoever chose that.</summary>
    private TimeSpan Untouched(Moment at) =>
        _options.CountWhileScreenHeldOn && _desk.IsScreenHeldOn ? TimeSpan.Zero : at.Idle;

    private void CatchUp(Moment at)
    {
        var idle = Untouched(at);
        var last = at.Elapsed - idle;

        if (_away)
        {
            if (last <= _leftAt || idle >= _options.AwayAfter) return;

            // Back at some moment between the last look and that one. The later end of it.
            _away = false;
            _since = last;
        }

        if ((_front is not null || _waiting.Count > 0) && at.Elapsed > _due + Slack)
        {
            // It should have looked long ago, so the computer was asleep and nothing said so.
            _waiting.Clear();
            _since = at.Elapsed;
            return;
        }

        for (var i = 0; i < _waiting.Count; i++)
        {
            var piece = _waiting[i];
            Count(piece.Program, piece.From, Min(piece.To, last));
            _waiting[i] = piece with { From = Max(piece.From, Min(piece.To, last)) };
        }

        _waiting.RemoveAll(p => p.From >= p.To);
        if (_front is { } front) Count(front, _since, last);
        _since = Max(_since, last);

        if (idle < _options.AwayAfter) return;
        _waiting.Clear();
        _away = true;
        _leftAt = last;
        Save();
    }

    /// <summary>Certain now, so it goes in the day it belongs to, or in two of them.</summary>
    private void Count(ProgramId program, TimeSpan from, TimeSpan to)
    {
        if (to <= from) return;

        var end = _desk.UtcNow - (_desk.Now.Elapsed - to);
        for (var start = end - (to - from); start < end;)
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(start, _desk.Zone));
            var midnight = Midnight(day.AddDays(1));
            var stop = midnight > start && midnight < end ? midnight : end;

            if (day != _day) Open(day);
            _record.Add(program, stop - start);
            _dirty = true;
            start = stop;
        }
    }

    private DateTime Midnight(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);

        // In a few places the clocks go forward at midnight, and that day begins at one.
        while (_desk.Zone.IsInvalidTime(local)) local = local.AddMinutes(30);
        return TimeZoneInfo.ConvertTimeToUtc(local, _desk.Zone);
    }

    // ---- limits ----

    private TimeSpan? LeftOfLimit
    {
        get
        {
            if (_front is not { } front || !_choices.Limits.TryGetValue(front.Key, out var minutes) || _record.Told.Contains(front.Key)) return null;

            var spent = _record.Programs.GetValueOrDefault(front.Key)?.Time ?? TimeSpan.Zero;
            foreach (var piece in _waiting.Where(p => p.Program.Key == front.Key)) spent += piece.To - piece.From;
            return TimeSpan.FromMinutes(minutes) - spent - (Unsure ?? TimeSpan.Zero);
        }
    }

    private void Mention()
    {
        if (_away || Today != _day || LeftOfLimit is not { } left || left > TimeSpan.Zero) return;

        // Said later, if it is still in front when Do Not Disturb is over.
        if (_desk.IsDoNotDisturb) return;

        var program = _front!.Value;
        _record.Told.Add(program.Key);
        _dirty = true;
        LimitReached?.Invoke(program, TimeSpan.FromMinutes(_choices.Limits[program.Key]));
    }

    internal void LimitChanged(string key)
    {
        if (_record.Told.Remove(key)) _dirty = true;
        Look();
    }

    // ---- forgetting ----

    internal void Forget(string key)
    {
        _waiting.RemoveAll(p => p.Program.Key == key);
        if (_front?.Key == key)
        {
            _front = null;
            _since = _desk.Now.Elapsed;
        }

        if (_record.Remove(key)) _dirty = true;
        Save();
        Look();
    }

    internal void ForgetEverything()
    {
        _record = new DayRecord();
        _loaded = true;
        _dirty = false;
        SaveFailed = false;
        _waiting.Clear();
        _since = _desk.Now.Elapsed;
    }

    // ---- files ----

    private void Open(DateOnly day)
    {
        if (_day != default)
        {
            Save();
            UsageStore.Prune(Today.AddDays(1 - _options.KeepDays));
        }

        _day = day;
        _dirty = false;
        _loaded = UsageStore.TryLoad(day, out _record);
    }

    private void Save()
    {
        _savedAt = _desk.Now.Elapsed;
        if (!_dirty) return;

        if (!_loaded)
        {
            // It was there and something had hold of it. Never written over unread.
            if (!UsageStore.TryLoad(_day, out var before))
            {
                SaveFailed = true;
                return;
            }

            _record.Add(before);
            _loaded = true;
        }

        SaveFailed = !UsageStore.Save(_day, _record);
        _dirty = SaveFailed;
    }

    /// <summary>One wake-up, for whichever comes first. None at all when there is nothing to wait for.</summary>
    private void Arrange()
    {
        TimeSpan? next = null;
        var now = _desk.Now;

        if (_absent == Absence.None)
        {
            if (_away) next = _front is null ? null : BackCheck;
            else if (_front is not null || _waiting.Count > 0)
            {
                next = Max(_options.AwayAfter - Untouched(now), TimeSpan.Zero);
                if (LeftOfLimit is { } left) next = Min(next.Value, left > TimeSpan.Zero ? left : SaveEvery);
            }

            if (_dirty || (_front is not null && !_away)) next = Min(next ?? SaveEvery, Max(_savedAt + SaveEvery - now.Elapsed, TimeSpan.Zero));

            // Never twice in the same second, whatever the sums say.
            if (next < TimeSpan.FromSeconds(1)) next = TimeSpan.FromSeconds(1);
        }

        _due = now.Elapsed + (next ?? TimeSpan.Zero);
        _desk.WakeAfter(next);
    }

    public void Dispose()
    {
        _desk.Fronted -= OnFronted;
        _desk.Absent -= OnAbsent;
        _desk.ClockChanged -= Look;
        _desk.Woke -= Look;
        if (_absent == Absence.None) CatchUp(_desk.Now);
        Save();
        _desk.WakeAfter(null);
        _desk.Dispose();
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private readonly record struct Piece(ProgramId Program, TimeSpan From, TimeSpan To);
}
