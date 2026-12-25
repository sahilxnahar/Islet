// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Planner.Tests;

/// <summary>What people type, on Wednesday 1 July 2026 at ten in the morning in London.</summary>
internal static partial class Checks
{
    private static readonly DateTime Ten = new(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB");

    private static Reading? Read(string typed, DateTime? utc = null, CultureInfo? culture = null, TimeZoneInfo? zone = null) =>
        Sentences.Read(typed, utc ?? Ten, zone ?? London, culture ?? British);

    private static string Short(Reading? r)
    {
        if (r is null) return "nothing";
        var day = r.Day?.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture) ?? "no day";
        var time = r.Time?.ToString(" HH:mm", CultureInfo.InvariantCulture) ?? "";
        var repeat = r.Repeat switch
        {
            null => "",
            { Every: Every.Day } => ", daily",
            { Every: Every.Week } w => $", weekly {w.On}",
            { Every: Every.Month } m => $", monthly {m.Day}",
            var y => $", yearly {y.Day}/{y.Month}",
        };
        return $"{r.Text} | {day}{time}{repeat}{(r.IsCertain ? "" : " | ? " + r.Doubt)}";
    }

    private static void Reads(string typed, string expected, DateTime? utc = null, CultureInfo? culture = null)
    {
        var saw = Short(Read(typed, utc, culture));
        Check($"“{typed}” is {expected}", saw == expected, saw);
    }

    /// <summary>Not settled, and what it could be is offered. Every choice is one that is certain.</summary>
    private static void Asks(string typed, params string[] choices)
    {
        var r = Read(typed);
        var saw = r is null ? "nothing" : string.Join("; ", r.Choices.Select(Short));
        var ok = r is { IsCertain: false } && r.Choices.All(c => c.IsCertain) && r.Choices[^1] is { Day: null } last && last.Text == r.Text
                 && r.Choices.Take(r.Choices.Count - 1).Select(Short).SequenceEqual(choices);
        Check($"“{typed}” asks: {r?.Doubt} [{string.Join("; ", choices)}]", ok, r is { IsCertain: true } ? "certain: " + Short(r) : saw);
    }

    private static void SentenceChecks()
    {
        const string Tomorrow = "Thu 2 Jul 2026";

        Reads("buy milk", "buy milk | no day");
        Reads("call the bank tomorrow 4pm", $"call the bank | {Tomorrow} 16:00");
        Reads("Call the bank  tomorrow   at 4 pm.", $"Call the bank | {Tomorrow} 16:00");
        Reads("tomorrow 4pm call the bank", $"call the bank | {Tomorrow} 16:00");
        Reads("tomorrow: call the bank at 16:30", $"call the bank | {Tomorrow} 16:30");
        Reads("call the bank by tomorrow", $"call the bank | {Tomorrow}");
        Reads("call the bank, tomorrow", $"call the bank | {Tomorrow}");
        Reads("tomorrow call the bank 4pm", $"call the bank | {Tomorrow} 16:00");
        Reads("call the bank 4pm tomorrow", $"call the bank | {Tomorrow} 16:00");
        Reads("call the bank tmrw", $"call the bank | {Tomorrow}");
        Reads("water the plants today", "water the plants | Wed 1 Jul 2026");
        Reads("water the plants tonight", "water the plants | Wed 1 Jul 2026");
        Reads("water the plants tonight at 8", "water the plants | Wed 1 Jul 2026 20:00");
        Reads("water the plants tomorrow evening at 7", $"water the plants | {Tomorrow} 19:00");
        Reads("take the bins out tomorrow morning at 7", $"take the bins out | {Tomorrow} 07:00");
        Reads("take the bins out at 7 in the morning tomorrow", $"take the bins out | {Tomorrow} 07:00");
        Reads("pay rent on the 31st", "pay rent | Fri 31 Jul 2026");
        Reads("pay rent due 31 July", "pay rent | Fri 31 Jul 2026");
        Reads("renew passport 5 march", "renew passport | Fri 5 Mar 2027");
        Reads("renew passport March 5th", "renew passport | Fri 5 Mar 2027");
        Reads("renew passport on the 5th of March 2028", "renew passport | Sun 5 Mar 2028");
        Reads("renew passport 2027-03-05", "renew passport | Fri 5 Mar 2027");
        Reads("renew passport 05/03/2027", "renew passport | Fri 5 Mar 2027");
        Reads("renew passport on 5/3", "renew passport | Fri 5 Mar 2027");
        Reads("renew passport 5.3.2027 at 09:00", "renew passport | Fri 5 Mar 2027 09:00");
        Reads("birthday card by 29 February", "birthday card | Tue 29 Feb 2028");
        Reads("send the report friday", "send the report | Fri 3 Jul 2026");
        Reads("send the report on Fri", "send the report | Fri 3 Jul 2026");
        Reads("send the report fri 3pm", "send the report | Fri 3 Jul 2026 15:00");
        Reads("send the report this friday at noon", "send the report | Fri 3 Jul 2026 12:00");
        Reads("Friday 9am send the report", "send the report | Fri 3 Jul 2026 09:00");
        Reads("send the report Friday 3 July", "send the report | Fri 3 Jul 2026");
        Reads("send the report Friday 10 July at 5pm", "send the report | Fri 10 Jul 2026 17:00");
        Reads("take the cake out in 20 minutes", "take the cake out | Wed 1 Jul 2026 10:20");
        Reads("take the cake out in half an hour", "take the cake out | Wed 1 Jul 2026 10:30");
        Reads("take the cake out in an hour", "take the cake out | Wed 1 Jul 2026 11:00");
        Reads("take the cake out in 45min", "take the cake out | Wed 1 Jul 2026 10:45");
        Reads("ring Asha in 3 days", "ring Asha | Sat 4 Jul 2026");
        Reads("ring Asha in two weeks at 11am", "ring Asha | Wed 15 Jul 2026 11:00");
        Reads("ring Asha 3 days from now", "ring Asha | Sat 4 Jul 2026");
        Reads("ring Asha in a month", "ring Asha | Sat 1 Aug 2026");
        Reads("ring Asha the day after tomorrow", "ring Asha | Fri 3 Jul 2026");
        Reads("ring Asha at 16:00", "ring Asha | Wed 1 Jul 2026 16:00");
        Reads("ring Asha 9am", $"ring Asha | {Tomorrow} 09:00");
        Reads("ring Asha at midnight", $"ring Asha | {Tomorrow} 00:00");
        Reads("ring Asha at 4 o'clock in the afternoon", "ring Asha | Wed 1 Jul 2026 16:00");
        Reads("ring Asha 4:15 p.m. tomorrow", $"ring Asha | {Tomorrow} 16:15");

        Reads("stretch every day", "stretch | Wed 1 Jul 2026, daily");
        Reads("stretch daily at 9am", $"stretch | {Tomorrow} 09:00, daily");
        Reads("stretch every day at 3pm", "stretch | Wed 1 Jul 2026 15:00, daily");
        Reads("stretch every morning at 7", $"stretch | {Tomorrow} 07:00, daily");
        Reads("bins every monday", "bins | Mon 6 Jul 2026, weekly Monday");
        Reads("bins every Monday and Thursday at 7am", $"bins | {Tomorrow} 07:00, weekly Monday, Thursday");
        Reads("bins on Tuesdays", "bins | Tue 7 Jul 2026, weekly Tuesday");
        Reads("timesheet every weekday 5pm", "timesheet | Wed 1 Jul 2026 17:00, weekly Workdays");
        Reads("timesheet every week on Friday", "timesheet | Fri 3 Jul 2026, weekly Friday");
        Reads("rent every month on the 31st", "rent | Fri 31 Jul 2026, monthly 31");
        Reads("rent on the 1st of every month", "rent | Wed 1 Jul 2026, monthly 1");
        Reads("rent every 5th", "rent | Sun 5 Jul 2026, monthly 5");
        Reads("rent monthly", "rent | Wed 1 Jul 2026, monthly 1");
        Reads("insurance every year on 25 December", "insurance | Fri 25 Dec 2026, yearly 25/12");
        Reads("insurance every 25 December", "insurance | Fri 25 Dec 2026, yearly 25/12");
        Reads("gym every Monday starting 20 July at 18:00", "gym | Mon 20 Jul 2026 18:00, weekly Monday");
        Reads("every Friday at 4pm send the report", "send the report | Fri 3 Jul 2026 16:00, weekly Friday");

        Reads("move tomorrow's meeting friday", "move tomorrow's meeting | Fri 3 Jul 2026");
        Reads("ring Asha at 11:00", "ring Asha | Wed 1 Jul 2026 11:00");

        // Words that only look like a day or a time.
        Reads("read chapter 4", "read chapter 4 | no day");
        Reads("install version 4.30", "install version 4.30 | no day");
        Reads("buy 12 eggs", "buy 12 eggs | no day");
        Reads("the day the music died", "the day the music died | no day");
        Reads("plan the week", "plan the week | no day");
        Reads("fill in the daily report", "fill in the daily report | no day");
        Reads("write about the evening", "write about the evening | no day");
        Reads("march to the station", "march to the station | no day");
        Reads("may need new tyres", "may need new tyres | no day");
        Reads("ask if it sat well", "ask if it sat well | no day");
        Reads("try the 5th door", "try the 5th door | no day");
        Reads("cut 3/4 off the plank", "cut 3/4 off the plank | no day");
        Reads("work at home", "work at home | no day");
        Reads("look in the garage", "look in the garage | no day");
        Reads("\"call tomorrow\"", "call tomorrow | no day");
        Reads("“call tomorrow” friday 4pm", "call tomorrow | Fri 3 Jul 2026 16:00");
        Reads("दूध लाओ tomorrow", $"दूध लाओ | {Tomorrow}");

        Check("nothing is nothing", Read("") is null && Read("  \t ") is null && Read(null!) is null);
        var paste = Read(new string('x', 5000));
        Check("a page pasted by mistake is cut", paste!.Text.Length == Todo.Longest, paste.Text.Length.ToString(British));
    }

    private static void DoubtChecks()
    {
        const string Today = "Wed 1 Jul 2026", Tomorrow = "Thu 2 Jul 2026";

        Asks("call the bank tomorrow at 4", $"call the bank | {Tomorrow} 16:00", $"call the bank | {Tomorrow} 04:00");
        Asks("call the bank tomorrow 9:30", $"call the bank | {Tomorrow} 09:30", $"call the bank | {Tomorrow} 21:30");
        Asks("call the bank at 11", $"call the bank | {Today} 11:00", $"call the bank | {Today} 23:00");
        Asks("call the bank wednesday", $"call the bank | {Today}", "call the bank | Wed 8 Jul 2026");
        Asks("call the bank next friday", "call the bank | Fri 3 Jul 2026", "call the bank | Fri 10 Jul 2026");
        Asks("call the bank next week", "call the bank | Mon 6 Jul 2026", "call the bank | Wed 8 Jul 2026");
        Asks("call the bank next month", "call the bank | Sat 1 Aug 2026");
        Asks("call the bank this weekend", "call the bank | Sat 4 Jul 2026", "call the bank | Sun 5 Jul 2026");
        Asks("call the bank tomorrow morning", $"call the bank | {Tomorrow} 08:00", $"call the bank | {Tomorrow} 09:00", $"call the bank | {Tomorrow} 10:00", $"call the bank | {Tomorrow}");
        Asks("call the bank in december", "call the bank | Tue 1 Dec 2026");
        Asks("call the bank friday midnight", "call the bank | Fri 3 Jul 2026 00:00", "call the bank | Sat 4 Jul 2026 00:00");
        Asks("get ready for monday", "get ready for | Mon 6 Jul 2026");
        Asks("hold the parcel until friday", "hold the parcel until | Fri 3 Jul 2026");
        Asks("read the notes from last tuesday", "read the notes from last | Tue 7 Jul 2026");
        Asks("Monday meeting notes", "meeting notes | Mon 6 Jul 2026");
        Asks("find where the cat sat", "find where the cat | Sat 4 Jul 2026");
        Asks("paint 3/4", "paint | Sat 3 Apr 2027");
        Asks("call the bank tomorrow 9:30pm 10pm");
        Asks("prepare monday slides for the board", "prepare slides for the board | Mon 6 Jul 2026");
        Asks("call tomorrow the bank", $"call the bank | {Tomorrow}");
        Asks("tomorrow");
        Asks("sunday");
        Asks("every day at 4pm");

        // What there is no sense in, with nothing to offer but the sentence itself.
        Asks("call the bank at 25:00");
        Asks("call the bank 13pm");
        Asks("call the bank at 10:75");
        Asks("pay rent 30 february");
        Asks("pay rent 31/6/2027");
        Asks("pay rent 1 January 2020");
        Asks("call the bank yesterday");
        Asks("call the bank tomorrow friday", $"call the bank | {Tomorrow}");
        Asks("call the bank tomorrow 5 july");
        Asks("call the bank tomorrow 4pm 5pm");
        Asks("call the bank tomorrow 3-4pm");
        Asks("call the bank tomorrow morning at 4pm");
        Asks("bins every other day");
        Asks("bins every 2 weeks");
        Asks("bins fortnightly");
        Asks("bins every hour");
        Asks("bins every day friday");
        Asks("bins every day every monday");
        Asks("call the bank today at 08:00", $"call the bank | {Tomorrow} 08:00", $"call the bank | {Today}");
        Asks("call the bank Monday 3 July", "call the bank | Fri 3 Jul 2026");
    }

    private static void RegionChecks()
    {
        var american = CultureInfo.GetCultureInfo("en-US");
        Reads("renew passport 05/03/2027", "renew passport | Mon 3 May 2027", culture: american);
        Reads("renew passport 25/12/2026", "renew passport | Fri 25 Dec 2026", culture: american);
        Reads("renew passport 12/25/2026", "renew passport | Fri 25 Dec 2026");
        var clock = Read("ring Asha at 11:00", culture: american)!;
        Check("“11:00” is asked about where Windows writes AM and PM", !clock.IsCertain && clock.Choices.Count == 3, Short(clock));
        Reads("rufe die Bank an Freitag 16:00", "rufe die Bank an | Fri 3 Jul 2026 16:00", culture: CultureInfo.GetCultureInfo("de-DE"));
        Reads("बैंक शुक्रवार 16:00", "बैंक | Fri 3 Jul 2026 16:00", culture: CultureInfo.GetCultureInfo("hi-IN"));

        // Late at night the day is the one on the wall and not the one in Greenwich.
        var late = new DateTime(2026, 7, 1, 23, 30, 0, DateTimeKind.Utc);
        Reads("bins tomorrow", "bins | Fri 3 Jul 2026", late);
        var kolkata = Short(Read("bins tomorrow", late, zone: Kolkata));
        Same("and in Kolkata", "bins | Fri 3 Jul 2026", kolkata);
        Same("and in New York", "bins | Thu 2 Jul 2026", Short(Read("bins tomorrow", late, zone: NewYork)));

        // Names of days, asked on every day of a fortnight: never a day that has gone, never one more than two weeks off.
        var wrong = new List<string>();
        for (var ahead = 0; ahead < 14; ahead++)
        {
            foreach (var day in Enum.GetNames<DayOfWeek>())
            {
                foreach (var words in new[] { $"x {day}", $"x next {day}", $"x this {day}" })
                {
                    var utc = Ten.AddDays(ahead);
                    var today = DateOnly.FromDateTime(utc);
                    var r = Read(words, utc)!;
                    var days = r.IsCertain ? [r.Day!.Value] : r.Choices.Where(c => c.Day is not null).Select(c => c.Day!.Value).ToArray();
                    if (days.Length == 0 || days.Any(d => d < today || d > today.AddDays(14) || d.DayOfWeek.ToString() != day)) wrong.Add($"{words} on {today}");
                }
            }
        }

        Check("a day by its name is that day, in the next two weeks", wrong.Count == 0, string.Join(", ", wrong.Take(5)));

        // The hour that happens twice: "in 90 minutes" is ninety minutes, whichever of them it is.
        var twice = new DateTime(2026, 10, 25, 0, 10, 0, DateTimeKind.Utc);
        var soon = Read("take the cake out in 60 minutes", twice)!;
        Check("in the hour that happens twice, sixty minutes are sixty", soon.Time == new TimeOnly(1, 10) && soon.ExactUtc == twice.AddMinutes(60), $"{soon.Time} {soon.ExactUtc:u}");
    }

    /// <summary>Written back in the field to be changed, a to-do has to read as itself.</summary>
    private static void RoundTripChecks()
    {
        var random = new Random(20260701);
        var texts = new[] { "call the bank", "tomorrow", "every day at 4", "get ready for monday", "say \"hello\" friday", "a", "3/4", "क ख" };
        var wrong = new List<string>();
        var tried = 0;

        for (var n = 0; n < 4000; n++)
        {
            var today = DateOnly.FromDateTime(Ten);
            var text = texts[random.Next(texts.Length)];
            Repeat? repeat = random.Next(6) switch
            {
                0 => new Repeat(Every.Day),
                1 => new Repeat(Every.Week, (Weekdays)random.Next(1, 128)),
                2 => new Repeat(Every.Month, Day: random.Next(1, 32)),
                3 => new Repeat(Every.Year, Day: random.Next(1, 29), Month: random.Next(1, 13)),
                _ => null,
            };
            DateOnly? day = repeat is null && random.Next(5) == 0 ? null : today.AddDays(random.Next(1, 700));
            if (repeat is not null) day = repeat.OnOrAfter(day!.Value);
            TimeOnly? time = day is not null && random.Next(2) == 0 ? new TimeOnly(random.Next(24), random.Next(60)) : null;

            foreach (var culture in new[] { "en-GB", "en-US", "hi-IN", "de-DE" })
            {
                tried++;
                var sentence = Sentences.Write(text, day, time, repeat);
                var back = Read(sentence, culture: CultureInfo.GetCultureInfo(culture));
                if (back != new Reading(text, day, time, repeat) && wrong.Count < 6) wrong.Add($"{sentence} → {Short(back)}");
            }
        }

        Check($"{tried:N0} to-dos written as sentences read as themselves", wrong.Count == 0, string.Join("\n        ", wrong));

        // Nothing typed may stop it: any words, in any order.
        var words = ("a at the on in every other next this last monday mon tomorrow 4pm 4 16:00 25:00 31st 30 february march 3/4 2026-13-45 from starting and by due " +
                     "week month noon midnight morning \" “ ” - : , . \0 😀 each half an hour 99999999999 minutes now from days tonight weekdays 1st of").Split(' ');
        var failures = new List<string>();
        for (var n = 0; n < 60_000; n++)
        {
            var typed = string.Join(' ', Enumerable.Range(0, random.Next(1, 9)).Select(_ => words[random.Next(words.Length)]));
            try
            {
                var r = Read(typed);
                if (r is null) continue;
                if (!r.IsCertain && (r.Choices.Count == 0 || r.Choices.Any(c => !c.IsCertain || c.Text.Length == 0))) failures.Add($"{typed}: a choice that is none");
                foreach (var way in r.Choices.Append(r).Where(w => w.IsCertain && w.Day is not null))
                {
                    if (way.Day < DateOnly.FromDateTime(Ten)) failures.Add($"{typed}: a day gone by");
                    if (way.Repeat is { IsSound: false }) failures.Add($"{typed}: a repeat that is none");
                }
            }
            catch (Exception ex)
            {
                failures.Add($"{typed}: {ex.GetType().Name}");
            }
        }

        Check("60,000 muddles of words are all answered, with nothing in the past", failures.Count == 0, string.Join("\n        ", failures.Take(6)));
    }
}
