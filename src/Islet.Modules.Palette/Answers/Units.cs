// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Palette.Answers;

/// <summary>
/// Conversions: 5 ft 7 in in cm, 72 f to c, 10 gb in mb, how many days in 3 weeks.
///
/// Both ends have to be units of the same sort of thing, so "5 min" of anything else
/// stays the search it was.
/// </summary>
internal static class Units
{
    private const int Places = 4;

    /// <summary>Longest unit name in words: "us fluid ounces", "square nautical mile".</summary>
    private const int LongestName = 3;

    private enum Sort
    {
        Length, Weight, Temperature, Volume, Area, Speed, Data, Time,
    }

    /// <param name="Size">How many of the sort's own unit one of these is.</param>
    /// <param name="Offset">Added after multiplying. Only temperatures have one.</param>
    private sealed record Unit(Sort Sort, string Sign, Number Size, Number Offset)
    {
        /// <summary>A thing worth saying, where the name means more than one thing.</summary>
        public string? Meaning { get; init; }

        /// <summary>For 5 ft 7 in and 3 h 20 min: what goes under this one, and how many.</summary>
        public (string Sign, int Count)? Under { get; init; }

        /// <summary>For data: the same name counted in 1024s, as Windows does.</summary>
        public Number? Binary { get; init; }
    }

    /// <summary>One name can be several units: "m" is a metre or a minute, "oz" is weighed or poured.</summary>
    private static readonly Dictionary<string, List<Unit>> Named = Build();

    private static readonly string[] Connectors = ["in", "to", "into", "as", "=", "->", "→"];

    /// <param name="text">Lower case, trimmed, with single spaces.</param>
    public static Answer? For(string text, NumberStyle style)
    {
        text = text.TrimEnd('?', ' ');
        if (text.StartsWith("convert ", StringComparison.Ordinal)) text = text["convert ".Length..];
        if (HowMany(text) is { } turned) text = turned;

        var at = 0;
        var amounts = Amounts(text, ref at, style);
        if (amounts.Count == 0) return null;

        Skip(text, ref at);
        var joined = Array.Find(Connectors, word => StartsWord(text, at, word));

        // Nothing between the two, except where the inches took the word: "5 in cm".
        if (joined is null && !amounts[^1].Units.Exists(unit => unit.Sign == "in")) return null;

        at += joined?.Length ?? 0;

        if (!Named.TryGetValue(Tidy(text[at..]), out var targets)) return null;

        foreach (var target in targets)
        {
            if (Total(amounts, target.Sort) is { } total) return Convert(total.Value, total.Units, amounts, target, style);
        }

        return null;
    }

    private static Answer Convert(
        Number total, List<Unit> from, List<(Number Count, List<Unit> Units)> amounts, Unit target, NumberStyle style)
    {
        var given = string.Join(" ", from.Select((unit, i) => $"{style.Show(amounts[i].Count, 10).Text} {unit.Sign}"));

        if (target.Sort is Sort.Temperature && total.IsNegative)
            return Answer.None("Nothing is that cold", $"{given} is below absolute zero");

        var result = (total - target.Offset) / target.Size;
        var (shown, rounded) = style.Show(result, Places);

        var about = new List<string> { rounded ? given + ", rounded" : given };

        if (target.Under is { } under && !result.IsNegative && Split(result, target.Sign, under, style) is { } split)
            about.Add(split);

        foreach (var meaning in from.Append(target).Select(unit => unit.Meaning).Distinct())
        {
            if (meaning is not null) about.Add(meaning);
        }

        if (target.Sort is Sort.Data && Counting(amounts[0].Count, from, target, result, style) is { } counted)
            about.Add(counted);

        return new Answer($"{shown} {target.Sign}", string.Join(". ", about), style.Plain(result, Places));
    }

    /// <summary>
    /// A gigabyte is a thousand megabytes, which is what the name means, what the box a
    /// disk came in means, and not what Windows means. So it is said which was used, and
    /// what it would be the other way when that is different.
    /// </summary>
    private static string? Counting(Number count, List<Unit> from, Unit target, Number result, NumberStyle style)
    {
        // From bits to bytes, or among the KiB that can only mean one thing.
        if (from[0].Binary is null && target.Binary is null) return null;

        var binary = count * (from[0].Binary ?? from[0].Size) / (target.Binary ?? target.Size);
        if (from.Count > 1 || (binary - result).IsZero) return "KB, MB and GB counted in 1000s";
        return $"Counted in 1000s. Windows counts in 1024s: {style.Show(binary, Places).Text} {target.Sign}";
    }

    /// <summary>5.5774 ft is 5 ft 6.93 in. Null when there is nothing over to say it about.</summary>
    private static string? Split(Number result, string sign, (string Sign, int Count) under, NumberStyle style)
    {
        var whole = result.Floor();
        var over = (result - whole) * Number.Of(under.Count);
        if (over.IsZero || whole.IsZero) return null;

        // 5.99999 ft is not 5 ft 12 in.
        var text = style.Show(over, 2).Text;
        return text == under.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            ? null
            : $"{style.Show(whole, 0).Text} {sign} {text} {under.Sign}";
    }

    // ---- reading ----

    /// <summary>"how many days in 3 weeks" is "3 weeks in days".</summary>
    private static string? HowMany(string text)
    {
        const string Asked = "how many ";
        if (!text.StartsWith(Asked, StringComparison.Ordinal)) return null;

        foreach (var join in (string[])[" in ", " are ", " is "])
        {
            var at = text.IndexOf(join, Asked.Length, StringComparison.Ordinal);
            if (at < 0) continue;

            var amount = text[(at + join.Length)..];
            var unit = text[Asked.Length..at];
            if (unit.EndsWith(" are", StringComparison.Ordinal)) unit = unit[..^4];
            if (amount.StartsWith("a ", StringComparison.Ordinal)) amount = "1 " + amount[2..];
            else if (amount.StartsWith("an ", StringComparison.Ordinal)) amount = "1 " + amount[3..];
            return $"{amount} to {unit}";
        }

        return null;
    }

    private static List<(Number Count, List<Unit> Units)> Amounts(string text, ref int at, NumberStyle style)
    {
        var amounts = new List<(Number, List<Unit>)>();

        while (amounts.Count < 3)
        {
            var i = at;
            Skip(text, ref i);

            // Only the first can be below zero, and only a temperature means it.
            var negative = amounts.Count == 0 && i < text.Length && text[i] is '-' or '\u2212';
            if (negative) i++;

            if (Count(text, ref i, style) is not { } count) break;
            Skip(text, ref i);

            if (UnitAt(text, ref i) is not { } units) break;

            amounts.Add((negative ? -count : count, units));
            at = i;
        }

        return amounts;
    }

    /// <summary>12, 1.5, 1/2 and 5 1/2.</summary>
    private static Number? Count(string text, ref int at, NumberStyle style)
    {
        if (!style.TryRead(text, ref at, out var number)) return null;

        var i = at;
        if (Over(ref i) is { } divided)
        {
            at = i;
            return number / divided;
        }

        Skip(text, ref i);
        if (i > at && style.TryRead(text, ref i, out var top) && Over(ref i) is { } bottom)
        {
            at = i;
            return number + (top / bottom);
        }

        return number;

        Number? Over(ref int i)
        {
            if (i >= text.Length || text[i] != '/') return null;

            var next = i + 1;
            if (!style.TryRead(text, ref next, out var under) || under.IsZero) return null;

            i = next;
            return under;
        }
    }

    /// <summary>The longest name that starts here, a word at a time.</summary>
    private static List<Unit>? UnitAt(string text, ref int at)
    {
        List<Unit>? found = null;
        var end = at;
        var i = at;

        for (var words = 0; words < LongestName && i < text.Length; words++)
        {
            if (words > 0)
            {
                if (text[i] != ' ') break;
                i++;
            }

            var from = i;
            while (i < text.Length && IsNamePart(text, i, from)) i++;

            // Five feet and five inches have signs of their own, which stand alone.
            if (i == from && i < text.Length && text[i] is '\'' or '"' or '\u2032' or '\u2033' or '\u2019' or '\u201D') i++;
            if (i == from) break;

            if (Named.TryGetValue(Tidy(text[at..i]), out var units))
            {
                found = units;
                end = i;
            }
        }

        if (found is not null) at = end;
        return found;

        // m2 and km/h are one name each, 5ft7in is two.
        static bool IsNamePart(string text, int i, int from) =>
            char.IsLetter(text[i]) || text[i] is '°' or 'µ' or '²' or '³'
            || (i > from && text[i] is '/' or '^' && i + 1 < text.Length && (char.IsLetter(text[i + 1]) || text[i] == '^'))
            || (i > from && text[i] is '2' or '3' && (i + 1 == text.Length || text[i + 1] == ' '));
    }

    private static string Tidy(string name) =>
        name.Trim().Replace("²", "2", StringComparison.Ordinal).Replace("³", "3", StringComparison.Ordinal)
            .Replace("^", string.Empty, StringComparison.Ordinal).Replace("°", string.Empty, StringComparison.Ordinal)
            .Replace('\u03BC', 'µ').TrimEnd('.');

    /// <summary>
    /// In the sort's own unit. Null when they are not all of that sort, or when they do
    /// not go down in size the way 5 ft 7 in does and 5 in 7 ft does not.
    /// </summary>
    private static (Number Value, List<Unit> Units)? Total(List<(Number Count, List<Unit> Units)> amounts, Sort sort)
    {
        if (sort is Sort.Temperature && amounts.Count > 1) return null;

        var total = Number.Zero;
        var used = new List<Unit>();

        foreach (var (count, units) in amounts)
        {
            if (units.Find(unit => unit.Sort == sort) is not { } unit) return null;
            if (count.IsNegative && sort is not Sort.Temperature) return null;
            if (used.Count > 0 && !(unit.Size - used[^1].Size).IsNegative) return null;

            total += (count * unit.Size) + unit.Offset;
            used.Add(unit);
        }

        return (total, used);
    }

    private static void Skip(string text, ref int at)
    {
        while (at < text.Length && text[at] == ' ') at++;
    }

    private static bool StartsWord(string text, int at, string word) =>
        string.CompareOrdinal(text, at, word, 0, word.Length) == 0
        && at + word.Length < text.Length && (text[at + word.Length] == ' ' || !char.IsLetter(word[0]));

    // ---- the units ----

    private static Dictionary<string, List<Unit>> Build()
    {
        var named = new Dictionary<string, List<Unit>>(StringComparer.Ordinal);

        // Metres. The inch has been 2.54 cm exactly since 1959.
        Add(Sort.Length, "nm", "0.000000001", "nm nanometre nanometres nanometer nanometers");
        Add(Sort.Length, "µm", "0.000001", "µm um micron microns micrometre micrometres micrometer micrometers");
        Add(Sort.Length, "mm", "0.001", "mm millimetre millimetres millimeter millimeters");
        Add(Sort.Length, "cm", "0.01", "cm cms centimetre centimetres centimeter centimeters");
        Add(Sort.Length, "m", "1", "m metre metres meter meters");
        Add(Sort.Length, "km", "1000", "km kms kilometre kilometres kilometer kilometers");
        Add(Sort.Length, "in", "0.0254", "in inch inches \" \u2033 \u201D");
        Add(Sort.Length, "ft", "0.3048", "ft foot feet ' \u2032 \u2019", under: ("in", 12));
        Add(Sort.Length, "yd", "0.9144", "yd yds yard yards");
        Add(Sort.Length, "mi", "1609.344", "mi mile miles");
        Add(Sort.Length, "nmi", "1852", "nmi nautical_mile nautical_miles");

        // Kilograms.
        Add(Sort.Weight, "mg", "0.000001", "mg milligram milligrams");
        Add(Sort.Weight, "ct", "0.0002", "ct carat carats");
        Add(Sort.Weight, "g", "0.001", "g gm gms gram grams gramme grammes");
        Add(Sort.Weight, "kg", "1", "kg kgs kilo kilos kilogram kilograms");
        Add(Sort.Weight, "quintals", "100", "quintal quintals");
        Add(Sort.Weight, "t", "1000", "t tonne tonnes metric_ton metric_tons");
        Add(Sort.Weight, "t", "1000", "ton tons", "A ton taken as a metric tonne, 1000 kg");
        Add(Sort.Weight, "short tons", "907.18474", "short_ton short_tons us_ton us_tons");
        Add(Sort.Weight, "long tons", "1016.0469088", "long_ton long_tons uk_ton uk_tons imperial_ton imperial_tons");
        Add(Sort.Weight, "oz", "0.028349523125", "oz ounce ounces");
        Add(Sort.Weight, "lb", "0.45359237", "lb lbs pound pounds", under: ("oz", 16));
        Add(Sort.Weight, "st", "6.35029318", "st stone stones", under: ("lb", 14));
        Add(Sort.Weight, "tola", "0.0116638038", "tola tolas");

        // Kelvin.
        var ninths = Number.Of(5, 9);
        AddUnit(new Unit(Sort.Temperature, "°C", Number.One, Number.Parse("273.15")),
            "c celsius centigrade degree_c degrees_c deg_c degree_celsius degrees_celsius degrees_centigrade");
        AddUnit(new Unit(Sort.Temperature, "°F", ninths, Number.Parse("459.67") * ninths),
            "f fahrenheit degree_f degrees_f deg_f degree_fahrenheit degrees_fahrenheit");
        AddUnit(new Unit(Sort.Temperature, "K", Number.One, Number.Zero), "k kelvin kelvins");

        // Litres.
        const string American = "American measures";
        const string British = "British measures";
        Add(Sort.Volume, "ml", "0.001", "ml mls millilitre millilitres milliliter milliliters cc cm3 cubic_cm cubic_centimetre cubic_centimetres cubic_centimeter cubic_centimeters");
        Add(Sort.Volume, "cl", "0.01", "cl centilitre centilitres centiliter centiliters");
        Add(Sort.Volume, "L", "1", "l ltr ltrs litre litres liter liters");
        Add(Sort.Volume, "m³", "1000", "m3 cubic_m cubic_metre cubic_metres cubic_meter cubic_meters");
        Add(Sort.Volume, "in³", "0.016387064", "in3 cu_in cubic_in cubic_inch cubic_inches");
        Add(Sort.Volume, "ft³", "28.316846592", "ft3 cu_ft cft cubic_ft cubic_foot cubic_feet");
        Add(Sort.Volume, "tsp", "0.00492892159375", "tsp tsps teaspoon teaspoons", American);
        Add(Sort.Volume, "tbsp", "0.01478676478125", "tbsp tbsps tablespoon tablespoons", American);
        Add(Sort.Volume, "fl oz", "0.0295735295625", "fl_oz floz fluid_ounce fluid_ounces us_fl_oz us_fluid_ounces oz ounce ounces", American);
        Add(Sort.Volume, "cups", "0.2365882365", "cup cups us_cup us_cups", American);
        Add(Sort.Volume, "pt", "0.473176473", "pt pint pints us_pint us_pints", American);
        Add(Sort.Volume, "qt", "0.946352946", "qt qts quart quarts us_quart us_quarts", American);
        Add(Sort.Volume, "gal", "3.785411784", "gal gals gallon gallons us_gallon us_gallons", American);
        Add(Sort.Volume, "fl oz", "0.0284130625", "uk_fl_oz uk_fluid_ounces imperial_fluid_ounces", British);
        Add(Sort.Volume, "pt", "0.56826125", "uk_pint uk_pints imperial_pint imperial_pints", British);
        Add(Sort.Volume, "gal", "4.54609", "uk_gallon uk_gallons imperial_gallon imperial_gallons", British);

        // Square metres.
        Add(Sort.Area, "mm²", "0.000001", "mm2 sq_mm square_mm square_millimetres square_millimeters");
        Add(Sort.Area, "cm²", "0.0001", "cm2 sq_cm square_cm square_centimetres square_centimeters");
        Add(Sort.Area, "m²", "1", "m2 sqm sq_m square_m sq_metre sq_metres sq_meter sq_meters square_metre square_metres square_meter square_meters");
        Add(Sort.Area, "km²", "1000000", "km2 sq_km square_km square_kilometre square_kilometres square_kilometer square_kilometers");
        Add(Sort.Area, "in²", "0.00064516", "in2 sq_in square_in square_inch square_inches");
        Add(Sort.Area, "ft²", "0.09290304", "ft2 sqft sq_ft sq_feet square_ft square_foot square_feet");
        Add(Sort.Area, "yd²", "0.83612736", "yd2 sqyd sq_yd sq_yds sq_yard sq_yards square_yard square_yards");
        Add(Sort.Area, "mi²", "2589988.110336", "mi2 sq_mi sq_mile sq_miles square_mile square_miles");
        Add(Sort.Area, "acres", "4046.8564224", "acre acres");
        Add(Sort.Area, "ha", "10000", "ha hectare hectares");
        Add(Sort.Area, "guntha", "101.17141056", "guntha gunthas gunta guntas");

        // Metres a second.
        AddUnit(new Unit(Sort.Speed, "km/h", Number.Of(5, 18), Number.Zero),
            "km/h kmh kmph kph km/hr km_per_hour kilometres_per_hour kilometers_per_hour");
        Add(Sort.Speed, "m/s", "1", "m/s mps m/sec metres_per_second meters_per_second");
        Add(Sort.Speed, "mph", "0.44704", "mph mi/h miles_per_hour");
        Add(Sort.Speed, "ft/s", "0.3048", "ft/s fps ft/sec feet_per_second");
        AddUnit(new Unit(Sort.Speed, "knots", Number.Of(1852, 3600), Number.Zero), "kn kt kts knot knots");

        // Bytes. See Counting for why a gigabyte is not 1024 of anything.
        Add(Sort.Data, "bits", "0.125", "bit bits");
        Add(Sort.Data, "bytes", "1", "b byte bytes");
        string[] names = ["KB kb kilobyte", "MB mb megabyte", "GB gb gigabyte", "TB tb terabyte", "PB pb petabyte"];
        string[] binaries = ["KiB kib kibibyte", "MiB mib mebibyte", "GiB gib gibibyte", "TiB tib tebibyte", "PiB pib pebibyte"];
        for (var i = 0; i < names.Length; i++)
        {
            var thousands = Number.Power(Number.Of(1000), Number.Of(i + 1));
            var binary = Number.Power(Number.Of(1024), Number.Of(i + 1));
            var name = names[i].Split(' ');
            AddUnit(new Unit(Sort.Data, name[0], thousands, Number.Zero) { Binary = binary }, $"{name[1]} {name[1]}s {name[2]} {name[2]}s");
            name = binaries[i].Split(' ');
            AddUnit(new Unit(Sort.Data, name[0], binary, Number.Zero), $"{name[1]} {name[2]} {name[2]}s");
        }

        // Seconds.
        const string Year = "A year taken as 365 days, and a month as a twelfth of one";
        Add(Sort.Time, "ms", "0.001", "ms msec msecs millisecond milliseconds");
        Add(Sort.Time, "s", "1", "s sec secs second seconds");
        Add(Sort.Time, "min", "60", "min mins minute minutes m", under: ("s", 60));
        Add(Sort.Time, "h", "3600", "h hr hrs hour hours", under: ("min", 60));
        Add(Sort.Time, "days", "86400", "day days d", under: ("h", 24));
        Add(Sort.Time, "weeks", "604800", "week weeks wk wks", under: ("days", 7));
        Add(Sort.Time, "fortnights", "1209600", "fortnight fortnights");
        Add(Sort.Time, "months", "2628000", "month months", Year);
        Add(Sort.Time, "years", "31536000", "year years yr yrs", Year);

        return named;

        void Add(Sort sort, string sign, string size, string names, string? meaning = null, (string, int)? under = null) =>
            AddUnit(new Unit(sort, sign, Number.Parse(size), Number.Zero) { Meaning = meaning, Under = under }, names);

        void AddUnit(Unit unit, string names)
        {
            foreach (var name in names.Split(' '))
            {
                var key = name.Replace('_', ' ');
                if (!named.TryGetValue(key, out var units)) named[key] = units = [];
                units.Add(unit);
            }
        }
    }
}
