// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Palette.Answers;

/// <summary>What was worked out from something typed.</summary>
/// <param name="Title">The answer, to be read.</param>
/// <param name="About">
/// How what was typed was understood, and anything decided on the way that somebody
/// might have decided differently: which sort of gigabyte, which day, that it is rounded.
/// </param>
/// <param name="Copy">What Enter copies. Null when there is a reason instead of an answer.</param>
internal sealed record Answer(string Title, string About, string? Copy)
{
    public string Glyph { get; init; } = "\uE8EF";

    /// <summary>For something nobody should see: made when Enter is pressed, and not before.</summary>
    public Func<string>? Secret { get; init; }

    public static Answer None(string why, string about) => new(why, about, null) { Glyph = "\uE946" };
}

/// <summary>
/// Everything an answer depends on besides what was typed: where this is, and when.
/// Handed in, so that the checks can be somewhere else at another time.
/// </summary>
internal sealed class Surroundings
{
    public Surroundings(CultureInfo culture, DateTimeOffset now, TimeZoneInfo here)
    {
        Culture = culture;
        Numbers = new NumberStyle(culture);
        Here = here;
        Now = TimeZoneInfo.ConvertTime(now, here);

        // Dates are typed in the everyday calendar, so they are answered in it, also
        // where Windows would write the year 2569.
        Dates = culture.DateTimeFormat.Calendar is GregorianCalendar ? culture : CultureInfo.InvariantCulture;
    }

    public static Surroundings Present() =>
        new(CultureInfo.CurrentCulture, DateTimeOffset.UtcNow, TimeZoneInfo.Local);

    public CultureInfo Culture { get; }

    public CultureInfo Dates { get; }

    public NumberStyle Numbers { get; }

    public DateTimeOffset Now { get; }

    public TimeZoneInfo Here { get; }

    public DateOnly Today => DateOnly.FromDateTime(Now.DateTime);
}
