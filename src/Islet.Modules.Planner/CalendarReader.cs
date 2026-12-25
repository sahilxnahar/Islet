// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text;
using Islet.Shared;

namespace Islet.Modules.Planner;

/// <summary>Something in a calendar, on a day, on the clock of this computer. With no time, it lasts all of it.</summary>
internal sealed record DayEvent(DateOnly Day, TimeOnly? Time, string Title, string Place);

/// <summary>What some calendar files have in them between two days, and what is wrong with any of them.</summary>
internal sealed record CalendarDays(IReadOnlyList<DayEvent> Events, IReadOnlyList<(string Path, string Problem)> Problems)
{
    internal static readonly CalendarDays None = new([], []);
}

/// <summary>
/// Reads the .ics files somebody picked, with the reader the island has as well. They are opened to be
/// read, let go of at once, and never changed.
/// </summary>
internal static class CalendarReader
{
    /// <summary>A file OneDrive keeps in the cloud: opening it would fetch it, and Islet does not use the network.</summary>
    private const FileAttributes ElsewhereNow = (FileAttributes)0x00400000 | (FileAttributes)0x00040000 | FileAttributes.Offline;

    /// <summary>Some take a second, so this is for a thread of its own.</summary>
    internal static CalendarDays Read(IEnumerable<string> paths, DateOnly first, DateOnly last, TimeZoneInfo zone)
    {
        var events = new HashSet<DayEvent>();
        var problems = new List<(string, string)>();
        var (from, to) = (Moments.ToUtc(first, TimeOnly.MinValue, zone), Moments.ToUtc(last.AddDays(1), TimeOnly.MinValue, zone));

        foreach (var path in paths)
        {
            try
            {
                if ((File.GetAttributes(path) & ElsewhereNow) != 0)
                {
                    problems.Add((path, Tr("It is only in the cloud at the moment. In Explorer, choose Always keep on this device.")));
                    continue;
                }

                // Sharing everything: a calendar program replaces the file it exports, and this
                // must not be the reason that it cannot.
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > CalendarFile.LargestFile)
                {
                    problems.Add((path, Tr("It is too large to be a calendar.")));
                    continue;
                }

                using var reader = new StreamReader(stream, Encoding.UTF8);

                // "Now" is the first day that is shown, so that the past of a month is there too.
                var file = CalendarFile.Read(reader, from, wholeDays: true);
                if (!file.IsCalendar)
                {
                    problems.Add((path, Tr("It is not a calendar.")));
                    continue;
                }

                foreach (var whole in file.Days(first, last)) events.Add(new DayEvent(whole.Day, null, whole.Title, whole.Place));

                foreach (var meeting in file.Between(new DateTimeOffset(from), new DateTimeOffset(to).AddTicks(-1)))
                {
                    var local = Moments.Local(meeting.Start.UtcDateTime, zone);
                    events.Add(new DayEvent(DateOnly.FromDateTime(local), new TimeOnly(local.Hour, local.Minute), meeting.Title, meeting.Place));
                }

                if (file.Unreadable > 0)
                    problems.Add((path, Plural(file.Unreadable, $"{file.Unreadable} event in it could not be read, and is not shown.", $"{file.Unreadable} events in it could not be read, and are not shown.")));
                if (file.UnknownZones > 0)
                    problems.Add((path, Plural(file.UnknownZones, $"{file.UnknownZones} event is in a time zone nobody has explained, and is shown as if it were in yours.", $"{file.UnknownZones} events are in a time zone nobody has explained, and are shown as if they were in yours.")));
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException)
            {
                problems.Add((path, Tr("It is not there any more.")));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                problems.Add((path, Tr("It could not be opened.")));
            }
        }

        return new CalendarDays([.. events.OrderBy(e => e.Day).ThenBy(e => e.Time ?? TimeOnly.MinValue).ThenBy(e => e.Title, StringComparer.CurrentCulture)], problems);
    }
}
