// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;

namespace Islet.Shared;

/// <summary>Something in a calendar with a time it starts at.</summary>
internal sealed record Meeting(DateTimeOffset Start, string Title, string Place);

/// <summary>One of the days that something in a calendar lasts all of. It has a date and no moment.</summary>
internal sealed record WholeDay(DateOnly Day, string Title, string Place);

/// <summary>A date from a calendar file, before anybody has said what zone it is in.</summary>
internal readonly record struct CalendarWhen(DateTime Value, bool IsUtc, bool IsDate);

/// <summary>
/// Reads an iCalendar (.ics) file, as much of RFC 5545 as says when things start.
///
/// Repeating events, the dates taken out of a series, single ones that were moved or
/// cancelled, and time zones. All-day events are left out unless somebody asks for them:
/// the island has nothing to count down to. What it cannot make sense of is counted and skipped, and the settings page
/// says how much that was, because a calendar quietly missing one meeting is the worst
/// way for this to fail.
/// </summary>
internal sealed class CalendarFile
{
    /// <summary>
    /// Bigger than any calendar somebody keeps, and small enough that choosing the
    /// wrong file cannot fill the machine's memory.
    /// </summary>
    internal const long LargestFile = 32 * 1024 * 1024;

    private readonly List<Event> _events = [];

    /// <summary>Events whose repeat rule or start could not be read.</summary>
    internal int Unreadable { get; private set; }

    /// <summary>Events in a zone neither Windows nor the file could explain, read as local time.</summary>
    internal int UnknownZones { get; private set; }

    /// <summary>Whether this was a calendar at all.</summary>
    internal bool IsCalendar { get; private set; }

    internal static CalendarFile Load(string path)
    {
        // Shared with everything, including being deleted: calendar programs replace
        // the file they export, and this must never be the reason one could not.
        using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        if (stream.Length > LargestFile) throw new InvalidDataException("too large to be a calendar");

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Read(reader, DateTime.UtcNow);
    }

    /// <param name="now">What is over by then is not kept, which is most of an old calendar.</param>
    /// <param name="wholeDays">Whether to keep what lasts all day, for <see cref="Days"/>.</param>
    internal static CalendarFile Read(TextReader reader, DateTime now, bool wholeDays = false)
    {
        var file = new CalendarFile();
        var raw = new List<RawEvent>();
        var zones = new Dictionary<string, List<ZoneChange>>(StringComparer.OrdinalIgnoreCase);

        file.Collect(reader, raw, zones);
        file.Resolve(raw, zones, now, wholeDays);
        return file;
    }

    /// <summary>What starts between two moments, soonest first.</summary>
    internal List<Meeting> Between(DateTimeOffset from, DateTimeOffset to)
    {
        // A date in a series that was moved or cancelled is listed twice: once by the
        // series, and once by the event that replaces it.
        var replaced = _events
            .Where(e => e.Replaces is not null)
            .Select(e => (e.Uid, e.Replaces!.Value.UtcDateTime))
            .ToHashSet();

        var found = new HashSet<Meeting>();

        foreach (var e in _events)
        {
            if (e.Cancelled || e.AllDay) continue;

            foreach (var start in e.Starts(to))
            {
                if (start < from || start > to) continue;
                if (e.Replaces is null && replaced.Contains((e.Uid, start.UtcDateTime))) continue;

                found.Add(new Meeting(start, e.Title, e.Place));
            }
        }

        return [.. found.OrderBy(m => m.Start).ThenBy(m => m.Title, StringComparer.CurrentCulture)];
    }

    /// <summary>
    /// The days between two, both of them included, that something lasts all of. One that
    /// lasts a week is there seven times.
    /// </summary>
    internal List<WholeDay> Days(DateOnly from, DateOnly to)
    {
        var replaced = _events.Where(e => e.ReplacesDay is not null).Select(e => (e.Uid, e.ReplacesDay!.Value)).ToHashSet();
        var found = new HashSet<WholeDay>();

        foreach (var e in _events)
        {
            if (e.Cancelled || !e.AllDay) continue;

            foreach (var start in e.StartDays(to.ToDateTime(TimeOnly.MinValue)))
            {
                if (e.ReplacesDay is null && replaced.Contains((e.Uid, start))) continue;

                var first = DateOnly.FromDateTime(start);
                for (var n = Math.Max(0, from.DayNumber - first.DayNumber); n < e.Length && first.DayNumber + n <= to.DayNumber; n++)
                    found.Add(new WholeDay(first.AddDays(n), e.Title, e.Place));
            }
        }

        return [.. found.OrderBy(d => d.Day).ThenBy(d => d.Title, StringComparer.CurrentCulture)];
    }

    // ------------------------------------------------------------------

    private sealed class RawEvent
    {
        internal Line? Start, End, Lasts, Replaces, Rule;
        internal readonly List<Line> Except = [], Also = [];
        internal string Uid = "", Title = "", Place = "";
        internal bool Cancelled;
    }

    private sealed class Event
    {
        internal string Uid = "", Title = "", Place = "";
        internal bool Cancelled, AllDay;
        internal DateTime Start;

        /// <summary>In days, for one that lasts all day.</summary>
        internal int Length = 1;

        internal required CalendarZone Zone;
        internal RecurrenceRule? Rule;
        internal DateTimeOffset? Replaces;
        internal DateTime? ReplacesDay;
        internal readonly HashSet<DateTime> ExceptMoments = [];
        internal readonly HashSet<DateTime> ExceptDays = [];
        internal readonly List<DateTimeOffset> Also = [];
        internal readonly List<DateTime> AlsoDays = [];

        /// <summary>The days it begins on, for one that lasts all day. A date is the same date in every zone.</summary>
        internal IEnumerable<DateTime> StartDays(DateTime last)
        {
            IEnumerable<DateTime> days = Rule is null ? [Start] : Rule.From(Start, last).TakeWhile(d => !(d > Rule.Until));
            return days.Concat(AlsoDays).Where(d => d <= last && !ExceptDays.Contains(d));
        }

        internal IEnumerable<DateTimeOffset> Starts(DateTimeOffset last)
        {
            foreach (var also in Also)
            {
                if (Allowed(also.DateTime, also)) yield return also;
            }

            if (Rule is null)
            {
                var only = Zone.At(Start);
                if (Allowed(Start, only)) yield return only;
                yield break;
            }

            // The rule works in the event's own clock, which is never as much as a day
            // from UTC.
            foreach (var wall in Rule.From(Start, last.UtcDateTime.AddDays(1)))
            {
                var moment = Zone.At(wall);
                if ((Rule.UntilIsUtc ? moment.UtcDateTime : wall) > Rule.Until) yield break;
                if (Allowed(wall, moment)) yield return moment;
            }
        }

        private bool Allowed(DateTime wall, DateTimeOffset moment) =>
            !ExceptMoments.Contains(moment.UtcDateTime) && !ExceptDays.Contains(wall.Date);
    }

    /// <summary>One line of the file: a name, its parameters and its value.</summary>
    internal sealed record Line(string Name, IReadOnlyDictionary<string, string> With, string Value)
    {
        internal string? Zone => With.GetValueOrDefault("TZID");

        /// <summary>
        /// Splits a line at the colon that ends its name. Not the first colon: a
        /// parameter in quotation marks may have one inside it, and Outlook's zone names
        /// do.
        /// </summary>
        internal static Line? Parse(string text)
        {
            var with = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var name = "";
            var from = 0;
            var quoted = false;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '"') quoted = !quoted;
                if (quoted || c is not (':' or ';')) continue;

                var piece = text[from..i];
                from = i + 1;

                if (name.Length == 0) name = piece.Trim().ToUpperInvariant();
                else if (piece.IndexOf('=', StringComparison.Ordinal) is var equals and > 0)
                    with[piece[..equals]] = piece[(equals + 1)..].Trim('"');

                if (c == ':') return name.Length == 0 ? null : new Line(name, with, text[from..]);
            }

            return null;
        }
    }

    /// <summary>
    /// The file with its folded lines put back together. A long line is broken and
    /// carried on after a space, in the middle of a word as often as not.
    /// </summary>
    private static IEnumerable<Line> Lines(TextReader reader)
    {
        var whole = new StringBuilder();

        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && line[0] is ' ' or '\t')
            {
                whole.Append(line, 1, line.Length - 1);
                continue;
            }

            if (whole.Length > 0 && Line.Parse(whole.ToString()) is { } done) yield return done;
            whole.Clear().Append(line);
        }

        if (whole.Length > 0 && Line.Parse(whole.ToString()) is { } last) yield return last;
    }

    private void Collect(TextReader reader, List<RawEvent> events, Dictionary<string, List<ZoneChange>> zones)
    {
        // Blocks sit inside blocks. An alarm inside an event has a description and a
        // trigger of its own, and they are not the event's.
        var inside = new Stack<string>();
        RawEvent? current = null;
        var zone = "";
        Line? start = null, rule = null;
        TimeSpan? offsetFrom = null, offsetTo = null;

        foreach (var line in Lines(reader))
        {
            var block = inside.Count > 0 ? inside.Peek() : "";

            if (line.Name == "BEGIN")
            {
                var name = line.Value.Trim().ToUpperInvariant();
                inside.Push(name);

                if (name == "VCALENDAR") IsCalendar = true;
                else if (name == "VEVENT") current = new RawEvent();
                else if (name == "VTIMEZONE") zone = "";
                else if (name is "STANDARD" or "DAYLIGHT") (start, rule, offsetFrom, offsetTo) = (null, null, null, null);

                continue;
            }

            if (line.Name == "END")
            {
                if (inside.Count > 0) inside.Pop();

                if (block == "VEVENT" && current is not null)
                {
                    events.Add(current);
                    current = null;
                }
                else if (block is "STANDARD" or "DAYLIGHT" && zone.Length > 0 &&
                         offsetFrom is { } before && offsetTo is { } after &&
                         start is not null && ParseWhen(start.Value) is { } when)
                {
                    if (!zones.TryGetValue(zone, out var changes)) zones[zone] = changes = [];

                    changes.Add(new ZoneChange(when.Value, before, after,
                        rule is null ? null : RecurrenceRule.TryParse(rule.Value, when.Value)));
                }

                continue;
            }

            switch (block)
            {
                case "VTIMEZONE" when line.Name == "TZID": zone = line.Value.Trim(); break;
                case "STANDARD" or "DAYLIGHT":
                    if (line.Name == "DTSTART") start = line;
                    else if (line.Name == "RRULE") rule = line;
                    else if (line.Name == "TZOFFSETFROM") offsetFrom = ParseOffset(line.Value);
                    else if (line.Name == "TZOFFSETTO") offsetTo = ParseOffset(line.Value);
                    break;
                case "VEVENT" when current is not null: Take(current, line); break;
            }
        }
    }

    private static void Take(RawEvent e, Line line)
    {
        switch (line.Name)
        {
            case "UID": e.Uid = line.Value.Trim(); break;
            case "SUMMARY": e.Title = Unescape(line.Value); break;
            case "LOCATION": e.Place = Unescape(line.Value); break;
            case "DTSTART": e.Start = line; break;
            case "DTEND": e.End = line; break;
            case "DURATION": e.Lasts = line; break;
            case "RRULE": e.Rule = line; break;
            case "RECURRENCE-ID": e.Replaces = line; break;
            case "EXDATE": e.Except.Add(line); break;
            case "RDATE": e.Also.Add(line); break;
            case "STATUS":
                e.Cancelled = line.Value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase);
                break;
        }
    }

    private void Resolve(List<RawEvent> raw, Dictionary<string, List<ZoneChange>> described, DateTime now, bool wholeDays)
    {
        var known = new Dictionary<string, CalendarZone?>(StringComparer.OrdinalIgnoreCase);

        CalendarZone? Find(string name)
        {
            if (known.TryGetValue(name, out var zone)) return zone;

            zone = CalendarZone.Named(name) ??
                   (described.TryGetValue(name, out var changes)
                       ? new DescribedZone(changes, now.AddYears(3))
                       : null);

            return known[name] = zone;
        }

        // A time ending in Z is UTC whatever else the line says, and one with no zone at
        // all is the local clock.
        DateTimeOffset At(CalendarWhen when, Line line, CalendarZone otherwise) =>
            (when.IsUtc ? CalendarZone.Utc : line.Zone is { } name ? Find(name) ?? otherwise : otherwise).At(when.Value);

        foreach (var r in raw)
        {
            if (r.Start is null || ParseWhen(r.Start.Value) is not { } start)
            {
                Unreadable++;
                continue;
            }

            // All day. Nothing starts, so there is nothing to count down to — but one
            // that moved a timed event still has to take the old time away.
            if (start.IsDate && r.Replaces is null && !wholeDays) continue;

            var zone = start.IsUtc ? CalendarZone.Utc : CalendarZone.Here;
            var lost = false;
            if (!start.IsUtc && r.Start.Zone is { } id)
            {
                if (Find(id) is { } found) zone = found;
                else lost = true;
            }

            var e = new Event
            {
                Uid = r.Uid,
                Title = OneLine.Of(r.Title),
                Place = OneLine.Of(r.Place),
                Cancelled = r.Cancelled,
                AllDay = start.IsDate,
                Length = start.IsDate ? DaysLong(r, start.Value) : 1,
                Start = start.Value,
                Zone = zone,
            };

            if (r.Rule is not null && r.Replaces is null)
            {
                e.Rule = RecurrenceRule.TryParse(r.Rule.Value, start.Value);
                if (e.Rule is null) Unreadable++;
            }

            if (r.Replaces is not null && ParseWhen(r.Replaces.Value) is { } replaced)
            {
                e.Replaces = At(replaced, r.Replaces, zone);
                if (replaced.IsDate) e.ReplacesDay = replaced.Value;
            }

            foreach (var line in r.Except)
            {
                foreach (var item in line.Value.Split(','))
                {
                    if (ParseWhen(item) is not { } when) continue;
                    if (when.IsDate || e.AllDay) e.ExceptDays.Add(when.Value.Date);
                    else e.ExceptMoments.Add(At(when, line, zone).UtcDateTime);
                }
            }

            foreach (var line in r.Also)
            {
                foreach (var item in line.Value.Split(','))
                {
                    // A period is a start and an end or a length; the start is enough.
                    if (ParseWhen(item.Split('/')[0]) is not { } when) continue;
                    if (e.AllDay) e.AlsoDays.Add(when.Value.Date);
                    else if (!when.IsDate) e.Also.Add(At(when, line, zone));
                }
            }

            // Over, and not coming back. An old calendar is nearly all of these. The
            // ones that replace a date are kept: they say what the series must not.
            var over = now.AddDays(-1 - e.Length);
            if (e.Rule is null && e.Replaces is null && e.Start < over &&
                e.Also.TrueForAll(d => d.UtcDateTime < over) && e.AlsoDays.TrueForAll(d => d < over))
                continue;

            if (e.Rule?.Until < over) continue;

            if (lost) UnknownZones++;
            _events.Add(e);
        }
    }

    /// <summary>
    /// How many days it lasts. The end that is written is the day after the last one. More
    /// than ten years is a mistake in the file, and would be a very long list.
    /// </summary>
    private static int DaysLong(RawEvent e, DateTime start)
    {
        var days = 1;

        if (e.End is not null && ParseWhen(e.End.Value) is { } end)
        {
            days = (end.Value.Date - start).Days;
        }
        else if (e.Lasts?.Value.Trim() is ['P', .. var number, 'D' or 'W'] &&
                 int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var written))
        {
            days = (int)Math.Min((long)written * (e.Lasts.Value.Trim()[^1] == 'W' ? 7 : 1), int.MaxValue);
        }

        return Math.Clamp(days, 1, 3660);
    }

    internal static CalendarWhen? ParseWhen(string text)
    {
        text = text.Trim();

        if (DateTime.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return new CalendarWhen(day, IsUtc: false, IsDate: true);

        var utc = text.EndsWith('Z') || text.EndsWith('z');
        return DateTime.TryParseExact(
            utc ? text[..^1] : text, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? new CalendarWhen(time, utc, IsDate: false)
            : null;
    }

    /// <summary>"+0530", or "-045602" from before clocks were set by the hour.</summary>
    internal static TimeSpan? ParseOffset(string text)
    {
        text = text.Trim();
        if (text.Length is not (5 or 7) || text[0] is not ('+' or '-')) return null;
        if (!int.TryParse(text[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var digits)) return null;

        if (text.Length == 5) digits *= 100;

        // DateTimeOffset takes whole minutes and no more than fourteen hours.
        var offset = new TimeSpan(digits / 10_000, digits / 100 % 100, 0);
        if (offset > TimeSpan.FromHours(14)) return null;
        return text[0] == '-' ? -offset : offset;
    }

    private static string Unescape(string text)
    {
        if (!text.Contains('\\', StringComparison.Ordinal)) return text;

        var plain = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 == text.Length)
            {
                plain.Append(text[i]);
                continue;
            }

            i++;
            plain.Append(text[i] is 'n' or 'N' ? ' ' : text[i]);
        }

        return plain.ToString();
    }
}
