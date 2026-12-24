// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Islet.Modules.Timers;

/// <summary>Times of day and dates as people type them. Null for anything unclear, never a guess.</summary>
internal static partial class Typed
{
    /// <summary>"9:30", "9.30 pm", "21:30", "2130", "5pm", "noon", "midnight". A bare "9" is nine in the morning.</summary>
    internal static TimeOnly? Time(string? typed)
    {
        var text = (typed ?? "").Trim().ToLowerInvariant();
        if (text is "noon" or "midday") return new TimeOnly(12, 0);
        if (text is "midnight") return new TimeOnly(0, 0);
        if (text.Length is 0 or > 20 || TimeShape().Match(text) is not { Success: true } match) return null;

        var hour = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var minute = match.Groups[2].Success ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 0;

        if (match.Groups[3].Success)
        {
            if (hour is < 1 or > 12) return null;
            hour = hour % 12 + (match.Groups[3].Value[0] == 'p' ? 12 : 0);
        }

        return hour > 23 || minute > 59 ? null : new TimeOnly(hour, minute);
    }

    /// <summary>"today", "tomorrow", "Friday", "31 December", "31/12", or a full date the way this computer writes them.</summary>
    internal static DateOnly? Date(string? typed, DateOnly today, CultureInfo culture)
    {
        var text = Ordinal().Replace((typed ?? "").Trim().ToLower(culture), "$1");
        if (text.Length is 0 or > 40) return null;
        if (text is "today") return today;
        if (text is "tomorrow") return today.AddDays(1);

        // The next one. Today's own name means a week from today: today has a word already.
        for (var ahead = 1; ahead <= 7; ahead++)
        {
            var day = today.AddDays(ahead);
            if (Names(day.DayOfWeek).Contains(text)) return day;
        }

        if (WithoutYear().IsMatch(text))
        {
            // The year goes on with the same mark: "31/12" is "31/12/2026".
            var mark = char.IsAsciiDigit(text[0]) && char.IsAsciiDigit(text[^1]) ? text.First(c => !char.IsAsciiDigit(c)) : ' ';

            // The next time that date comes round, the 29th of February included.
            for (var year = today.Year; year <= today.Year + 8; year++)
            {
                if (Full($"{text}{mark}{year}") is { } inYear && inYear >= today) return inYear;
            }

            return null;
        }

        return Full(text);

        IEnumerable<string> Names(DayOfWeek day) =>
        [
            culture.DateTimeFormat.GetDayName(day).ToLower(culture),
            culture.DateTimeFormat.GetAbbreviatedDayName(day).ToLower(culture),
            CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(day).ToLowerInvariant(),
            CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName(day).ToLowerInvariant(),
        ];

        DateOnly? Full(string whole) =>
            // A time on its own, and a month and a year, are also "dates" to .NET.
            HasDay().IsMatch(whole) && DateOnly.TryParse(whole, culture, DateTimeStyles.AllowWhiteSpaces, out var date) ? date : null;
    }

    [GeneratedRegex(@"^(\d{1,2})(?:[:. ]?(\d{2}))?\s*(am|pm|a\.m\.|p\.m\.|a|p)?$", RegexOptions.CultureInvariant)]
    private static partial Regex TimeShape();

    [GeneratedRegex(@"(\d)(?:st|nd|rd|th)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Ordinal();

    /// <summary>A day and a month with no year: "31 dec", "december 31", "31/12".</summary>
    [GeneratedRegex(@"^(?:\d{1,2}\s+\p{L}+\.?|\p{L}+\.?\s+\d{1,2}|\d{1,2}[/.\-]\d{1,2})$", RegexOptions.CultureInvariant)]
    private static partial Regex WithoutYear();

    [GeneratedRegex(@"\d{1,4}\D+\d{1,2}\D+\d{1,4}|\d{1,2}\s+\p{L}+\.?,?\s+\d{4}|\p{L}+\.?\s+\d{1,2},?\s+\d{4}", RegexOptions.CultureInvariant)]
    private static partial Regex HasDay();
}
