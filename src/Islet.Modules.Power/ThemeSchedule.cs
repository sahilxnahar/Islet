// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using Islet.Core;

namespace Islet.Modules.Power;

/// <summary>The clock on the wall. A seam, so the checks can change it.</summary>
internal interface IWallClock : IDisposable
{
    DateTime UtcNow { get; }

    TimeZoneInfo Zone { get; }

    /// <summary>
    /// The computer woke up, or the clock or the time zone was changed. Raised on the thread
    /// that called <see cref="Listen"/>. Nothing is listened for before then.
    /// </summary>
    event Action? Jumped;

    void Listen();
}

/// <summary>Windows' light and dark theme, and whether something else is looking after it.</summary>
internal interface IWindowsTheme
{
    void Set(bool dark);

    /// <summary>Whether PowerToys' Light Switch, which does the same job, is running.</summary>
    bool LightSwitchIsRunning { get; }
}

/// <summary>
/// Switches the theme at two times of day.
///
/// It acts once for each change that comes due and remembers which one that was. So it can
/// be asked at any moment, after sleep or a restart or a change of the clock, and does
/// nothing unless a change has come due since. A theme somebody chose by hand in between is
/// left alone for the same reason: nothing here ever looks at which theme is on.
/// </summary>
internal sealed class ThemeSchedule : IDisposable
{
    /// <summary>
    /// How far the clock may go back and still be the same evening. Windows sets the clock by
    /// a second or two all the time, and without this one that landed just after a change
    /// would switch the theme back and then on again.
    /// </summary>
    private static readonly TimeSpan SmallCorrection = TimeSpan.FromMinutes(5);

    private readonly IWallClock _clock;
    private readonly IAlarm _alarm;
    private readonly IWindowsTheme _theme;
    private readonly PowerOptions _options;
    private readonly Action _save;
    private bool _disposed;

    /// <param name="save">Writes the settings, where the last change that was dealt with is kept.</param>
    internal ThemeSchedule(IWallClock clock, IAlarm alarm, IWindowsTheme theme, PowerOptions options, Action save)
    {
        _clock = clock;
        _alarm = alarm;
        _theme = theme;
        _options = options;
        _save = save;

        _alarm.Rang += CatchUp;
        _clock.Jumped += CatchUp;
        _clock.Listen();
        CatchUp();
    }

    /// <summary>The change that is waited for, or null when the two times are the same.</summary>
    internal ThemeChange? Next { get; private set; }

    internal event Action? Changed;

    /// <summary>
    /// Changes one of the times. The theme changes now only if the new times say something
    /// different about now, so moving tonight's time does not undo a choice made by hand.
    /// </summary>
    internal void Edit(Action edit)
    {
        var before = Around()?.Last.Dark;
        edit();

        if (Around() is { } after)
        {
            _options.ThemeHandledUtc = after.Last.Dark == before ? after.Last.AtUtc : null;
        }

        CatchUp();
        _save();
    }

    private (ThemeChange Last, ThemeChange Next)? Around() =>
        ThemeTimes.Around(_clock.UtcNow, _options.LightAt, _options.DarkAt, _clock.Zone);

    private void CatchUp()
    {
        if (_disposed) return;

        if (Around() is not { } around)
        {
            Next = null;
            _alarm.Clear();
            Changed?.Invoke();
            return;
        }

        if (IsDue(around.Last))
        {
            _options.ThemeHandledUtc = around.Last.AtUtc;
            _save();

            // Skipped, and not kept for later: once Light Switch is closed, the next change
            // is the first one that is Islet's to make.
            if (_theme.LightSwitchIsRunning) Log.Write("Theme by time: PowerToys Light Switch is running, so this change is left to it");
            else _theme.Set(around.Last.Dark);
        }

        Next = around.Next;
        _alarm.Set(around.Next.AtUtc);
        Changed?.Invoke();
    }

    private bool IsDue(ThemeChange last) =>
        _options.ThemeHandledUtc is not { } handled ||
        last.AtUtc > handled ||
        handled > _clock.UtcNow + SmallCorrection;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _alarm.Rang -= CatchUp;
        _clock.Jumped -= CatchUp;
        _alarm.Dispose();
        _clock.Dispose();
    }
}
