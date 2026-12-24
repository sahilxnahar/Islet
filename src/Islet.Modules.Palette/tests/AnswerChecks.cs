// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using Islet.Core;
using Islet.Modules.Clipboard;
using Islet.Modules.Palette.Answers;

namespace Islet.Modules.Palette.Tests;

/// <summary>
/// Sums, conversions, dates and the rest, and above all what is none of them.
///
/// It is always half past two in the afternoon of Thursday 24 December 2026 in India
/// here, and nothing goes near the real clipboard.
/// </summary>
internal static class AnswerChecks
{
    private static readonly CultureInfo America = CultureInfo.GetCultureInfo("en-US", predefinedOnly: true);
    private static readonly CultureInfo Britain = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    private static readonly CultureInfo Germany = CultureInfo.GetCultureInfo("de-DE");
    private static readonly CultureInfo France = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly CultureInfo Switzerland = CultureInfo.GetCultureInfo("de-CH");
    private static readonly CultureInfo Arabia = CultureInfo.GetCultureInfo("ar-SA");

    private static readonly List<DataObject> Copied = [];

    public static void Run(IReadOnlyList<PaletteCommand> everything)
    {
        FirstTimes();

        var real = AnswerClipboard.Place;
        AnswerClipboard.Place = Copied.Add;
        try
        {
            SumChecks();
            RegionChecks();
            UnitChecks();
            DateChecks();
            ZoneChecks();
            NotAnswerChecks(everything);
            GeneratorChecks();
            PaletteChecks();
            NonsenseChecks();
            SpeedChecks(everything);
        }
        finally
        {
            AnswerClipboard.Place = real;
        }
    }

    /// <summary>Before anything has been compiled or looked up, which happens to somebody once a session.</summary>
    private static void FirstTimes()
    {
        Checks.Section("The first of each kind");

        var worst = 0.0;
        foreach (var typed in (string[])["12*(3+4)", "5/0", "7zip", "5 ft 7 in in cm", "days until 15 march", "5pm london in india"])
        {
            var began = Stopwatch.GetTimestamp();
            Answering.CommandFor(typed, Surroundings.Present());
            var took = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            worst = Math.Max(worst, took);
            Console.WriteLine($"    {took,6:n1} ms  {typed}");
        }

        Checks.Check("none of them long enough to notice", worst < 250);
    }

    private static void SumChecks()
    {
        Checks.Section("Sums");

        (string Typed, string Answer)[] table =
        [
            ("12*(3+4)", "84"), ("12 * (3 + 4)", "84"), ("1+1", "2"), ("2+3*4", "14"), ("(2+3)*4", "20"),
            ("10-4-3", "3"), ("100/10/2", "5"), ("7-10", "-3"), ("5--3", "8"), ("-5+3", "-2"), ("3*-2", "-6"),
            ("0.1+0.2", "0.3"), (".1+.2", "0.3"), ("0.1+0.2-0.3", "0"), ("1/3*3", "1"), ("1.10*3", "3.3"),
            ("1/3", "0.3333333333"), ("2/3", "0.6666666667"), ("22/7", "3.1428571429"), ("1/8", "0.125"), ("10/4", "2.5"),
            ("1/3000", "0.0003333333333"), ("0.00001*0.00001", "1 × 10^-10"),
            ("2^10", "1,024"), ("2**10", "1,024"), ("2^3^2", "512"), ("-2^2", "-4"), ("(-2)^2", "4"), ("2^-1", "0.5"),
            ("10^-3", "0.001"), ("2^0.5", "1.4142135624"), ("16^0.5", "4"), ("27^(1/3)", "3"), ("(-2)^3", "-8"), ("(-2)^-1", "-0.5"),
            ("2^100", "1.26765060023 × 10^30"), ("2^64", "18,446,744,073,709,551,616"), ("0^0", "1"),
            ("1^999999999999", "1"), ("(-1)^999999999999", "-1"),
            ("5²", "25"), ("5³ + 1", "126"), ("5 squared", "25"), ("3 cubed", "27"), ("2 to the power of 8", "256"),
            ("sqrt(16)", "4"), ("sqrt 2", "1.4142135624"), ("√81", "9"), ("sqrt(0.25)", "0.5"), ("sqrt(2)*sqrt(2)", "2"),
            ("square root of 144", "12"), ("the square root of 144", "12"), ("cube root of 27", "3"), ("cbrt(-8)", "-2"),
            ("sqrt 16 + 9", "13"), ("sqrt(16+9)", "5"), ("2sqrt(9)", "6"), ("2(3+4)", "14"), ("(1+2)(3+4)", "21"),
            ("2*pi", "6.2831853072"), ("2pi", "6.2831853072"), ("17 mod 5", "2"), ("-1 mod 5", "4"),
            ("15% of 2400", "360"), ("15 % of 2400", "360"), ("15 percent of 2400", "360"), ("15 per cent of 2400", "360"),
            ("what is 15% of 2400", "360"), ("what's 15% of 2400?", "360"), ("how much is 15% of 2400", "360"),
            ("2400 + 18%", "2,832"), ("2400+18%", "2,832"), ("2400 plus 18%", "2,832"), ("2400 - 18%", "1,968"),
            ("2400 * 18%", "432"), ("100 + 10% + 10%", "121"), ("100 + 10% of 50", "105"), ("100 + 5*10%", "100.5"),
            ("20% off 1500", "1,200"), ("7.5% of 80", "6"), ("50%*2", "1"), ("10% of 50%", "0.05"),
            ("30 as % of 120", "25%"), ("30 is what percent of 120", "25%"), ("30 is what % of 120?", "25%"), ("1 as a percentage of 3", "33.3333333333%"),
            ("1,20,000 + 5", "120,005"), ("120,000 + 5", "120,005"), ("1,00,00,000/2", "5,000,000"), ("1,234,567.5*2", "2,469,135"),
            ("6 × 7", "42"), ("84 ÷ 2", "42"), ("10 − 4", "6"), ("3 x 4", "12"), ("3 times 4", "12"), ("84 divided by 2", "42"),
            ("6 multiplied by 7", "42"), ("9 minus 4", "5"), ("=5+3", "8"), ("5+3=", "8"), ("5+3 =", "8"), ("5 + 3 = ?", "8"),
            ("  5  +  3  ", "8"), ("12*(3+4", "84"), ("sqrt(16", "4"), ("((2+3)*2", "10"),
            ("99999999999999999999*99999999999999999999", "1 × 10^40"),
            ("123456789012345678*10", "1,234,567,890,123,456,780"),
        ];

        foreach (var (typed, answer) in table) Expect(typed, answer, America);

        Refused("5/0", "Nothing can be divided by zero");
        Refused("5/(3-3)", "Nothing can be divided by zero");
        Refused("0^-1", "Nothing can be divided by zero");
        Refused("5 mod 0", "Nothing can be divided by zero");
        Refused("0/0", "Nothing can be divided by zero");
        Refused("5 as % of 0", "Nothing can be divided by zero");
        Refused("sqrt(-4)", "A negative number has no real square root");
        Refused("(-2)^0.5", "A negative number has no real square root");
        Refused("(-2)^0.3", "That has no real answer");
        Refused("9^9^9", "That is too large to work out");
        Refused("9^9^9^9^9^9", "That is too large to work out");
        Refused("0.5^99999", "That is too small to work out");
        Refused("10^300*10^300", "That is too large to work out");

        Checks.Check("what it was taken to mean is said", Ask("12*(3+4", America)?.About == "12 × (3 + 4)", Ask("12*(3+4", America)?.About);
        Checks.Check("and that it is rounded", Ask("1/3", America)?.About == "1 ÷ 3, rounded", Ask("1/3", America)?.About);
        Checks.Check("and not when it is not", Ask("1/8", America)?.About == "1 ÷ 8");
        Checks.Check("a number copied has no commas in it", Ask("2^64", America)?.Copy == "18446744073709551616");
        Checks.Check("a very large one is copied as a program writes it", Ask("2^100", America)?.Copy == "1.26765060023E30", Ask("2^100", America)?.Copy);
    }

    private static void RegionChecks()
    {
        Checks.Section("The region's way of writing numbers");

        Expect("1,20,000 + 5", "1,20,005", India);
        Expect("120,000 + 5", "1,20,005", India);
        Expect("12345678*1", "1,23,45,678", India);
        Expect("0,1+0,2", "0,3", Germany);
        Expect("1,5*2", "3", Germany);
        Expect("1.200.000 + 0,5", "1.200.000,5", Germany);
        Expect("1.500*2", "3.000", Germany);
        Expect("1.5*2", "3", Germany);
        Expect("1.234,5*2", "2.469", Germany);
        Expect("1,5*2", "3", France);
        Expect("1.5*2", "3", France);
        Expect("1 000 + 1,5", "1\u202F001,5", France);
        Expect("1'000 + 1.5", "1’001.5", Switzerland);
        Expect("1,5 km in m", "1.500 m", Germany);
        Expect("0.1+0.2", "0.3", CultureInfo.InvariantCulture);

        Checks.Check("copied with the region's point and nothing else", Ask("1.200.000 + 0,5", Germany)?.Copy == "1200000,5");

        // A guess here is out by a factor of ten, or a thousand.
        Nothing("1,5*2", America, India);
        Nothing("1,2+3", America, India);
        Nothing("12,34,56+1", America, India);
        Nothing("1,234.5*2", Germany);
        Nothing("1,2,3+1", America, Germany);

        // Whatever region Windows is set to, it can be asked anything without a crash.
        var threw = new List<string>();
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            foreach (var typed in (string[])["1000000/7", "5 ft 7 in in cm", "3 weeks from today", "days until 15 march", "5pm london in india", "2^200"])
            {
                try
                {
                    if (Ask(typed, culture) is not { Copy.Length: > 0 }) threw.Add($"{culture.Name} {typed}: nothing");
                }
                catch (Exception ex)
                {
                    threw.Add($"{culture.Name} {typed}: {ex.GetType().Name}");
                }
            }
        }

        Checks.Check("every region Windows has gets an answer to all of them", threw.Count == 0, string.Join("; ", threw.Take(5)));
        Checks.Check("a date is in the calendar it was typed in",
            Ask("3 weeks from today", Arabia)?.Title.Contains("2027", StringComparison.Ordinal) == true, Ask("3 weeks from today", Arabia)?.Title);
    }

    private static void UnitChecks()
    {
        Checks.Section("Units");

        (string Typed, string Answer)[] table =
        [
            ("5 ft 7 in in cm", "170.18 cm"), ("5ft 7in in cm", "170.18 cm"), ("5ft7in to cm", "170.18 cm"), ("5'7\" in cm", "170.18 cm"),
            ("5' 7\" to cm", "170.18 cm"), ("5 feet 7 inches to centimetres", "170.18 cm"), ("5 in in cm", "12.7 cm"), ("5 in cm", "12.7 cm"),
            ("5 ft in in", "60 in"), ("5 ft in cm", "152.4 cm"), ("170 cm in ft", "5.5774 ft"), ("5 miles to km", "8.0467 km"),
            ("convert 5 miles to km", "8.0467 km"), ("100km in miles", "62.1371 mi"), ("1/2 inch in mm", "12.7 mm"), ("5 1/2 in in cm", "13.97 cm"),
            ("1 nautical mile in m", "1,852 m"), ("5 cm in inches", "1.9685 in"), ("5 cm -> in", "1.9685 in"), ("how many cm in 5 feet", "152.4 cm"),
            ("150 lb in kg", "68.0389 kg"), ("150 pounds to kilos", "68.0389 kg"), ("5 lb 4 oz in g", "2,381.3599 g"), ("11 stone 4 lb in kg", "71.6676 kg"),
            ("2 tonnes in kg", "2,000 kg"), ("1 ton in kg", "1,000 kg"), ("1 us ton in kg", "907.1847 kg"), ("2 quintal in kg", "200 kg"), ("1 tola in g", "11.6638 g"),
            ("72 f to c", "22.2222 °C"), ("72f in c", "22.2222 °C"), ("72°f to °c", "22.2222 °C"), ("72 degrees fahrenheit in celsius", "22.2222 °C"),
            ("100 c to f", "212 °F"), ("-40 c to f", "-40 °F"), ("0 c in k", "273.15 K"), ("0 k in c", "-273.15 °C"), ("37.5c in f", "99.5 °F"),
            ("1 gallon in litres", "3.7854 L"), ("1 uk gallon in litres", "4.5461 L"), ("2 cups in ml", "473.1765 ml"), ("8 oz in ml", "236.5882 ml"),
            ("8 fl oz in ml", "236.5882 ml"), ("8 oz in g", "226.7962 g"), ("1 m3 in litres", "1,000 L"), ("1 cubic metre in l", "1,000 L"), ("3 tsp in tbsp", "1 tbsp"),
            ("1200 sq ft in sq m", "111.4836 m²"), ("1200 sqft to m2", "111.4836 m²"), ("1200 square feet in square metres", "111.4836 m²"),
            ("1 acre in sq ft", "43,560 ft²"), ("2 hectares in acres", "4.9421 acres"), ("1 guntha in sq ft", "1,089 ft²"), ("1 km² in m²", "1,000,000 m²"),
            ("100 km/h in mph", "62.1371 mph"), ("60 mph in kmph", "96.5606 km/h"), ("10 m/s in km/h", "36 km/h"), ("100 km per hour in mph", "62.1371 mph"),
            ("20 knots in kmh", "37.04 km/h"), ("60 miles per hour to km/h", "96.5606 km/h"),
            ("10 gb in mb", "10,000 MB"), ("10gb in mb", "10,000 MB"), ("10 GB to MB", "10,000 MB"), ("10 gib in mib", "10,240 MiB"), ("1 tb in gib", "931.3226 GiB"),
            ("500 gb in gib", "465.6613 GiB"), ("16 bits in bytes", "2 bytes"), ("1 mb in kb", "1,000 KB"),
            ("90 min in hours", "1.5 h"), ("90 m in h", "1.5 h"), ("200 minutes in hours", "3.3333 h"), ("3 weeks in days", "21 days"), ("1 year in days", "365 days"),
            ("how many days in 3 weeks", "21 days"), ("how many seconds are in a day", "86,400 s"), ("how many minutes in a week?", "10,080 min"),
            ("2 h 30 min in minutes", "150 min"), ("2 years in months", "24 months"), ("1 fortnight in days", "14 days"),
            ("0.001 mm in km", "0.000000001 km"), ("1,20,000 cm in km", "1.2 km"),
        ];

        foreach (var (typed, answer) in table) Expect(typed, answer, America);

        Said("10 gb in mb", "Windows counts in 1024s: 10,240 MB");
        Said("500 gb in gib", "Windows counts in 1024s: 500 GiB");
        Said("10 gb in mb", "Counted in 1000s");
        Said("170 cm in ft", "5 ft 6.93 in");
        Said("200 minutes in hours", "3 h 20 min");
        Said("1 gallon in litres", "American measures");
        Said("1 uk gallon in litres", "British measures");
        Said("1 ton in kg", "metric tonne");
        Said("1 year in days", "365 days");
        Said("72 f to c", "72 °F, rounded");
        Refused("-300 c to f", "Nothing is that cold");
        Checks.Check("the number is copied without its unit", Ask("1 acre in sq ft", America)?.Copy == "43560");

        Nothing("5 kg in cm", America);
        Nothing("-5 kg in g", America);
        Nothing("5 in 7 ft in cm", America);
        Nothing("5 cm kg", America);
        Nothing("5 cm inches", America);
        Nothing("10 gb", America);
        Nothing("10 gb in", America);
        Nothing("10 gb in m", America);
        Nothing("5 dollars in rupees", America);
        Nothing("5 usd to inr", America);
        Nothing("gb in mb", America);
    }

    private static void DateChecks()
    {
        Checks.Section("Dates");

        (string Typed, string Answer)[] table =
        [
            ("days until 15 March", "81 days"), ("days until march 15", "81 days"), ("days till 15 mar", "81 days"), ("days to 15th of march", "81 days"),
            ("how many days until 15 march?", "81 days"), ("days until 15 march 2027", "81 days"), ("days until March 15, 2027", "81 days"),
            ("days until 2027-03-15", "81 days"), ("days until 15/3/2027", "81 days"), ("days until 15/3", "81 days"), ("days until 24 december", "0 days"),
            ("days until 23 december", "364 days"), ("days until tomorrow", "1 day"), ("days until friday", "1 day"), ("days until thursday", "7 days"),
            ("weeks until 15 march", "11 weeks, 4 days"), ("months until 15 march", "2 months, 19 days"), ("days until 29 feb", "432 days"),
            ("days since 1 january", "357 days"), ("days since 1 jan 2020", "2,549 days"), ("days since friday", "6 days"),
            ("days between 1 jan and 5 feb", "35 days"), ("days from 1 dec to 24 dec", "23 days"), ("days between 5 feb 2027 and 1 jan 2027", "35 days"),
            ("weeks between 1 march 2027 and 15 march 2027", "2 weeks"),
            ("3 weeks from today", "Thursday, 14 January 2027"), ("3 weeks from now", "Thursday, 14 January 2027"), ("in 3 weeks", "Thursday, 14 January 2027"),
            ("a week from tomorrow", "Friday, 1 January 2027"), ("3 weeks ago", "Thursday, 3 December 2026"), ("today + 45 days", "Sunday, 7 February 2027"),
            ("today+45 days", "Sunday, 7 February 2027"), ("15 march - 10 days", "Friday, 5 March 2027"), ("15 march plus 2 weeks", "Monday, 29 March 2027"),
            ("2 months from 31 december", "Sunday, 28 February 2027"), ("10 days before 15 march", "Friday, 5 March 2027"),
            ("1 year 2 months from today", "Thursday, 24 February 2028"), ("2 weeks and 3 days from today", "Sunday, 10 January 2027"), ("a fortnight ago", "Thursday, 10 December 2026"),
            ("what day is 15 march 2027", "Monday"), ("what day was 15 august 1947?", "Friday"),
            ("3 hours from now", "17:30"), ("in 90 minutes", "16:00"), ("10 hours from now", "00:30, Friday, 25 December 2026"), ("2 hours ago", "12:30"),
        ];

        foreach (var (typed, answer) in table) Expect(typed, answer, Britain);

        Checks.Check("3/4 is the third of april in Britain", Ask("what day is 3/4/2027", Britain)?.About.Contains("April", StringComparison.Ordinal) == true);
        Checks.Check("and the fourth of march in America", Ask("what day is 3/4/2027", America)?.About.Contains("March 4", StringComparison.Ordinal) == true);
        Checks.Check("the days are copied as a number", Ask("days since 1 jan 2020", Britain)?.Copy == "2549");
        Said("days until 15 march", "Thursday, December 24, 2026 to Monday, March 15, 2027");

        Refused("9999999 days from today", "That is further than the calendar goes");
        Refused("99999999999999999999 weeks from today", "That is further than the calendar goes");
        Refused("9000 years from today", "That is further than the calendar goes");
        Refused("9000 years ago", "That is further than the calendar goes");
        Refused("5000000 months ago", "That is further than the calendar goes");

        Nothing("days until 31 february", Britain);
        Nothing("days until 29 feb 2027", Britain);
        Nothing("days until", Britain);
        Nothing("days until m", Britain);
        Nothing("days until 15", Britain);
        Nothing("days until 45/45", Britain);
        Nothing("3 weeks", Britain);
        Nothing("3 weeks from", Britain);
        Nothing("in 3", Britain);
        Nothing("today", Britain);
        Nothing("1.5 weeks from today", Britain);
    }

    private static void ZoneChecks()
    {
        Checks.Section("Time zones");

        (string Typed, string Answer)[] table =
        [
            // December: London is on UTC.
            ("5pm london in india", "10:30 PM"), ("5 pm london in india", "10:30 PM"), ("5pm london to india", "10:30 PM"), ("5pm in london in india", "10:30 PM"),
            ("17:00 london in india", "10:30 PM"), ("5.30pm london in india", "11:00 PM"), ("5:30 p.m. london in india", "11:00 PM"), ("5pm london", "10:30 PM"),
            ("5pm london time in ist", "10:30 PM"), ("8pm london in india", "1:30 AM the next day"), ("noon london in new york", "7:00 AM"),
            ("midnight india in london", "6:30 PM the day before"), ("9am new york to tokyo", "11:00 PM"), ("9am pst in est", "12:00 PM"),
            ("5pm in london", "11:30 AM"), ("5pm to london", "11:30 AM"), ("5pm sao paulo in utc", "8:00 PM"), ("5pm utc in kathmandu", "10:45 PM"),
            ("time in tokyo", "6:00 PM"), ("time in london", "9:00 AM"), ("what time is it in new york?", "4:00 AM"), ("now in sydney", "8:00 PM"),

            // July, and the clocks have moved.
            ("5pm london in india on 15 july", "9:30 PM"), ("5pm 15 july london in india", "9:30 PM"), ("5pm london 15 july in india", "9:30 PM"),
            // In 2027 America changes its clocks two weeks before Britain does.
            ("9am new york in london on 15 march 2027", "1:00 PM"), ("9am new york in london on 1 april 2027", "2:00 PM"),
            ("5pm london tomorrow in india", "10:30 PM"),
        ];

        foreach (var (typed, answer) in table) Expect(typed, answer, America);

        Said("5pm london in india", "5:00 PM in London (UTC+0), in India (UTC+5:30)");
        Said("5pm london in india on 15 july", "5:00 PM in London (UTC+1) on July 15, 2027, in India (UTC+5:30)");
        Said("5pm in london", "The other way, 5:00 PM in London is 10:30 PM here");
        Said("1:30 am london in india on 31 october 2027", "comes twice");
        Refused("1:30 am london in india on 28 march 2027", "There is no such time that day");
        Refused("5pm australia in india", "There is more than one time zone there");

        var strange = Zones.IdsForChecks.Where(id => !TimeZoneInfo.TryFindSystemTimeZoneById(id, out _)).ToList();
        Checks.Check("Windows knows every zone named", strange.Count == 0, string.Join(", ", strange));

        Nothing("5pm", America);
        Nothing("5pm nowhere", America);
        Nothing("5pm london in", America);
        Nothing("5pm london in ind", America);
        Nothing("25:00 london in india", America);
        Nothing("13pm london in india", America);
        Nothing("17:61 london in india", America);
        Nothing("5 london in india", America);
        Nothing("time in", America);
        Nothing("time in nowhere", America);
        Nothing("5pm ../../x in india", America);
    }

    private static void NotAnswerChecks(IReadOnlyList<PaletteCommand> everything)
    {
        Checks.Section("What is not an answer");

        string[] ordinary =
        [
            "", " ", "7zip", "7-zip", "7z", "port 3000", "port", ":3000", ":", "brightness 50", "brightness 50%", "3000", "5", "0", "42", "1,20,000",
            "120,000", "3.14", "-5", "+5", "(5)", "50%", "=5", "=", "?", "pi", "π", "x", "e", "of", "in", "to", "m", "c", "sqrt", "mod", "off",
            "keep awake", "keep awake 30", "keep this pc awake for 30 minutes", "keep awake 2 hours", "30 minutes", "2 hours", "1080p", "1920x1080", "4k",
            "3d", "mp3", "mp4", "h264", "h.264", "wifi 6", "windows 11", "win+l", "ctrl+alt+p", "c++", "c#", "a+b", "vs2022", ".net 10", "node 20", "python 3.12", "1.2.3", "v0.2.0",
            "192.168.1.1", "192.168.1.0/24", "10.0.0.1:80", "localhost:3000", "2026-12-24", "24/12/2026", "12/24/2026", "24/12/26", "24-12-2026",
            "022-2345-6789", "080-23456789", "+91 98765 43210", "98765 43210", "covid-19", "f-16", "b2b", "1st", "2nd half", "left 1/3", "left half",
            "right two thirds", "file (2)", "50 shades", "24x7", "snap 1", "desktop 2", "display 2", "clean screen", "turn shelf", "open settings",
            "dark", "light", "sleep", "time", "timer", "time tracker", "date", "day", "days", "convert", "convert heic", "convert mp4 to mp3", "convert file to pdf",
            "minimise", "minute", "in front", "to do", "today", "now", "now playing", "tomorrow", "what is", "what is listening", "what is on port 3000",
            "how many", "pass", "passwor", "passwords", "password manager", "uui", "generate", "1+", "1 +", "12*", "12*(", "12*()", "()", "((", "))", "1)", "(1+2))",
            "+", "*", "/", "%", "^", "5 5", "5 + + ", "5 */ 3", "5..3+1", "1..2", "10 % 3", "5 plus", "sqrt(", "sqrt()", "of 5", "5 of 10", "5 off 10",
        ];

        foreach (var typed in ordinary)
        {
            var regions = new[] { America, India, Germany, Britain, CultureInfo.InvariantCulture };
            var got = regions.Select(region => Ask(typed, region)).FirstOrDefault(answer => answer is not null);
            Checks.Check($"\"{typed}\"", got is null, got?.Title);
        }

        // And the title of every command there is, and every beginning of one.
        var taken = new List<string>();
        foreach (var command in everything)
        {
            for (var length = 1; length <= command.Title.Length; length++)
            {
                if (Ask(command.Title[..length], America) is not null) taken.Add(command.Title[..length]);
            }

            foreach (var word in command.Keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Ask(word, America) is not null) taken.Add(word);
            }
        }

        Checks.Check($"none of the {everything.Count} commands, however much of its name is typed", taken.Count == 0, string.Join(", ", taken.Take(5)));
    }

    private static void GeneratorChecks()
    {
        Checks.Section("Passwords and UUIDs");

        var first = Ask("uuid", America)!;
        var second = Ask("random uuid", America)!;
        Checks.Check("a UUID is a version 4 one",
            Regex.IsMatch(first.Title, "^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$"), first.Title);
        Checks.Check("what is copied is what is shown", first.Copy == first.Title);
        Checks.Check("and the next is another", first.Title != second.Title);
        Checks.Check("a thousand of them are all different",
            Enumerable.Range(0, 1000).Select(_ => Generators.Uuid()).Distinct().Count() == 1000);

        foreach (var (typed, length) in ((string, int)[])
                 [("password", 20), ("random password", 20), ("generate a strong password", 20), ("password 32", 32), ("16 character password", 16), ("password 8", 8), ("password 128", 128)])
        {
            var answer = Ask(typed, America);
            Checks.Check($"\"{typed}\" is one of {length}", answer?.Secret?.Invoke().Length == length);
        }

        Refused("password 4", "A password can have 8 to 128 characters");
        Refused("password 99999999999", "A password can have 8 to 128 characters");

        var made = Enumerable.Range(0, 2000).Select(_ => Generators.Password(8)).ToList();
        Checks.Check("two thousand short ones are all different", made.Distinct().Count() == made.Count);
        Checks.Check("each has a capital, a small letter, a digit and a mark",
            made.All(p => p.Any(char.IsAsciiLetterUpper) && p.Any(char.IsAsciiLetterLower) && p.Any(char.IsAsciiDigit) && p.Any(c => !char.IsAsciiLetterOrDigit(c))));
        Checks.Check("and nothing that looks like something else", made.All(p => p.IndexOfAny(['I', 'l', '1', 'O', 'o', '0']) < 0));

        Copied.Clear();
        var settings = new PaletteSettings();
        var window = Checks.Open(null, settings);
        window.Query.Text = "password 24";
        var row = Checks.Shown(window)[0];
        Checks.Check("nothing is made until Enter is pressed", Copied.Count == 0 && !row.Spoken.Any(c => c is '#' or '$' or '@'));
        window.Accept();

        var password = Copied is [var only] ? only.GetText() : string.Empty;
        Checks.Check("Enter copies one", password.Length == 24);
        Checks.Check("and does not show it",
            password.Length > 0 && !(row.ToString() + window.Footer.Text + window.Query.Text).Contains(password, StringComparison.Ordinal), window.Footer.Text);
        Checks.Check("or write it down", password.Length > 0 && Directory.GetFiles(Log.Directory).All(file => !File.ReadAllText(file).Contains(password, StringComparison.Ordinal)));
        Checks.Check("or remember being asked", settings.Recent.Count == 0);
        window.Close();

        // Asked of the clipboard history itself, not of a copy of what it looks for.
        var judge = typeof(ClipboardModule).Assembly.GetType("Islet.Modules.Clipboard.ClipboardWatcher")!
            .GetMethod("MayBeRecorded", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool Kept(DataObject data) => (bool)judge.Invoke(null, [data])!;
        Checks.Check("Islet's clipboard history will not keep it", Copied.Count == 1 && !Kept(Copied[0]));
        Checks.Check("Windows' history and its cloud are asked not to either",
            Copied.Count == 1 && Zero(Copied[0], "CanIncludeInClipboardHistory") && Zero(Copied[0], "CanUploadToCloudClipboard"));
        Checks.Check("an ordinary answer is kept like anything else", Kept(AnswerClipboard.Wrapped("84", isSecret: false)));

        static bool Zero(DataObject data, string format) =>
            data.GetData(format) is MemoryStream stream && stream.ToArray().SequenceEqual(new byte[4]);
    }

    private static void PaletteChecks()
    {
        Checks.Section("In the palette");

        Copied.Clear();
        var settings = new PaletteSettings();
        var window = Checks.Open(null, settings);
        window.Query.Text = "12*(3+4)";
        Checks.Check("the answer is the first result, and is chosen",
            Checks.Shown(window) is [{ Title: "84" }, ..] && window.Results.SelectedIndex == 0);
        window.Accept();
        Checks.Check("Enter copies it and says so",
            Copied is [var data] && data.GetText() == "84" && window.Footer.Text == "Copied 84", window.Footer.Text);
        Checks.Check("without a place among the recent commands", settings.Recent.Count == 0);
        window.Close();

        Copied.Clear();
        window = Checks.Open(null);
        window.Query.Text = "5/0";
        window.Accept();
        Checks.Check("a reason is not copied, and the palette stays as it was",
            Copied.Count == 0 && window.Query.Text == "5/0" && Checks.Shown(window)[0].Title == "Nothing can be divided by zero");
        window.Query.Text = "5/0.5";
        Checks.Check("and gives way to the answer", Checks.Shown(window)[0].Title == "10");

        // CLIPBRD_E_CANT_OPEN, which is what WPF throws then.
        AnswerClipboard.Place = _ => Marshal.ThrowExceptionForHR(unchecked((int)0x800401D0));
        window.Accept();
        Checks.Check("a clipboard somebody else is holding is owned up to",
            window.Footer.Text.Contains("Nothing was copied", StringComparison.Ordinal), window.Footer.Text);
        AnswerClipboard.Place = Copied.Add;
        window.Close();

        Checks.Check("a bare number is still about ports",
            Commands.ForQuery("3000", true, () => []) is [{ Id: "port-free-3000" }]);
        Checks.Check("a row is read out as words", Commands.ForQuery("12*(3+4)", true, () => [])[0].Spoken == "84. 12 × (3 + 4). Enter copies it.");
    }

    private static void NonsenseChecks()
    {
        Checks.Section("Whatever is typed");

        // The same every time, so that a failure can be looked into.
        var random = new Random(20261224);
        string[] pieces =
        [
            "1", "2", "9", "0", "12", "1,000", "1.5", "0.1", "99999999999", ".", ",", "+", "-", "*", "/", "^", "**", "%", "(", ")", " ", " ", " ",
            "sqrt", "cbrt", "of", "off", "mod", "pi", "²", "in", "to", "ft", "cm", "gb", "f", "c", "'", "\"", "days", "weeks", "until", "from", "today",
            "15", "march", "ago", "5pm", ":", "london", "india", "time", "on", "between", "and", "a", "years", "e", "\u202F", "é", "٣", "\0", "\uD83D",
        ];

        var threw = new List<string>();
        var slowest = 0.0;
        var slowestText = "";
        for (var i = 0; i < 60_000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => pieces[random.Next(pieces.Length)] + (random.Next(3) == 0 ? " " : "")));
            var began = Stopwatch.GetTimestamp();
            try
            {
                Ask(text, i % 2 == 0 ? India : Germany);
            }
            catch (Exception ex)
            {
                threw.Add($"{text} ({ex.GetType().Name})");
            }

            var took = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            if (i > 1000 && took > slowest) (slowest, slowestText) = (took, text);
        }

        Checks.Check("sixty thousand jumbles and not one exception", threw.Count == 0, string.Join(" | ", threw.Take(5)));
        Console.WriteLine($"    the slowest took {slowest:n2} ms: {slowestText}");

        string[] long_ =
        [
            new('(', 199), new string('-', 198) + "1", new string('9', 197) + "*9", string.Concat(Enumerable.Repeat("9^", 99)) + "9", string.Concat(Enumerable.Repeat("(1+", 66)) + "1",
            "1" + string.Concat(Enumerable.Repeat("/7", 99)), string.Concat(Enumerable.Repeat("√", 199)) + "2", "5pm " + string.Concat(Enumerable.Repeat("in to ", 32)),
            "days until " + string.Concat(Enumerable.Repeat("1 ", 90)), new string('9', 100) + "^99", string.Concat(Enumerable.Repeat("1 week ", 28)),
        ];

        var worst = 0.0;
        foreach (var text in long_)
        {
            var began = Stopwatch.GetTimestamp();
            Ask(text, America);
            worst = Math.Max(worst, Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        }

        Console.WriteLine($"    the slowest of the longest took {worst:n2} ms");
        Checks.Check("as long as they come, under 20 ms", worst < 20);
        Checks.Check("a pasted page is not a sum", Ask(string.Concat(Enumerable.Repeat("1+", 50_000)) + "1", America) is null);
    }

    private static void SpeedChecks(IReadOnlyList<PaletteCommand> everything)
    {
        Checks.Section("Speed of an answer");

        string[] typed =
        [
            "keep awake", "brightness 50", "12*(3+4)", "15% of 2400", "5 ft 7 in in cm", "10 gb in mb", "days until 15 march", "3 weeks from today", "5pm london in india", "time in kathmandu",
        ];

        var keys = typed.SelectMany(text => Enumerable.Range(1, text.Length).Select(length => text[..length])).ToList();
        foreach (var key in keys) Commands.ForQuery(key, true, () => []);

        var taken = new List<(double Took, string Text)>();
        for (var pass = 0; pass < 20; pass++)
        {
            foreach (var key in keys)
            {
                var began = Stopwatch.GetTimestamp();
                Answering.CommandFor(key, Surroundings.Present());
                taken.Add((Stopwatch.GetElapsedTime(began).TotalMilliseconds, key));
            }
        }

        taken.Sort();
        var middle = taken[taken.Count / 2].Took;
        var nearlyAll = taken[(int)(taken.Count * 0.99)].Took;
        Console.WriteLine($"    a keystroke: median {middle:n4} ms, 99th {nearlyAll:n3} ms, worst {taken[^1].Took:n3} ms (\"{taken[^1].Text}\"), n={taken.Count}");
        Checks.Check("nearly always under a millisecond", nearlyAll < 1);

        var opening = Stopwatch.GetTimestamp();
        for (var i = 0; i < 50; i++)
        {
            Answering.Refresh();
            Surroundings.Present();
        }

        Console.WriteLine($"    reading the time zone again when the palette opens: {Stopwatch.GetElapsedTime(opening).TotalMilliseconds / 50:n3} ms");

        var page = string.Concat(Enumerable.Repeat("1+", 50_000));
        var paste = Stopwatch.GetTimestamp();
        Ranking.Rank(Commands.ForQuery(page, true, () => []), everything, page, _ => -1, 9);
        var pasted = Stopwatch.GetElapsedTime(paste).TotalMilliseconds;
        Console.WriteLine($"    a hundred thousand characters pasted in, with the ranking: {pasted:n1} ms");
        Checks.Check("and no pause for that either", pasted < 100);
    }

    // ---- helpers ----

    private static Answer? Ask(string typed, CultureInfo culture) =>
        Answering.For(typed, new Surroundings(
            culture,
            new DateTimeOffset(2026, 12, 24, 14, 30, 0, TimeSpan.FromHours(5.5)),
            TimeZoneInfo.FindSystemTimeZoneById("India Standard Time")));

    private static void Expect(string typed, string wanted, CultureInfo culture)
    {
        var got = Ask(typed, culture);
        Checks.Check($"\"{typed}\" is {wanted}{(ReferenceEquals(culture, America) ? "" : $"  [{culture.Name}]")}",
            got?.Title == wanted && got.Copy is not null, got is null ? "nothing" : $"{got.Title} ({got.About})");
    }

    private static void Refused(string typed, string why)
    {
        var got = Ask(typed, America);
        Checks.Check($"\"{typed}\": {why}", got?.Title == why && got is { Copy: null, Secret: null }, got?.Title ?? "nothing");
    }

    private static void Said(string typed, string about)
    {
        var got = Ask(typed, America);
        Checks.Check($"\"{typed}\" says \"{about}\"", got?.About.Contains(about, StringComparison.Ordinal) == true, got?.About ?? "nothing");
    }

    private static void Nothing(string typed, params CultureInfo[] cultures)
    {
        foreach (var culture in cultures)
        {
            var got = Ask(typed, culture);
            Checks.Check($"\"{typed}\" is nothing  [{culture.Name}]", got is null, got?.Title);
        }
    }
}
