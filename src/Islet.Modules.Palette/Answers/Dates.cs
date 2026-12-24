// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Palette.Answers;

/// <summary>
/// Counting days: days until 15 march, 3 weeks from today, 15 march + 45 days, what day
/// is 15 march 2027.
///
/// Month and day names are English, like the rest of Islet. The order of 3/4 is the
/// region's, and every answer says the whole date it understood.
/// </summary>
internal static class Dates
{
    private enum Step
    {
        Minute, Hour, Day, Week, Month, Year,
    }

    /// <summary>Which 15 March is meant when no year is given.</summary>
    internal enum Lean
    {
        Ahead, Behind,
    }

    /// <summary>More of anything than the calendar has room for, and few enough to multiply safely.</summary>
    private const int Most = 5_300_000;

    private const string TooFar = "That is further than the calendar goes";

    private static readonly string[] Months =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    private static readonly string[] Weekdays =
        ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];

    /// <param name="text">Lower case, trimmed, with single spaces.</param>
    public static Answer? For(string text, Surroundings around)
    {
        text = text.TrimEnd('?', ' ');
        try
        {
            return Weekday(text, around) ?? Between(text, around) ?? Away(text, around);
        }
        catch (ArgumentOutOfRangeException)
        {
            // The year 10,000, or before the year 1.
            return Answer.None(TooFar, text);
        }
    }

    private static Answer? Weekday(string text, Surroundings around)
    {
        if (After(text, "what day is ", "what day was ", "what day will be ") is not { } phrase) return null;
        if (Read(phrase, around, Lean.Ahead) is not { } date) return null;

        var name = date.ToString("dddd", around.Dates);
        return new Answer(name, Long(date, around), name) { Glyph = Glyph };
    }

    // ---- how long between two days ----

    private static Answer? Between(string text, Surroundings around)
    {
        if (After(text, "how many ") is { } asked) text = asked;

        var space = text.IndexOf(' ', StringComparison.Ordinal);
        if (space < 0 || StepNamed(text[..space]) is not { } step || step is not (Step.Day or Step.Week or Step.Month)) return null;

        var rest = text[(space + 1)..];
        if (After(rest, "are there ", "is it ") is { } filler) rest = filler;

        DateOnly from, to;
        if (After(rest, "until ", "till ", "til ", "to ") is { } until)
        {
            if (Read(until, around, Lean.Ahead) is not { } date) return null;
            (from, to) = (around.Today, date);
        }
        else if (After(rest, "since ") is { } since)
        {
            if (Read(since, around, Lean.Behind) is not { } date) return null;
            (from, to) = (date, around.Today);
        }
        else if ((Pair(rest, "between ", " and ") ?? Pair(rest, "from ", " to ") ?? Pair(rest, "from ", " until ")) is var (first, second))
        {
            if (Read(first, around, Lean.Ahead) is not { } start) return null;
            if (Read(second, around, Lean.Ahead, start) is not { } end) return null;
            (from, to) = (start, end);
        }
        else
        {
            return null;
        }

        var backwards = to < from;
        var (early, late) = backwards ? (to, from) : (from, to);
        var days = late.DayNumber - early.DayNumber;

        var title = step switch
        {
            Step.Week => Counted(days / 7, "week", days % 7),
            Step.Month => InMonths(early, late),
            _ => Many(days, "day", around),
        };

        var about = from == to
            ? $"Both are {Long(from, around)}"
            : $"From {Long(from, around)} to {Long(to, around)}{(backwards ? ", which is backwards" : string.Empty)}";

        return new Answer(title, about, step is Step.Day ? days.ToString(CultureInfo.InvariantCulture) : title) { Glyph = Glyph };

        static string InMonths(DateOnly early, DateOnly late)
        {
            var months = ((late.Year - early.Year) * 12) + late.Month - early.Month;
            if (early.AddMonths(months) > late) months--;
            return Counted(months, "month", late.DayNumber - early.AddMonths(months).DayNumber);
        }

        static string Counted(int whole, string name, int days) =>
            whole == 0 ? Many(days, "day", null)
            : days == 0 ? Many(whole, name, null)
            : $"{Many(whole, name, null)}, {Many(days, "day", null)}";
    }

    // ---- a day so far from another ----

    private static Answer? Away(string text, Surroundings around)
    {
        // in 3 weeks
        if (After(text, "in ") is { } hence)
            return Steps(hence, around) is (var ahead, "") ? Moved(null, ahead, 1, around) : null;

        // 3 weeks from today, 3 weeks ago
        if (Steps(text, around) is var (steps, rest))
        {
            if (rest is "ago" or "back") return Moved(null, steps, -1, around);
            if (rest is "from now" or "hence" or "later") return Moved(null, steps, 1, around);
            if (After(rest, "from ", "after ") is { } from)
                return Read(from, around, Lean.Ahead) is { } start ? Moved(start, steps, 1, around) : null;
            if (After(rest, "before ") is { } before)
                return Read(before, around, Lean.Ahead) is { } start ? Moved(start, steps, -1, around) : null;
            return null;
        }

        // 15 march + 45 days
        foreach (var (sign, way) in ((string, int)[])[("+", 1), (" plus ", 1), (" - ", -1), (" minus ", -1)])
        {
            var at = text.IndexOf(sign, StringComparison.Ordinal);
            if (at <= 0) continue;
            if (Steps(text[(at + sign.Length)..].Trim(), around) is not (var more, "")) continue;

            var phrase = text[..at].Trim();
            if (phrase == "now") return Moved(null, more, way, around);
            return Read(phrase, around, Lean.Ahead) is { } start ? Moved(start, more, way, around) : null;
        }

        return null;
    }

    /// <param name="from">Null for this moment, the only thing hours can be counted from.</param>
    private static Answer? Moved(DateOnly? from, List<(int Count, Step Step)> steps, int way, Surroundings around)
    {
        var clock = steps.Exists(step => step.Step is Step.Minute or Step.Hour);
        if (clock && from is not null) return null;

        if (steps.Exists(step => step.Count > Most)) return Answer.None(TooFar, "The year 9999 is the last there is");

        var start = from ?? around.Today;
        var date = start;
        foreach (var (count, step) in steps)
        {
            date = step switch
            {
                Step.Day => date.AddDays(way * count),
                Step.Week => date.AddDays(way * count * 7),
                Step.Month => date.AddMonths(way * count),
                Step.Year => date.AddYears(way * count),
                _ => date,
            };
        }

        if (!clock)
        {
            var days = Math.Abs(date.DayNumber - start.DayNumber);
            var where = date < start ? "before" : "after";
            var about = $"{Many(days, "day", around)} {where} {Long(start, around)}";
            return new Answer(Long(date, around), about, Long(date, around)) { Glyph = Glyph };
        }

        // Hours are real ones: across a change of the clocks, three hours is three hours.
        var minutes = steps.Sum(step => step.Step switch { Step.Hour => step.Count * 60L, Step.Minute => step.Count, _ => 0 });
        var local = date.ToDateTime(TimeOnly.FromDateTime(around.Now.DateTime));
        var moment = new DateTimeOffset(local, around.Here.GetUtcOffset(local)).AddMinutes(way * minutes);
        var then = TimeZoneInfo.ConvertTime(moment, around.Here).DateTime;

        var time = Clock(then, around);
        var day = DateOnly.FromDateTime(then);
        return new Answer(
            day == around.Today ? time : $"{time}, {Long(day, around)}",
            $"It is {Clock(around.Now.DateTime, around)} now",
            day == around.Today ? time : $"{time}, {Long(day, around)}") { Glyph = Glyph };
    }

    /// <summary>"3 weeks and 2 days from today" is the steps and "from today".</summary>
    private static (List<(int Count, Step Step)> Steps, string After)? Steps(string text, Surroundings around)
    {
        var steps = new List<(int, Step)>();
        var at = 0;

        while (at < text.Length && steps.Count < 6)
        {
            var i = at;
            if (steps.Count > 0 && After(text[i..], "and ") is not null) i += 4;

            int count;
            if (After(text[i..], "a ") is not null) (count, i) = (1, i + 2);
            else if (After(text[i..], "an ") is not null) (count, i) = (1, i + 3);
            else if (!around.Numbers.TryRead(text, ref i, out var number)) break;
            else if (number.ToWhole() is { } whole) count = whole;
            else if ((number - number.Floor()).IsZero) count = int.MaxValue;
            else return null;

            while (i < text.Length && text[i] == ' ') i++;

            var end = i;
            while (end < text.Length && char.IsAsciiLetter(text[end])) end++;

            var name = text[i..end];
            var fortnight = name is "fortnight" or "fortnights";
            if (fortnight) name = "week";
            if (StepNamed(name) is not { } step) return null;

            steps.Add((fortnight && count < int.MaxValue / 2 ? count * 2 : count, step));
            at = end;
            while (at < text.Length && text[at] is ' ' or ',') at++;
        }

        return steps.Count == 0 ? null : (steps, text[at..]);
    }

    private static Step? StepNamed(string name) => name switch
    {
        "minute" or "minutes" or "min" or "mins" => Step.Minute,
        "hour" or "hours" or "hr" or "hrs" => Step.Hour,
        "day" or "days" => Step.Day,
        "week" or "weeks" => Step.Week,
        "month" or "months" => Step.Month,
        "year" or "years" => Step.Year,
        _ => null,
    };

    // ---- reading a date ----

    /// <summary>Null when it is not a date, which 31 february is not.</summary>
    /// <param name="onOrAfter">For the second of two dates, which comes after the first.</param>
    internal static DateOnly? Read(string phrase, Surroundings around, Lean lean, DateOnly? onOrAfter = null)
    {
        var today = onOrAfter ?? around.Today;
        phrase = phrase.Trim();

        switch (phrase)
        {
            case "today" or "now":
                return around.Today;
            case "tomorrow":
                return around.Today.AddDays(1);
            case "yesterday":
                return around.Today.AddDays(-1);
        }

        if (Named(Weekdays, phrase) is { } weekday)
        {
            // The one coming, or the one gone, and never today: that would be called today.
            var ahead = ((weekday - (int)today.DayOfWeek + 6) % 7) + 1;
            return today.AddDays(lean is Lean.Ahead ? ahead : ahead == 7 ? -7 : ahead - 7);
        }

        return (InFigures(phrase, around.Culture) ?? InWords(phrase)) is var (year, month, day)
            ? Settle(year, month, day, today, lean)
            : null;
    }

    private static DateOnly? Settle(int? given, int month, int day, DateOnly today, Lean lean)
    {
        if (month is < 1 or > 12 || day is < 1 or > 31) return null;
        if (given is { } year) return year is >= 1 and <= 9999 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;

        // As many as eight years, for 29 February across 2100.
        var way = lean is Lean.Ahead ? 1 : -1;
        for (var i = 0; i <= 8; i++)
        {
            var candidate = today.Year + (i * way);
            if (candidate is < 1 or > 9999 || day > DateTime.DaysInMonth(candidate, month)) continue;

            var date = new DateOnly(candidate, month, day);
            if (lean is Lean.Ahead ? date >= today : date <= today) return date;
        }

        return null;
    }

    /// <summary>2027-03-15, 15/3/2027 and 15/3, in the region's order.</summary>
    private static (int? Year, int Month, int Day)? InFigures(string phrase, CultureInfo culture)
    {
        var parts = phrase.Split('/', '-', '.');
        if (parts.Length is < 2 or > 3 || !parts.All(part => part.Length is >= 1 and <= 4 && part.All(char.IsAsciiDigit))) return null;

        var numbers = parts.Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        if (parts.Length == 3 && parts[0].Length == 4) return (numbers[0], numbers[1], numbers[2]);
        if (parts[0].Length > 2 || parts[1].Length > 2) return null;

        int? year = parts.Length < 3 ? null
            : parts[2].Length == 4 ? numbers[2]
            : parts[2].Length == 2 ? 2000 + numbers[2]
            : -1;

        var pattern = culture.DateTimeFormat.ShortDatePattern;
        var monthFirst = pattern.IndexOf('M', StringComparison.Ordinal) < pattern.IndexOf('d', StringComparison.Ordinal);

        // There is no fifteenth month, so 15/3 can only be one thing anywhere.
        if (monthFirst ? numbers[0] > 12 : numbers[1] > 12) monthFirst = !monthFirst;
        return monthFirst ? (year, numbers[0], numbers[1]) : (year, numbers[1], numbers[0]);
    }

    /// <summary>15 march, 15th of march 2027, march 15, 2027.</summary>
    private static (int? Year, int Month, int Day)? InWords(string phrase)
    {
        var words = phrase.Replace(',', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word is not ("the" or "of")).ToArray();
        if (words.Length is < 2 or > 3) return null;

        int? year = null;
        if (words.Length == 3)
        {
            if (words[2].Length != 4 || !int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out var given)) return null;
            year = given;
        }

        if (Named(Months, words[1]) is { } second && Day(words[0]) is { } before) return (year, second + 1, before);
        if (Named(Months, words[0]) is { } first && Day(words[1]) is { } after) return (year, first + 1, after);
        return null;

        static int? Day(string word)
        {
            if (word.Length > 2 && word[^2..] is "st" or "nd" or "rd" or "th") word = word[..^2];
            return word.Length <= 2 && int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var day) ? day : null;
        }
    }

    /// <summary>In full or cut to three letters. "sept" as well, which is how people cut that one.</summary>
    private static int? Named(string[] names, string word)
    {
        word = word.TrimEnd('.');
        if (word == "sept") word = "sep";
        if (word.Length < 3) return null;

        var at = Array.FindIndex(names, name => name == word || (word.Length == 3 && name.StartsWith(word, StringComparison.Ordinal)));
        return at < 0 ? null : at;
    }

    // ---- writing ----

    private const string Glyph = "\uE787";

    internal static string Long(DateOnly date, Surroundings around) => date.ToString("D", around.Dates);

    /// <summary>Without the name of the day.</summary>
    internal static string Short(DateOnly date, Surroundings around)
    {
        var pattern = around.Dates.DateTimeFormat.LongDatePattern.Replace("dddd", string.Empty, StringComparison.Ordinal);
        return date.ToString(pattern.Trim(' ', ',', '.'), around.Dates);
    }

    /// <summary>With an ordinary space, where Windows puts a narrow one that few other programs expect.</summary>
    internal static string Clock(DateTime when, Surroundings around) =>
        when.ToString("t", around.Dates).Replace('\u202F', ' ');

    private static string Many(int count, string name, Surroundings? around)
    {
        var number = around is null
            ? count.ToString(CultureInfo.InvariantCulture)
            : around.Numbers.Show(Number.Of(count), 0).Text;
        return $"{number} {name}{(count == 1 ? string.Empty : "s")}";
    }

    private static string? After(string text, params ReadOnlySpan<string> starts)
    {
        foreach (var start in starts)
        {
            if (text.StartsWith(start, StringComparison.Ordinal)) return text[start.Length..];
        }

        return null;
    }

    private static (string First, string Second)? Pair(string text, string start, string between)
    {
        if (After(text, start) is not { } rest) return null;

        var at = rest.IndexOf(between, StringComparison.Ordinal);
        return at < 0 ? null : (rest[..at], rest[(at + between.Length)..]);
    }
}
