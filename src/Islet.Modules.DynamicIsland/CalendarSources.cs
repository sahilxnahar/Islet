// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Shared;
using Windows.ApplicationModel.Appointments;

namespace Islet.Modules.DynamicIsland;

/// <summary>Where meetings come from: the calendar in Windows, or a file.</summary>
internal interface ICalendarSource
{
    Task<IReadOnlyList<Meeting>> BetweenAsync(DateTimeOffset from, DateTimeOffset to);
}

/// <summary>
/// A calendar file on this computer. Read again only when it has changed, and kept
/// parsed in between, which for most calendars is a few hundred lines of dates.
/// </summary>
internal sealed class FileCalendar(string path) : ICalendarSource
{
    private CalendarFile? _file;
    private (DateTime Written, long Length) _version;

    public Task<IReadOnlyList<Meeting>> BetweenAsync(DateTimeOffset from, DateTimeOffset to)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The calendar file is not there");

        var version = (info.LastWriteTimeUtc, info.Length);

        // Also once a day, because what was over when it was read is not kept and what
        // a described time zone knows about runs only so far ahead.
        if (_file is null || version != _version || DateTime.UtcNow - _read > TimeSpan.FromDays(1))
        {
            _file = CalendarFile.Load(path);
            _version = version;
            _read = DateTime.UtcNow;
        }

        return Task.FromResult<IReadOnlyList<Meeting>>(_file.Between(from, to));
    }

    private DateTime _read;
}

/// <summary>
/// The calendar Windows keeps, and the only file that names it: the WinRT projection
/// loads when a method here first runs, so somebody using a file never pays for it.
///
/// It opens for an unpackaged program on build 26300, with no prompt. Whether anything
/// is in it is another matter, and on most machines nothing is: the Mail and Calendar
/// app that filled it has been retired, and what replaced it keeps its own.
/// </summary>
internal sealed class WindowsCalendar : ICalendarSource
{
    private AppointmentStore? _store;

    public async Task<IReadOnlyList<Meeting>> BetweenAsync(DateTimeOffset from, DateTimeOffset to)
    {
        _store ??= await AppointmentManager
            .RequestStoreAsync(AppointmentStoreAccessType.AllCalendarsReadOnly).AsTask().ConfigureAwait(false);

        // Null rather than an error is how Windows says the person has not allowed it.
        if (_store is null) throw new UnauthorizedAccessException("Windows did not open the calendar");

        var options = new FindAppointmentsOptions();
        options.FetchProperties.Add(AppointmentProperties.Subject);
        options.FetchProperties.Add(AppointmentProperties.Location);
        options.FetchProperties.Add(AppointmentProperties.StartTime);
        options.FetchProperties.Add(AppointmentProperties.AllDay);
        options.FetchProperties.Add(AppointmentProperties.IsCanceledMeeting);

        var found = await _store.FindAppointmentsAsync(from, to - from, options).AsTask().ConfigureAwait(false);

        // It also returns what is already going on, which has nothing left to count.
        return [.. found
            .Where(a => !a.AllDay && !a.IsCanceledMeeting && a.StartTime >= from)
            .Select(a => new Meeting(
                a.StartTime,
                NotificationSieve.OneLine(a.Subject ?? ""),
                NotificationSieve.OneLine(a.Location ?? "")))
            .OrderBy(m => m.Start)];
    }
}
