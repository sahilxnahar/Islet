// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Frozen;
using System.Globalization;

namespace Islet.Modules.Palette.Answers;

/// <summary>
/// The time somewhere else: 5pm london in india, 9:30 am to new york, time in tokyo.
///
/// The rules are the ones Windows has, so whether London is an hour ahead depends on the
/// day being asked about. Only the names are here, and only those Windows does not know.
/// </summary>
internal static class Zones
{
    private const string Glyph = "\uE823";

    /// <summary>
    /// What people call the places, by the name Windows has for the zone. Most big cities
    /// are not here: Windows knows Europe/Paris and Asia/Tokyo for itself.
    /// </summary>
    private static readonly FrozenDictionary<string, string> Called = Table();

    /// <summary>Asked for by name, and with no single answer.</summary>
    private static readonly string[] Several =
        ["us", "usa", "america", "united states", "canada", "australia", "russia", "brazil", "mexico", "indonesia"];

    private static readonly string[] Regions =
        ["Europe", "America", "Asia", "Africa", "Australia", "Pacific", "Atlantic", "Indian"];

    private sealed record Place(string Name, TimeZoneInfo Zone);

    /// <summary>More than one zone goes by this name.</summary>
    private sealed class SeveralZonesException(string name) : Exception
    {
        public string Name { get; } = name;
    }

    /// <param name="text">Lower case, trimmed, with single spaces.</param>
    public static Answer? For(string text, Surroundings around)
    {
        text = text.TrimEnd('?', ' ');
        try
        {
            return Now(text, around) ?? Then(text, around);
        }
        catch (SeveralZonesException several)
        {
            return Answer.None("There is more than one time zone there", $"Name a city in {several.Name} instead");
        }
    }

    // ---- the time now ----

    private static Answer? Now(string text, Surroundings around)
    {
        foreach (var asked in (string[])["time in ", "now in ", "time now in ", "the time in ", "current time in ", "what time is it in "])
        {
            if (!text.StartsWith(asked, StringComparison.Ordinal)) continue;

            var name = text[asked.Length..];
            if (name.EndsWith(" now", StringComparison.Ordinal)) name = name[..^4];
            if (Find(name, around) is not { } place) return null;

            var there = TimeZoneInfo.ConvertTime(around.Now, place.Zone);
            return Say(there, place, around.Now, new Place("here", around.Here), null, around);
        }

        return null;
    }

    // ---- a time then ----

    private static Answer? Then(string text, Surroundings around)
    {
        var at = 0;
        if (Time(text, ref at) is not { } time) return null;

        var rest = text[at..].Trim();
        if (rest.Length == 0) return null;

        DateOnly? date = null;
        var on = rest.LastIndexOf(" on ", StringComparison.Ordinal);
        if (on > 0)
        {
            date = Dates.Read(rest[(on + 4)..], around, Dates.Lean.Ahead);
            if (date is null) return null;
            rest = rest[..on];
        }

        var here = new Place("here", around.Here);

        // Every " in " and " to " is tried, because "5pm in london in india" has two.
        for (var i = 0; i < rest.Length; i++)
        {
            var starts = i == 0;
            if (!starts && rest[i] != ' ') continue;

            var word = rest[(starts ? 0 : i + 1)..];
            if (!word.StartsWith("in ", StringComparison.Ordinal) && !word.StartsWith("to ", StringComparison.Ordinal)) continue;

            var left = starts ? string.Empty : rest[..i];
            if (left.StartsWith("in ", StringComparison.Ordinal)) left = left[3..];

            var from = Dated(left, here, around);
            if (from is null || Dated(word[3..], null, around) is not { } to) continue;

            return Answered(time, date ?? from.Value.Date ?? to.Date, from.Value.Place, to.Place, starts, around);
        }

        return Dated(rest, null, around) is var (place, day) && place != here
            ? Answered(time, date ?? day, place, here, false, around)
            : null;
    }

    private static Answer Answered(
        TimeOnly time, DateOnly? date, Place from, Place to, bool eitherWay, Surroundings around)
    {
        var day = date ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(around.Now, from.Zone).DateTime);
        var local = day.ToDateTime(time);

        if (from.Zone.IsInvalidTime(local))
        {
            return Answer.None(
                "There is no such time that day",
                $"The clocks go forward {In(from)} on {Dates.Long(day, around)}, and skip {Dates.Clock(local, around)}");
        }

        var about = from.Zone.IsAmbiguousTime(local) ? "It comes twice that night, and this is the second" : null;

        // 5pm in london, with nothing else said, might have been meant the other way round.
        if (eitherWay && about is null)
        {
            var other = TimeZoneInfo.ConvertTime(At(local, to.Zone), from.Zone);
            about = $"The other way, {Dates.Clock(local, around)} {In(to)} is {Dates.Clock(other.DateTime, around)} here";
        }

        var when = At(local, from.Zone);
        return Say(TimeZoneInfo.ConvertTime(when, to.Zone), to, when, from, about, around);

        // GetUtcOffset, unlike a conversion, takes a time that does not exist as it comes.
        static DateTimeOffset At(DateTime local, TimeZoneInfo zone) => new(local, zone.GetUtcOffset(local));
    }

    private static Answer Say(
        DateTimeOffset answer, Place to, DateTimeOffset asked, Place from, string? also, Surroundings around)
    {
        var clock = Dates.Clock(answer.DateTime, around);
        var days = DateOnly.FromDateTime(answer.DateTime).DayNumber - DateOnly.FromDateTime(asked.DateTime).DayNumber;
        var title = clock + days switch
        {
            0 => string.Empty,
            1 => " the next day",
            -1 => " the day before",
            _ => ", " + Dates.Long(DateOnly.FromDateTime(answer.DateTime), around),
        };

        // Short, because the row is one line and what is said after this matters more. The
        // day is left out when it is the one everybody would assume.
        var day = DateOnly.FromDateTime(asked.DateTime);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(around.Now, from.Zone).DateTime);
        var about = $"{Dates.Clock(asked.DateTime, around)} {In(from)} (UTC{Offset(asked)})" +
                    $"{(day == today ? string.Empty : " on " + Dates.Short(day, around))}, {In(to)} (UTC{Offset(answer)})";
        return new Answer(title, also is null ? about : $"{about}. {also}", clock) { Glyph = Glyph };

        static string Offset(DateTimeOffset when)
        {
            var (sign, size) = when.Offset < TimeSpan.Zero ? ("−", when.Offset.Negate()) : ("+", when.Offset);
            return sign + size.Hours.ToString(CultureInfo.InvariantCulture)
                        + (size.Minutes == 0 ? string.Empty : ":" + size.Minutes.ToString("00", CultureInfo.InvariantCulture));
        }
    }

    private static string In(Place place) => place.Name == "here" ? "here" : "in " + place.Name;

    // ---- reading ----

    /// <summary>5pm, 5:30 pm, 5.30pm, 17:00, noon. Not a 5 by itself, which is only a number.</summary>
    private static TimeOnly? Time(string text, ref int at)
    {
        foreach (var (word, named) in ((string, int)[])[("noon", 12), ("midday", 12), ("midnight", 0)])
        {
            if (!text.StartsWith(word + " ", StringComparison.Ordinal)) continue;
            at = word.Length;
            return new TimeOnly(named, 0);
        }

        var i = 0;
        if (Two(text, ref i) is not { } hour) return null;

        var minute = 0;
        var mark = i < text.Length ? text[i] : ' ';
        if (mark is ':' or '.')
        {
            var from = ++i;
            if (Two(text, ref i) is not { } read || i - from != 2) return null;
            minute = read;
        }

        var half = i;
        while (half < text.Length && text[half] == ' ') half++;

        var after = text[half..];
        var length = after.StartsWith("a.m.", StringComparison.Ordinal) || after.StartsWith("p.m.", StringComparison.Ordinal) ? 4 : 2;
        if (after.Length >= length && after[0] is 'a' or 'p' && (length == 4 || after[1] == 'm')
            && (after.Length == length || after[length] == ' '))
        {
            if (hour is < 1 or > 12 || minute > 59) return null;
            at = half + length;
            return new TimeOnly((hour % 12) + (after[0] == 'p' ? 12 : 0), minute);
        }

        if (mark != ':' || hour > 23 || minute > 59) return null;

        at = i;
        return new TimeOnly(hour, minute);

        static int? Two(string text, ref int i)
        {
            var from = i;
            while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
            return i - from is 1 or 2 ? int.Parse(text.AsSpan(from, i - from), CultureInfo.InvariantCulture) : null;
        }
    }

    /// <summary>A place with a date before or after it: "15 july london", "london tomorrow".</summary>
    /// <param name="unnamed">Where it is when there is no name at all.</param>
    private static (Place Place, DateOnly? Date)? Dated(string text, Place? unnamed, Surroundings around)
    {
        if (text.Length == 0) return unnamed is null ? null : (unnamed, null);
        if (Find(text, around) is { } whole) return (whole, null);
        if (unnamed is not null && Dates.Read(text, around, Dates.Lean.Ahead) is { } only) return (unnamed, only);

        for (var at = text.IndexOf(' ', StringComparison.Ordinal); at > 0; at = text.IndexOf(' ', at + 1))
        {
            var (first, second) = (text[..at], text[(at + 1)..]);

            if (Dates.Read(first, around, Dates.Lean.Ahead) is { } before && Find(second, around) is { } after) return (after, before);
            if (Dates.Read(second, around, Dates.Lean.Ahead) is { } later && Find(first, around) is { } place) return (place, later);
        }

        return null;
    }

    private static Place? Find(string name, Surroundings around)
    {
        name = name.Trim();
        if (name is "here" or "my time" or "local" or "local time") return new Place("here", around.Here);
        if (name.EndsWith(" time", StringComparison.Ordinal)) name = name[..^5];
        if (name.StartsWith("the ", StringComparison.Ordinal)) name = name[4..];
        if (name.Length is < 2 or > 30 || !name.All(c => char.IsLetter(c) || c is ' ' or '-' or '.' or '\'')) return null;

        if (Array.IndexOf(Several, name) >= 0) throw new SeveralZonesException(Written(name));

        if (!Called.TryGetValue(name, out var id))
        {
            // Asia/Kathmandu, America/Sao_Paulo: how Windows files the cities it knows.
            var city = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name).Replace(' ', '_');
            id = Regions.Select(region => TimeZoneInfo.TryConvertIanaIdToWindowsId($"{region}/{city}", out var found) ? found : null)
                .FirstOrDefault(found => found is not null);
        }

        return id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? new Place(Written(name), zone) : null;
    }

    /// <summary>IST and NYC in capitals, London and New York with one each.</summary>
    private static string Written(string name) =>
        name.Length <= 4 && (name is "uk" or "usa" or "us" or "uae" or "nyc" or "la" or "sf" || !name.Any(c => c is 'a' or 'e' or 'i' or 'o' or 'u')
                             || name is "ist" or "est" or "edt" or "et" or "utc" or "cet" or "cest" or "eet" or "eest" or "aest" or "aedt" or "awst")
            ? name.ToUpperInvariant()
            : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name);

    internal static IEnumerable<string> IdsForChecks => Called.Values.Distinct();

    private static FrozenDictionary<string, string> Table()
    {
        (string Id, string Names)[] zones =
        [
            ("UTC", "utc,gmt,zulu"),
            ("India Standard Time", "india,ist,delhi,new delhi,mumbai,bombay,bangalore,bengaluru,chennai,madras,hyderabad,pune,calcutta,ahmedabad,jaipur,goa,kochi,lucknow,surat"),
            ("GMT Standard Time", "uk,united kingdom,britain,great britain,england,scotland,wales,northern ireland,ireland,bst,edinburgh,manchester,birmingham,glasgow,portugal"),
            ("W. Europe Standard Time", "cet,cest,germany,munich,frankfurt,hamburg,cologne,netherlands,holland,the hague,austria,switzerland,geneva,italy,milan,florence,venice,sweden,norway"),
            ("Romance Standard Time", "france,lyon,nice,spain,barcelona,belgium,denmark"),
            ("Central Europe Standard Time", "czech republic,czechia,hungary"),
            ("Central European Standard Time", "poland,krakow,croatia"),
            ("GTB Standard Time", "greece,romania"),
            ("FLE Standard Time", "eet,eest,finland,ukraine,bulgaria"),
            ("Turkey Standard Time", "turkey,ankara"),
            ("Israel Standard Time", "israel,tel aviv"),
            ("Russian Standard Time", "msk,saint petersburg,st petersburg"),
            ("Egypt Standard Time", "egypt"),
            ("South Africa Standard Time", "south africa,cape town,durban,pretoria"),
            ("W. Central Africa Standard Time", "nigeria,abuja"),
            ("E. Africa Standard Time", "kenya,ethiopia,tanzania,uganda"),
            ("Arabian Standard Time", "uae,emirates,gst,abu dhabi,sharjah,oman"),
            ("Arab Standard Time", "saudi arabia,jeddah,mecca,medina,doha"),
            ("Iran Standard Time", "iran"),
            ("Pakistan Standard Time", "pakistan,pkt,islamabad,lahore"),
            ("Bangladesh Standard Time", "bangladesh"),
            ("Nepal Standard Time", "nepal"),
            ("Sri Lanka Standard Time", "sri lanka"),
            ("Myanmar Standard Time", "myanmar,burma"),
            ("SE Asia Standard Time", "thailand,vietnam,hanoi"),
            ("Singapore Standard Time", "sgt,malaysia,philippines,bali"),
            ("China Standard Time", "china,beijing,shenzhen,guangzhou,hkt"),
            ("Taipei Standard Time", "taiwan"),
            ("Tokyo Standard Time", "jst,japan,osaka,kyoto"),
            ("Korea Standard Time", "kst,korea,south korea"),
            ("W. Australia Standard Time", "awst"),
            ("AUS Eastern Standard Time", "aest,aedt,canberra"),
            ("New Zealand Standard Time", "new zealand,nzst,nzdt,wellington"),
            ("Hawaiian Standard Time", "hawaii,hst"),
            ("Alaskan Standard Time", "alaska"),
            ("Pacific Standard Time", "pst,pdt,pt,pacific,california,la,sf,san francisco,san diego,san jose,seattle,portland,las vegas"),
            ("Mountain Standard Time", "mst,mdt,mt,mountain,colorado,salt lake city,calgary"),
            ("US Mountain Standard Time", "arizona"),
            ("Central Standard Time", "cst,cdt,ct,central,texas,dallas,houston,austin,minneapolis,new orleans"),
            ("Eastern Standard Time", "est,edt,et,eastern,ny,nyc,washington,washington dc,boston,miami,atlanta,philadelphia,florida,ottawa"),
            ("E. South America Standard Time", "brasilia,rio,rio de janeiro"),
            ("Argentina Standard Time", "argentina"),
            ("SA Pacific Standard Time", "colombia,peru"),
        ];

        return zones
            .SelectMany(zone => zone.Names.Split(',').Select(name => KeyValuePair.Create(name, zone.Id)))
            .ToFrozenDictionary(StringComparer.Ordinal);
    }
}
