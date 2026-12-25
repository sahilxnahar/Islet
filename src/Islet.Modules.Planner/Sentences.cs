// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Islet.Modules.Planner;

/// <summary>What a typed sentence came to.</summary>
/// <param name="ExactUtc">For "in ten minutes" in the hour that happens twice, which a time on the clock cannot tell apart.</param>
internal sealed record Reading(string Text, DateOnly? Day = null, TimeOnly? Time = null, Repeat? Repeat = null, DateTime? ExactUtc = null)
{
    /// <summary>Why this is not certain. Null when it is.</summary>
    internal string? Doubt { get; init; }

    /// <summary>What it could be, each of them certain. The last is the sentence with no day at all.</summary>
    internal IReadOnlyList<Reading> Choices { get; init; } = [];

    internal bool IsCertain => Doubt is null;
}

/// <summary>
/// Reads "call the bank tomorrow 4pm".
///
/// The words that say when are looked for at the end and at the beginning. What is left is what
/// there is to do. Anything that could be read two ways is not settled here: every way it could
/// be read is given back, and whoever typed it picks one. A to-do on the wrong day is worse than
/// one more press.
///
/// English, and the names of days and months in the language of the Windows region. Only text
/// and arithmetic: it is told what time it is.
/// </summary>
internal sealed partial class Sentences
{
    private enum Part
    {
        None = 0,
        Morning,
        Afternoon,
        Evening,
        Night,
    }

    /// <summary>Some words next to each other that say when.</summary>
    private sealed record Phrase(int From, int To)
    {
        /// <summary>The days it could be.</summary>
        internal DateOnly[] Days { get; init; } = [];

        /// <summary>The name of a day, which may stand beside a date.</summary>
        internal DayOfWeek? Named { get; init; }

        /// <summary>"The 31st", which may belong to "every month".</summary>
        internal int MonthDay { get; init; }

        internal TimeOnly[] Times { get; init; } = [];

        internal bool Midnight { get; init; }

        internal Part Part { get; init; }

        /// <summary>"Tonight" says the day well enough. "In the morning" needs a time.</summary>
        internal bool PartIsEnough { get; init; }

        internal Repeat? Repeat { get; init; }

        internal bool IsStart { get; init; }

        internal DateTime? ExactUtc { get; init; }

        internal string? Problem { get; init; }

        /// <summary>Could as well be an ordinary word: "sat", "3/4", "the 5th".</summary>
        internal bool Weak { get; init; }

        internal bool SaysDay => Days.Length > 0 || Named is not null || Repeat is not null;

        internal bool SaysTime => Times.Length > 0 || Midnight || ExactUtc is not null;
    }

    /// <summary>
    /// Before one of these a day is hardly ever the day to do it: "until Friday", "notes from
    /// Monday", "last Tuesday", "move it to Thursday".
    /// </summary>
    private static readonly HashSet<string> Before = new(StringComparer.Ordinal)
    {
        "a", "about", "after", "and", "before", "between", "called", "during", "except", "for", "from", "last", "named",
        "not", "of", "or", "past", "previous", "re", "since", "than", "the", "till", "to", "until", "versus", "via", "vs", "with",
    };

    private static readonly Dictionary<string, int> Numbers = new(StringComparer.Ordinal)
    {
        ["a"] = 1, ["an"] = 1, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6,
        ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12,
    };

    private readonly DateTime _nowUtc;
    private readonly TimeZoneInfo _zone;
    private readonly CultureInfo _culture;
    private readonly DateTime _now;
    private readonly DateOnly _today;
    private readonly string _typed;

    /// <summary>As typed, and as they are compared.</summary>
    private readonly string[] _said;
    private readonly string[] _words;

    private Sentences(string typed, DateTime nowUtc, TimeZoneInfo zone, CultureInfo culture)
    {
        (_typed, _nowUtc, _zone, _culture) = (typed, nowUtc, zone, culture);
        _now = Moments.Local(nowUtc, zone);
        _today = DateOnly.FromDateTime(_now);
        _said = typed.Split(' ');
        _words = [.. _said.Select(Plain)];
    }

    /// <summary>Null for nothing at all.</summary>
    internal static Reading? Read(string? typed, DateTime nowUtc, TimeZoneInfo zone, CultureInfo culture)
    {
        var text = string.Join(' ', (typed ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0) return null;
        if (text.Length > Todo.Longest) text = text[..Todo.Longest].TrimEnd();

        // In quotation marks it is as it is written. That is also how one that exists is put back
        // in the field to be changed.
        if (Quoted().Match(text) is { Success: true } quoted)
        {
            var (inside, rest) = (quoted.Groups[1].Value.Trim(), quoted.Groups[2].Value.Trim());
            if (inside.Length > 0 && rest.Length == 0) return new Reading(inside);
            if (inside.Length > 0 && new Sentences(rest, nowUtc, zone, culture).All() is { } when) return Finish(when, inside);
        }

        return new Sentences(text, nowUtc, zone, culture).Read();

        static Reading Finish(Found when, string text) => when.Problem is null && when.Ways.Count == 1
            ? when.Ways[0] with { Text = text }
            : Unsure(when.Problem ?? Tr("Which do you mean?"), when.Ways.Select(w => w with { Text = text }), text);
    }

    private static Reading Unsure(string doubt, IEnumerable<Reading> ways, string asWritten) => new(asWritten)
    {
        Doubt = doubt,
        Choices = [.. ways.Where(w => w.Text.Length > 0).Distinct().Take(4), new Reading(asWritten)],
    };

    // ---- the sentence ----

    /// <summary>What some phrases come to together: the ways to read them, or what is wrong.</summary>
    private sealed record Found(List<Reading> Ways, string? Problem);

    /// <summary>For words that must all say when. Null if one of them does not.</summary>
    private Found? All()
    {
        var phrases = Phrases();
        var at = 0;
        foreach (var phrase in phrases)
        {
            if (phrase.From != at) return null;
            at = phrase.To;
        }

        return at == _words.Length ? Together(phrases) : null;
    }

    private Reading Read()
    {
        var phrases = Phrases();

        // From each end, as far as they go without a gap.
        var (head, tail) = (0, _words.Length);
        var ends = new List<Phrase>();
        for (var i = phrases.Count - 1; i >= 0 && phrases[i].To == tail; i--)
        {
            ends.Insert(0, phrases[i]);
            tail = phrases[i].From;
        }

        var starts = new List<Phrase>();
        foreach (var phrase in phrases)
        {
            if (phrase.From != head || phrase.To > tail) break;
            starts.Add(phrase);
            head = phrase.To;
        }

        List<Phrase> edges = [.. starts, .. ends];

        // A weak one in the middle is an ordinary word.
        var middle = phrases.Where(p => p.From >= head && p.To <= tail && !p.Weak).ToList();
        if (edges.Count == 0 && middle.Count == 0) return new Reading(_typed);

        if (head >= tail)
        {
            // Nothing but a time. "Sunday" may be all somebody wants to write down.
            return Unsure(Tr("That says when, and not what there is to do."), [], _typed);
        }

        var whole = Together(edges);
        var text = Text(head, tail, []);

        if (middle.Count > 0)
        {
            var together = Together([.. edges, .. middle]);
            var ways = together.Problem is null ? together.Ways.Select(w => w with { Text = Text(head, tail, middle) }) : [];
            if (edges.Count > 0 && whole.Problem is null) ways = ways.Concat(whole.Ways.Select(w => w with { Text = text }));
            var word = string.Join(' ', _said[middle[0].From..middle[0].To]);
            return Unsure(together.Problem ?? Tr($"Is “{word}” when to do it, or part of what there is to do?"), ways, _typed);
        }

        if (whole.Problem is { } problem) return Unsure(problem, whole.Ways.Select(w => w with { Text = text }), _typed);

        if (IsPartOfText(starts, ends, head, tail) is { } doubtful)
        {
            return Unsure(Tr($"Is “{doubtful}” when to do it, or part of what there is to do?"),
                whole.Ways.Select(w => w with { Text = text }), _typed);
        }

        return whole.Ways.Count == 1
            ? whole.Ways[0] with { Text = text }
            : Unsure(Tr("Which do you mean?"), whole.Ways.Select(w => w with { Text = text }), _typed);
    }

    /// <summary>The words at an end that may not say when at all, or null.</summary>
    private string? IsPartOfText(List<Phrase> starts, List<Phrase> ends, int head, int tail)
    {
        if (ends.Count > 0 && (ends.TrueForAll(p => p.Weak) || Before.Contains(_words[tail - 1])))
            return string.Join(' ', _said[tail..]);

        // "Monday meeting notes" are notes. "Monday 9am call the bank" is a time.
        if (starts.Count > 0 && (starts.TrueForAll(p => p.Weak) || starts is [{ Named: not null, From: 0, To: 1 }]) && ends.Count == 0)
            return string.Join(' ', _said[..head]);

        return null;
    }

    /// <summary>The words that are left, as they were typed, without a dangling "-" or ",".</summary>
    private string Text(int from, int to, List<Phrase> without)
    {
        var kept = Enumerable.Range(from, to - from).Where(i => !without.Exists(p => i >= p.From && i < p.To)).Select(i => _said[i]);
        return string.Join(' ', kept).Trim(' ', ',', ';', '-', '–', '—', ':');
    }

    // ---- what the phrases say together ----

    private Found Together(List<Phrase> phrases)
    {
        if (phrases.Count == 0) return new Found([], null);
        if (phrases.Select(p => p.Problem).FirstOrDefault(p => p is not null) is { } problem)
            return new Found([.. phrases.Where(p => p.Problem is not null).SelectMany(p => p.Days).Select(d => new Reading("", d))], problem);

        if (phrases.Where(p => p.ExactUtc is not null).ToList() is { Count: > 0 } exact)
        {
            return phrases.Count > 1 ? Wrong(Tr("That has two times in it.")) : new Found([exact[0].ExactUtc is { } utc ? At(utc) : new Reading("")], null);
        }

        // ---- the time ----

        List<TimeOnly>? times = null;
        foreach (var phrase in phrases.Where(p => p.Times.Length > 0))
        {
            times = times is null ? [.. phrase.Times] : [.. times.Intersect(phrase.Times)];
            if (times.Count == 0) return Wrong(Tr("That has two times in it."));
        }

        var midnight = phrases.Exists(p => p.Midnight);
        if (midnight && times is not null) return Wrong(Tr("That has two times in it."));

        var parts = phrases.Where(p => p.Part != Part.None).ToList();
        var asksTime = false;
        foreach (var part in parts)
        {
            if (midnight) continue;
            if (times is null)
            {
                asksTime |= !part.PartIsEnough;
                continue;
            }

            var fits = times.Where(t => Fits(t, part.Part)).ToList();
            if (fits.Count == 0) return Wrong(Tr("The time and the part of the day do not go together."));
            times = fits;
        }

        // ---- the day, or the repeat ----

        if (phrases.Count(p => p.Repeat is not null) > 1) return Wrong(Tr("That repeats in two ways."));
        if (phrases.Find(p => p.Repeat is not null) is { Repeat: { } repeat }) return Repeating(repeat, phrases, times, midnight, asksTime ? parts[0].Part : Part.None);

        List<DateOnly>? days = null;
        foreach (var phrase in phrases.Where(p => p.Days.Length > 0))
        {
            var before = days;
            days = days is null ? [.. phrase.Days] : [.. days.Intersect(phrase.Days)];
            if (days.Count > 0) continue;

            // "Monday 1 January", when that is a Friday.
            if (before!.Count > 0 && phrases.Find(p => p.Named is not null) is not null && phrases.Exists(p => p.Named is null && p.Days.Length > 0))
            {
                var date = phrases.First(p => p.Named is null && p.Days.Length > 0).Days[0];
                var name = phrases.First(p => p.Named is not null).Named!.Value;
                if (date.DayOfWeek == name)
                {
                    days = [date];
                    continue;
                }

                var (written, real) = (Wording.Date(date, _today), Wording.DayName(date.DayOfWeek));
                return new Found([.. Ways([date], times, midnight)], Tr($"{written} is a {real}."));
            }

            return Wrong(Tr("That has two days in it."));
        }

        if (asksTime)
        {
            var on = days ?? [_today];
            return new Found([.. Ways(on, [.. Usual(parts[0].Part)], false), .. days is null ? [] : days.Select(d => new Reading("", d))], Tr("At what time?"));
        }

        if (midnight && days is null) return new Found([new Reading("", _today.AddDays(1), TimeOnly.MinValue)], null);
        if (midnight) return new Found([.. Ways(days!, null, true)], Tr("Midnight at the beginning of that day, or at the end of it?"));

        if (days is not null && times is null)
        {
            var left = days.Where(d => d >= _today).ToList();
            return left.Count == 0 ? Wrong(Tr("That day has gone by.")) : new Found([.. left.Select(d => new Reading("", d))], null);
        }

        // A time and no day is the next time it is that time.
        if (days is null)
        {
            return new Found([.. times!.Select(t => new Reading("", IsToCome(_today, t) ? _today : _today.AddDays(1), t)).OrderBy(r => (r.Day, r.Time))], null);
        }

        var ways = Ways(days, times, false).ToList();
        if (ways.Count > 0) return new Found(ways, null);
        if (days.TrueForAll(d => d < _today)) return Wrong(Tr("That day has gone by."));
        return new Found([.. times!.Select(t => new Reading("", _today.AddDays(1), t)), new Reading("", _today)], Tr("That time has gone by today."));
    }

    private static Found Wrong(string problem) => new([], problem);

    /// <summary>Every day with every time, without the ones that have gone by.</summary>
    private IEnumerable<Reading> Ways(List<DateOnly> days, List<TimeOnly>? times, bool midnight) =>
        midnight
            ? days.SelectMany(d => new[] { d, d.AddDays(1) }).Where(d => IsToCome(d, TimeOnly.MinValue)).Select(d => new Reading("", d, TimeOnly.MinValue))
            : times is null
                ? days.Select(d => new Reading("", d))
                : days.SelectMany(d => times.Where(t => IsToCome(d, t)).Select(t => new Reading("", d, t)));

    private bool IsToCome(DateOnly day, TimeOnly time) => Moments.ToUtc(day, time, _zone) > _nowUtc;

    private Reading At(DateTime utc)
    {
        var local = Moments.Local(utc, _zone);
        var (day, time) = (DateOnly.FromDateTime(local), new TimeOnly(local.Hour, local.Minute));
        return new Reading("", day, time, ExactUtc: Moments.ToUtc(day, time, _zone) == utc ? null : utc);
    }

    private Found Repeating(Repeat repeat, List<Phrase> phrases, List<TimeOnly>? times, bool midnight, Part ask)
    {
        var start = phrases.Find(p => p.IsStart);
        var from = start is null ? _today : start.Days.FirstOrDefault(_today);
        if (from < _today) return Wrong(Tr("That day has gone by."));

        foreach (var other in phrases.Where(p => p != start && p.Repeat is null && (p.Days.Length > 0 || p.Named is not null)))
        {
            // "Every week on Monday", "every month on the 31st", "every year on 25 December".
            if (repeat is { Every: Every.Week, On: Weekdays.None } && other.Named is { } name) repeat = repeat with { On = Repeat.Flag(name) };
            else if (repeat is { Every: Every.Month, Day: 0 } && other.MonthDay > 0) repeat = repeat with { Day = other.MonthDay };
            else if (repeat is { Every: Every.Year, Day: 0 } && other.Days is [var date]) repeat = repeat with { Day = date.Day, Month = date.Month };
            else return Wrong(Tr("That repeats, and has a day in it as well."));
        }

        repeat = repeat.Every switch
        {
            Every.Week when repeat.On == Weekdays.None => repeat with { On = Repeat.Flag(from.DayOfWeek) },
            Every.Month when repeat.Day == 0 => repeat with { Day = from.Day },
            Every.Year when repeat.Day == 0 => repeat with { Day = from.Day, Month = from.Month },
            _ => repeat,
        };

        if (midnight) times = [TimeOnly.MinValue];
        if (ask != Part.None) return new Found([.. Usual(ask).Select(t => First(t))], Tr("At what time?"));
        return times is null ? new Found([First(null)], null) : new Found([.. times.Select(t => First(t))], null);

        Reading First(TimeOnly? time)
        {
            var day = repeat.OnOrAfter(from);
            if (time is { } at && !IsToCome(day, at)) day = repeat.NextAfter(day);
            return new Reading("", day, time, repeat);
        }
    }

    private static bool Fits(TimeOnly time, Part part) => part switch
    {
        Part.Morning => time.Hour < 12,
        Part.Afternoon => time.Hour is >= 12 and < 18,
        Part.Evening => time.Hour is >= 16,
        _ => time.Hour is >= 18,
    };

    private static TimeOnly[] Usual(Part part) => part switch
    {
        Part.Morning => [new(8, 0), new(9, 0), new(10, 0)],
        Part.Afternoon => [new(14, 0), new(15, 0), new(16, 0)],
        Part.Evening => [new(18, 0), new(19, 0), new(20, 0)],
        _ => [new(20, 0), new(21, 0), new(22, 0)],
    };

    // ---- finding the phrases ----

    private List<Phrase> Phrases()
    {
        var found = new List<Phrase>();
        for (var i = 0; i < _words.Length;)
        {
            if (At(i) is { } phrase)
            {
                found.Add(phrase);
                i = phrase.To;
            }
            else
            {
                i++;
            }
        }

        return found;
    }

    /// <summary>A word past the end is no word, so nothing below has to count.</summary>
    private string Word(int i) => i >= 0 && i < _words.Length ? _words[i] : "";

    private Phrase? At(int i)
    {
        if (Repeats(i) is { } repeat) return repeat;
        if (InAWhile(i) is { } later) return later;

        if (Word(i) is "starting" or "from" or "beginning")
        {
            var from = Word(i + 1) is "on" ? i + 2 : i + 1;
            return Day(from) is { Problem: null, Days: [_] } start && HasRepeatBefore(i) ? start with { From = i, IsStart = true, Weak = false } : null;
        }

        // "On", "by", "due", "due by": what comes after is a day or a time, and not a word.
        var inner = i;
        if (Word(inner) is "due") inner++;
        if (Word(inner) is "on" or "by") inner++;
        if ((Day(inner) ?? Clock(inner, Word(inner - 1) is "by" && inner > i)) is { } day) return day with { From = i, Weak = day.Weak && inner == i };

        if (Word(i) is "at" or "@" || (Word(i) is "due" && Word(i + 1) is "at"))
        {
            inner = Word(i) is "due" ? i + 2 : i + 1;
            return Clock(inner, afterAt: true) is { } at ? at with { From = i } : null;
        }

        return null;
    }

    private bool HasRepeatBefore(int i) => Enumerable.Range(0, i).Any(at => Repeats(at) is not null);

    private Phrase? Repeats(int i)
    {
        var word = Word(i);
        var end = i + 1 == _words.Length || Word(i + 1) is "at" or "starting" or "from" || Clock(i + 1, false) is not null;

        if (word is "daily" or "everyday" && end) return new Phrase(i, i + 1) { Repeat = new Repeat(Every.Day) };
        if (word is "weekly" && end) return new Phrase(i, i + 1) { Repeat = new Repeat(Every.Week) };
        if (word is "monthly" && end) return new Phrase(i, i + 1) { Repeat = new Repeat(Every.Month) };
        if (word is "yearly" or "annually" && end) return new Phrase(i, i + 1) { Repeat = new Repeat(Every.Year) };
        if (word is "fortnightly" or "biweekly" or "hourly" or "quarterly" && end) return NotSimple(i, i + 1);

        var plural = word is "on" ? i + 1 : i;
        if (Word(plural) is "weekdays" && (plural > i || end)) return new Phrase(i, plural + 1) { Repeat = new Repeat(Every.Week, Weekdays.Workdays) };
        if (plural > i && Word(plural).EndsWith('s') && DayNamed(Word(plural)[..^1], out _) is not null) return Week(i, plural, plurals: true);

        // "On the 1st of every month".
        var nth = word is "on" ? i + 1 : i;
        if (Word(nth) is "the") nth++;
        if (Nth(Word(nth)) is { } day && Word(nth + 1) is "of" && Word(nth + 2) is "every" or "each" && Word(nth + 3) is "month")
            return new Phrase(i, nth + 4) { Repeat = new Repeat(Every.Month, Day: day) };

        if (word is not ("every" or "each")) return null;

        switch (Word(i + 1))
        {
            case "day": return new Phrase(i, i + 2) { Repeat = new Repeat(Every.Day) };
            case "weekday" or "workday": return new Phrase(i, i + 2) { Repeat = new Repeat(Every.Week, Weekdays.Workdays) };
            case "working" when Word(i + 2) is "day": return new Phrase(i, i + 3) { Repeat = new Repeat(Every.Week, Weekdays.Workdays) };
            case "weekend": return new Phrase(i, i + 2) { Repeat = new Repeat(Every.Week, Weekdays.Weekend) };
            case "week": return new Phrase(i, i + 2) { Repeat = new Repeat(Every.Week) };
            case "month": return new Phrase(i, i + 2) { Repeat = new Repeat(Every.Month) };
            case "year": return new Phrase(i, i + 2) { Repeat = new Repeat(Every.Year) };
            case "other" or "second" or "third" when Word(i + 2).Length > 0: return NotSimple(i, i + 3);
            case "fortnight" or "hour" or "minute" or "quarter" or "half": return NotSimple(i, i + 2);
            case var part when PartNamed(part) is { } named: return new Phrase(i, i + 2) { Repeat = new Repeat(Every.Day), Part = named };
        }

        if (Number(Word(i + 1)) is not null && Unit().IsMatch(Word(i + 2))) return NotSimple(i, i + 3);
        if (Nth(Word(i + 1)) is { } of)
        {
            var to = Word(i + 2) is "of" && Word(i + 3) is "the" && Word(i + 4) is "month" ? i + 5 : i + 2;
            if (Dated(i + 1) is not { }) return new Phrase(i, to) { Repeat = new Repeat(Every.Month, Day: of) };
        }

        if (Dated(i + 1) is { Problem: null, Days: [var date] } dated && dated.To - dated.From <= 3 && !Year().IsMatch(Word(dated.To - 1)))
            return new Phrase(i, dated.To) { Repeat = new Repeat(Every.Year, Day: date.Day, Month: date.Month) };

        return Week(i, i + 1, plurals: false);
    }

    /// <summary>"Every Monday and Thursday morning", "on Tuesdays".</summary>
    private Phrase? Week(int from, int i, bool plurals)
    {
        var days = Weekdays.None;
        var to = i;
        for (var at = i; ; at++)
        {
            if (at > i && Word(at) is "and" or "&") at++;
            var word = Word(at);
            if ((DayNamed(word, out _) ?? (plurals && word.EndsWith('s') ? DayNamed(word[..^1], out _) : null)) is not { } day) break;
            days |= Repeat.Flag(day);
            to = at + 1;
        }

        if (days == Weekdays.None) return null;
        return PartNamed(Word(to)) is { } part
            ? new Phrase(from, to + 1) { Repeat = new Repeat(Every.Week, days), Part = part }
            : new Phrase(from, to) { Repeat = new Repeat(Every.Week, days) };
    }

    private static Phrase NotSimple(int from, int to) => new(from, to)
    {
        Problem = Tr("Islet can repeat something every day, on days of the week, every month or every year, and nothing else."),
    };

    /// <summary>"In 20 minutes", "in two weeks", "3 days from now".</summary>
    private Phrase? InAWhile(int i)
    {
        var fromNow = Word(i) is not "in";
        var at = fromNow ? i : i + 1;

        if (!fromNow && Word(at) is "half" && Word(at + 1) is "an" && Word(at + 2) is "hour") return Soon(TimeSpan.FromMinutes(30), at + 3);
        if (Number(Word(at)) is not { } many)
        {
            // "In 20min", with nothing between.
            if (fromNow || Together().Match(Word(at)) is not { Success: true } both) return null;
            return Spell(int.Parse(both.Groups[1].Value, CultureInfo.InvariantCulture), both.Groups[2].Value, at + 1);
        }

        return Spell(many, Word(at + 1), at + 2);

        Phrase? Spell(int count, string unit, int to)
        {
            if (fromNow)
            {
                if (Word(to) is not "from" || Word(to + 1) is not "now") return null;
                to += 2;
            }

            if (count is < 1 or > 1000) return null;
            return unit switch
            {
                "minute" or "minutes" or "min" or "mins" => Soon(TimeSpan.FromMinutes(count), to),
                "hour" or "hours" or "hr" or "hrs" or "h" => Soon(TimeSpan.FromHours(count), to),
                "day" or "days" => On(_today.AddDays(count)),
                "week" or "weeks" => On(_today.AddDays(count * 7)),
                "month" or "months" => On(_today.AddMonths(count)),
                "year" or "years" => On(_today.AddYears(count)),
                _ => null,
            };

            Phrase On(DateOnly day) => new(i, to) { Days = [day] };
        }

        Phrase Soon(TimeSpan time, int to)
        {
            // To the minute, and never sooner than was asked.
            var utc = _nowUtc + time;
            var whole = new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMinute), DateTimeKind.Utc);
            return new Phrase(i, to) { ExactUtc = whole == utc ? utc : whole.AddMinutes(1) };
        }
    }

    // ---- days ----

    private Phrase? Day(int i)
    {
        var word = Word(i);
        switch (word)
        {
            case "today": return WithPart(new Phrase(i, i + 1) { Days = [_today] });
            case "tonight": return new Phrase(i, i + 1) { Days = [_today], Part = Part.Night, PartIsEnough = true };
            case "tomorrow" or "tmrw" or "tmr" or "tomorow" or "tommorow" or "tommorrow":
                return WithPart(new Phrase(i, i + 1) { Days = [_today.AddDays(1)] });
            case "yesterday": return new Phrase(i, i + 1) { Problem = Tr("That day has gone by.") };
        }

        if (word is "the" && Word(i + 1) is "day" && Word(i + 2) is "after" && Word(i + 3) is "tomorrow") return new Phrase(i, i + 4) { Days = [_today.AddDays(2)] };
        if (word is "day" && Word(i + 1) is "after" && Word(i + 2) is "tomorrow") return new Phrase(i, i + 3) { Days = [_today.AddDays(2)] };

        // "This evening", "in the morning". The day is left to the time.
        if (word is "this" && PartNamed(Word(i + 1)) is { } today) return new Phrase(i, i + 2) { Days = [_today], Part = today };
        if (word is "in" && Word(i + 1) is "the" && PartNamed(Word(i + 2)) is { } part) return new Phrase(i, i + 3) { Part = part };

        if (word is "this" or "next" or "coming" && Vague(i) is { } vague) return vague;
        if (word is "this" or "next" or "coming" && DayNamed(Word(i + 1), out _) is { } named) return WithPart(new Phrase(i, i + 2) { Days = Called(word, named), Named = named });

        if (Dated(i) is { } dated) return dated;
        if (word is "the" && DayNumber(Word(i + 1)) is not null && Dated(i + 1) is { } the) return the with { From = i };

        if (word is "the" && Nth(Word(i + 1)) is { } nth) return OfThisMonth(i, i + 2, nth);
        if (Nth(word) is { } bare) return OfThisMonth(i, i + 1, bare);

        if (word is "in" && MonthNamed(Word(i + 1)) is { } month)
        {
            var first = new DateOnly(_today.Year, month, 1);
            return new Phrase(i, i + 2) { Days = [first < _today ? first.AddYears(1) : first], Problem = Tr("Which day of that month?") };
        }

        if (DayNamed(word, out var isShort) is not { } name) return null;

        // On its own a short one is as likely a word: "sun", "sat", "wed", "mon". Beside a time it is a day.
        var beside = Clock(i + 1, false) is not null || Word(i + 1) is "at" || PartNamed(Word(i + 1)) is not null || Dated(i + 1) is not null ||
                     (i > 0 && Clock(i - 1, false) is { } before && before.To == i);
        return WithPart(new Phrase(i, i + 1) { Days = Called("", name), Named = name, Weak = isShort && !beside });
    }

    /// <summary>"Next week", "this weekend": no one day, so the likely ones are offered.</summary>
    private Phrase? Vague(int i)
    {
        var next = Word(i) is "next";
        var monday = _today.AddDays(8 - (_today.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)_today.DayOfWeek));
        var saturday = _today.AddDays(((int)DayOfWeek.Saturday - (int)_today.DayOfWeek + 7) % 7);
        DateOnly[]? days = Word(i + 1) switch
        {
            "week" => next ? [monday, _today.AddDays(7)] : [_today, monday.AddDays(-3)],
            "weekend" => next ? [saturday.AddDays(7), saturday.AddDays(8)] : [saturday, saturday.AddDays(1)],
            "month" => next ? [new DateOnly(_today.Year, _today.Month, 1).AddMonths(1), _today.AddMonths(1)] : [_today],
            "year" => next ? [new DateOnly(_today.Year + 1, 1, 1)] : [_today],
            _ => null,
        };
        return days is null ? null : new Phrase(i, i + 2) { Days = [.. days.Where(d => d >= _today).Distinct()], Problem = Tr("Which day?") };
    }

    /// <summary>Which day a name means. Two of them where people do not agree.</summary>
    private DateOnly[] Called(string word, DayOfWeek name)
    {
        var ahead = ((int)name - (int)_today.DayOfWeek + 7) % 7;
        if (word is "this" or "coming") return [_today.AddDays(ahead)];

        // Its own name, today: now, or in a week?
        if (ahead == 0) return word is "next" ? [_today.AddDays(7)] : [_today, _today.AddDays(7)];
        if (word is not "next") return [_today.AddDays(ahead)];

        // On a Monday, "next Friday" is this week's to some people. On a Saturday it is one day to everybody.
        var monday = ((int)_today.DayOfWeek + 6) % 7;
        return monday + ahead >= 7 ? [_today.AddDays(ahead)] : [_today.AddDays(ahead), _today.AddDays(ahead + 7)];
    }

    private Phrase WithPart(Phrase day) => PartNamed(Word(day.To)) is { } part ? day with { To = day.To + 1, Part = part, Weak = false } : day;

    /// <summary>The next month that has one, which for the 31st may not be the next month.</summary>
    private Phrase OfThisMonth(int from, int to, int nth)
    {
        var month = new DateOnly(_today.Year, _today.Month, 1);
        while (nth > DateTime.DaysInMonth(month.Year, month.Month) || month.AddDays(nth - 1) < _today) month = month.AddMonths(1);
        return new Phrase(from, to) { Days = [month.AddDays(nth - 1)], MonthDay = nth, Weak = true };
    }

    /// <summary>"31 December", "Dec 31st, 2027", "31/12", "2027-12-31".</summary>
    private Phrase? Dated(int i)
    {
        var word = Word(i);

        if (Iso().Match(word) is { Success: true } iso) return Full(i, i + 1, Of(iso, 1), Of(iso, 2), Of(iso, 3));

        if (Slashes().Match(word) is { Success: true } slashes)
        {
            var (first, second) = (Of(slashes, 1), Of(slashes, 3));

            // As Windows writes a date here, unless only the other way round is one.
            var pattern = _culture.DateTimeFormat.ShortDatePattern;
            var dayFirst = pattern.IndexOf('d', StringComparison.Ordinal) < pattern.IndexOf('M', StringComparison.Ordinal);
            if (dayFirst ? second > 12 && first <= 12 : first > 12 && second <= 12) dayFirst = !dayFirst;
            var (day, month) = dayFirst ? (first, second) : (second, first);

            if (!slashes.Groups[4].Success) return slashes.Groups[2].Value == "/" ? WithoutYear(i, i + 1, day, month) is { Problem: null } d ? d with { Weak = true } : null : null;
            var year = Of(slashes, 4);
            return Full(i, i + 1, year < 100 ? 2000 + year : year, month, day);
        }

        int number, at;
        if (DayNumber(word) is { } before)
        {
            at = Word(i + 1) is "of" ? i + 2 : i + 1;
            if (MonthNamed(Word(at)) is not { } month) return null;
            (number, at) = (before, at + 1);
            return Rest(month);
        }

        if (MonthNamed(word) is not { } leading) return null;
        at = Word(i + 1) is "the" ? i + 2 : i + 1;
        if (DayNumber(Word(at)) is not { } after) return null;
        (number, at) = (after, at + 1);

        // "March 4pm" is not the 4th.
        if (Word(at) is "am" or "pm") return null;
        return Rest(leading);

        Phrase Rest(int month) => Year().IsMatch(Word(at))
            ? Full(i, at + 1, int.Parse(Word(at), CultureInfo.InvariantCulture), month, number)
            : WithoutYear(i, at, number, month);

        static int Of(Match match, int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
    }

    private Phrase Full(int from, int to, int year, int month, int day)
    {
        if (year is < 1900 or > 2199 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return NoSuchDay(from, to);
        var date = new DateOnly(year, month, day);
        return date < _today ? new Phrase(from, to) { Problem = Tr("That day has gone by.") } : new Phrase(from, to) { Days = [date] };
    }

    private Phrase WithoutYear(int from, int to, int day, int month)
    {
        if (month is < 1 or > 12) return NoSuchDay(from, to);

        // The next time it comes round, the 29th of February included.
        for (var year = _today.Year; year <= _today.Year + 8; year++)
        {
            if (day >= 1 && day <= DateTime.DaysInMonth(year, month) && new DateOnly(year, month, day) is var date && date >= _today)
                return new Phrase(from, to) { Days = [date] };
        }

        return NoSuchDay(from, to);
    }

    private static Phrase NoSuchDay(int from, int to) => new(from, to) { Problem = Tr("There is no such day.") };

    // ---- times ----

    /// <param name="afterAt">With "at" before it, a number alone is a time.</param>
    private Phrase? Clock(int i, bool afterAt)
    {
        var word = Word(i);
        if (word is "noon" or "midday") return new Phrase(i, i + 1) { Times = [new TimeOnly(12, 0)] };
        if (word is "midnight") return new Phrase(i, i + 1) { Midnight = true };

        if (Range().IsMatch(word)) return new Phrase(i, i + 1) { Problem = Tr("That has two times in it.") };
        if (Time().Match(word) is not { Success: true } match) return null;

        var hour = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var hasMinutes = match.Groups[3].Success;
        var minute = hasMinutes ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
        var half = match.Groups[4].Value;
        var to = i + 1;

        // "4 pm", "4 o'clock".
        if (half.Length == 0 && Half().Match(Word(to)) is { Success: true } apart)
        {
            half = apart.Value;
            to++;
        }

        var clock = false;
        if (half.Length == 0 && !hasMinutes && Word(to) is "o'clock" or "oclock")
        {
            clock = true;
            to++;
        }

        // Without any of these it is a number: "read chapter 4", "version 4.30".
        if (half.Length == 0 && !clock && !afterAt && (!hasMinutes || match.Groups[2].Value != ":")) return null;

        if (minute > 59 || hour > 23 || (half.Length > 0 && hour is < 1 or > 12)) return new Phrase(i, to) { Problem = Tr("There is no such time.") };
        if (half.Length > 0) return new Phrase(i, to) { Times = [new TimeOnly((hour % 12) + (half[0] == 'p' ? 12 : 0), minute)] };

        // "16:00", "00:30" and "09:00" can only be one time. "9:00" and "at 4" are two. "11:00" is
        // one where Windows writes the afternoon as 13:00, and two where it writes it as 1 PM.
        if (hour is 0 or > 12 || (match.Groups[1].Value.Length == 2 && (hour < 10 || (hasMinutes && CountsTo24)))) return new Phrase(i, to) { Times = [new TimeOnly(hour, minute)] };

        var (early, late) = (new TimeOnly(hour % 12, minute), new TimeOnly((hour % 12) + 12, minute));
        return new Phrase(i, to) { Times = hour is >= 7 and < 12 ? [early, late] : [late, early] };
    }

    private bool CountsTo24 => _culture.DateTimeFormat.ShortTimePattern.Contains('H', StringComparison.Ordinal);

    // ---- words ----

    private static string Plain(string word)
    {
        var plain = word.ToLowerInvariant().Replace('’', '\'');
        if (plain is "a.m." or "p.m." or "a.m" or "p.m") return plain;
        return plain.Length > 1 ? plain.TrimEnd(',', ';', ':', '!', '?', ')', '.').TrimStart('(') : plain;
    }

    private DayOfWeek? DayNamed(string word, out bool isShort)
    {
        isShort = false;
        if (word.Length < 2) return null;

        for (var day = DayOfWeek.Sunday; day <= DayOfWeek.Saturday; day++)
        {
            if (Same(CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(day)) || Same(_culture.DateTimeFormat.GetDayName(day))) return day;
        }

        isShort = true;
        for (var day = DayOfWeek.Sunday; day <= DayOfWeek.Saturday; day++)
        {
            if (Same(CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName(day)) || Same(_culture.DateTimeFormat.GetAbbreviatedDayName(day))) return day;
        }

        return word switch
        {
            "tues" => DayOfWeek.Tuesday,
            "weds" => DayOfWeek.Wednesday,
            "thur" or "thurs" => DayOfWeek.Thursday,
            _ => null,
        };

        bool Same(string name) => string.Equals(name.TrimEnd('.'), word, StringComparison.OrdinalIgnoreCase);
    }

    private int? MonthNamed(string word)
    {
        if (word.Length < 3) return null;
        if (word is "sept") return 9;

        for (var month = 1; month <= 12; month++)
        {
            foreach (var format in new[] { CultureInfo.InvariantCulture.DateTimeFormat, _culture.DateTimeFormat })
            {
                if (Same(format.GetMonthName(month)) || Same(format.GetAbbreviatedMonthName(month)) || Same(format.MonthGenitiveNames[month - 1])) return month;
            }
        }

        return null;

        bool Same(string name) => string.Equals(name.TrimEnd('.'), word, StringComparison.OrdinalIgnoreCase);
    }

    private static Part? PartNamed(string word) => word switch
    {
        "morning" => Part.Morning,
        "afternoon" => Part.Afternoon,
        "evening" => Part.Evening,
        "night" => Part.Night,
        _ => null,
    };

    /// <summary>"31st": with its ending, so that it is never just a number.</summary>
    private static int? Nth(string word) =>
        Ordinal().Match(word) is { Success: true } match && int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) is >= 1 and <= 31 and var day ? day : null;

    /// <summary>"31" or "31st", next to the name of a month.</summary>
    private static int? DayNumber(string word) =>
        OrdinalOrNot().Match(word) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    private static int? Number(string word) =>
        Numbers.TryGetValue(word, out var number) ? number
        : word.Length is > 0 and <= 4 && word.All(char.IsAsciiDigit) ? int.Parse(word, CultureInfo.InvariantCulture) : null;

    [GeneratedRegex("^[\"“](.+)[\"”](.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^(\d{1,2})(?:([:.])(\d{2}))?(am|pm|a\.m\.?|p\.m\.?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Time();

    [GeneratedRegex(@"^(?:am|pm|a\.m\.?|p\.m\.?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Half();

    [GeneratedRegex(@"^\d{1,2}(?::\d{2})?(?:am|pm)?[-–]\d{1,2}(?::\d{2})?(?:am|pm)$|^\d{1,2}:\d{2}[-–]\d{1,2}:\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex Range();

    [GeneratedRegex(@"^(\d{1,2})(?:st|nd|rd|th)$", RegexOptions.CultureInvariant)]
    private static partial Regex Ordinal();

    [GeneratedRegex(@"^(\d{1,2})(?:st|nd|rd|th)?$", RegexOptions.CultureInvariant)]
    private static partial Regex OrdinalOrNot();

    [GeneratedRegex(@"^(\d{4})-(\d{1,2})-(\d{1,2})$", RegexOptions.CultureInvariant)]
    private static partial Regex Iso();

    [GeneratedRegex(@"^(\d{1,2})([/.\-])(\d{1,2})(?:\2(\d{4}|\d{2}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Slashes();

    [GeneratedRegex(@"^(?:19|20|21)\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex Year();

    [GeneratedRegex(@"^(\d{1,3})(minutes?|mins?|hours?|hrs?|h|days?|weeks?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Together();

    [GeneratedRegex("^(?:minute|hour|day|week|month|year|weekday)s?$", RegexOptions.CultureInvariant)]
    private static partial Regex Unit();

    // ---- and back ----

    /// <summary>A sentence that reads as exactly this, to be changed in the field. Not translated: it is what somebody could have typed, and typing is read in English whatever the region is.</summary>
    internal static string Write(string text, DateOnly? day, TimeOnly? time, Repeat? repeat)
    {
        var parts = new List<string> { $"\"{text}\"" };
        var names = CultureInfo.InvariantCulture.DateTimeFormat;
        var date = day is { } known ? string.Create(CultureInfo.InvariantCulture, $"{known.Day} {names.GetMonthName(known.Month).ToLowerInvariant()} {known.Year}") : "";

        if (repeat is null)
        {
            parts.Add(date);
        }
        else
        {
            // Not translated: see above.
            parts.Add(repeat.Every switch
            {
                Every.Day => "every day",
                Every.Week when repeat.On == Weekdays.Workdays => "every weekday",
                Every.Week => "every " + string.Join(" and ", Enum.GetValues<DayOfWeek>().Where(d => repeat.On.HasFlag(Repeat.Flag(d))).Select(d => names.GetDayName(d).ToLowerInvariant())),
                Every.Month => string.Create(CultureInfo.InvariantCulture, $"every {repeat.Day}{Ending(repeat.Day)}"),
                _ => string.Create(CultureInfo.InvariantCulture, $"every {repeat.Day} {names.GetMonthName(repeat.Month).ToLowerInvariant()}"),
            });
            // Not translated: see above.
            parts.Add("starting " + date);
        }

        // "11:00" is two times to some regions, so those say which. Not translated: see above.
        if (time is { } at) parts.Add("at " + at.ToString("HH:mm", CultureInfo.InvariantCulture) + (at.Hour switch { 10 or 11 => "am", 12 => "pm", _ => "" }));
        return string.Join(' ', parts.Where(p => p.Length > 0));

        // Not translated either.
        static string Ending(int day) => day is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
    }
}
