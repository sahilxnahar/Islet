// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Timers.Tests;

internal static partial class Checks
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time");
    private static readonly TimeZoneInfo Delhi = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");

    private static TimeSpan M(double minutes) => TimeSpan.FromMinutes(minutes);

    private static TimeSpan H(double hours) => TimeSpan.FromHours(hours);

    /// <summary>Monday 11 January 2027, ten in the morning in London.</summary>
    private static FakeClock Monday(TimeZoneInfo? zone = null) => new(new DateTime(2027, 1, 11, 10, 0, 0), zone ?? London);

    private static TimerEngine Engine(FakeClock clock, Book? book = null) => new(clock, clock, book ?? new Book(), static _ => true);

    /// <summary>What a restart reads back.</summary>
    private static Book Reread(Book book) => BookFile.Parse(BookFile.ToJson(book));

    private static Reminder Daily(int hour, int minute = 0) => new()
    {
        Text = "Tablets", Time = new TimeOnly(hour, minute), Days = [.. Enum.GetValues<DayOfWeek>()],
    };

    private static void LengthChecks()
    {
        Console.WriteLine("Lengths as they are typed");

        foreach (var (typed, seconds) in new (string, int)[]
        {
            ("1h 20m", 4800), ("90s", 90), ("5", 300), ("1h20", 4800), ("1h20m30s", 4830), ("1 hour 20 minutes", 4800),
            ("25 minutes", 1500), ("2:30", 150), ("1:20:00", 4800), ("1.5h", 5400), ("1,5 hours", 5400), ("0.5", 30),
            ("1 hour and 5 mins", 3900), ("5m30", 330), (" 10 M ", 600), ("90m", 5400), ("99:59:59", 359999), ("1 hr, 2 secs", 3602),
        })
        {
            Check($"\"{typed}\" is {Lengths.Say(TimeSpan.FromSeconds(seconds))}", Lengths.Parse(typed) == TimeSpan.FromSeconds(seconds), $"{Lengths.Parse(typed)}");
        }

        string?[] refused = [null, "", "tea", "5m 1h", "5m 5m", "0", "0s", "1:75", "-5", "100h", "999999h", "5 x", "h", "1h tea", "1 2 3", "5..5", new string('9', 500), "90s 5"];
        foreach (var (typed, seconds) in ((string, int)[])[("timer 1 min", 60), ("timer 5", 300), ("Timer for 90s", 90), ("set a timer for 1h 20m", 4800), ("1 minute timer", 60), ("20-minute timer", 1200), ("start a 2:30 timer", 150), ("countdown 45 seconds", 45)])
            Check($"\"{typed}\" asks for {seconds} seconds", Lengths.AskedFor(typed) == TimeSpan.FromSeconds(seconds), $"{Lengths.AskedFor(typed)}");
        foreach (var typed in (string?[])[null, "", "timer", "timers", "5 min", "timer tomato", "timer 5 min tea", "stop the timer", "egg timer", "timer 0", "timer for", "-5 timer", "2-5 timer", "timer -5"])
            Check($"\"{typed}\" is not asking for a length", Lengths.AskedFor(typed) is null, $"{Lengths.AskedFor(typed)}");

        foreach (var typed in refused) Check($"\"{typed?[..Math.Min(typed.Length, 12)]}\" is refused and not guessed at", Lengths.Parse(typed) is null, $"{Lengths.Parse(typed)}");

        Check("a countdown shows nought only when it is over", Lengths.CountingDown(M(0.001)) == "0:01" && Lengths.CountingDown(TimeSpan.Zero) == "0:00");
        Check("an hour and more has hours", Lengths.CountingDown(M(80)) == "1:20:00" && Lengths.CountingDown(M(59)) == "59:00");
        Check("the stopwatch has tenths, never rounded up", Lengths.CountingUp(TimeSpan.FromSeconds(61.99)) == "1:01.9");
        Check("a timer with no name is called after its length",
            Lengths.NameFor(M(25)) == "25-minute timer" && Lengths.NameFor(M(80)) == "Timer for 1 hour 20 minutes" && Lengths.NameFor(H(1)) == "1-hour timer",
            $"{Lengths.NameFor(M(25))} | {Lengths.NameFor(M(80))} | {Lengths.NameFor(H(1))}");
    }

    private static void TypedChecks()
    {
        Console.WriteLine("Times and days as they are typed");

        foreach (var (typed, hour, minute) in new (string, int, int)[]
        {
            ("9:30", 9, 30), ("9.30 pm", 21, 30), ("21:30", 21, 30), ("2130", 21, 30), ("930", 9, 30), ("5pm", 17, 0), ("5 PM", 17, 0),
            ("12am", 0, 0), ("12pm", 12, 0), ("noon", 12, 0), ("midnight", 0, 0), ("9", 9, 0), ("9 30 a.m.", 9, 30), ("0:05", 0, 5),
        })
        {
            Check($"\"{typed}\" is {hour:00}:{minute:00}", Typed.Time(typed) == new TimeOnly(hour, minute), $"{Typed.Time(typed)}");
        }

        foreach (var typed in (string?[])[null, "", "25:00", "9:75", "13pm", "0am", "soon", "9:3", "99999"])
            Check($"\"{typed}\" is not a time", Typed.Time(typed) is null, $"{Typed.Time(typed)}");

        var today = new DateOnly(2027, 1, 11);
        var british = CultureInfo.GetCultureInfo("en-GB");
        foreach (var (typed, date) in new (string, DateOnly)[]
        {
            ("today", today), ("Tomorrow", today.AddDays(1)), ("friday", new(2027, 1, 15)), ("Fri", new(2027, 1, 15)),
            ("monday", new(2027, 1, 18)), ("31 december", new(2027, 12, 31)), ("31 Dec", new(2027, 12, 31)), ("December 31st", new(2027, 12, 31)),
            ("2 January", new(2028, 1, 2)), ("31/12", new(2027, 12, 31)), ("5/2", new(2027, 2, 5)), ("29 feb", new(2028, 2, 29)),
            ("31/12/2027", new(2027, 12, 31)), ("2027-12-31", new(2027, 12, 31)), ("3 March 2029", new(2029, 3, 3)),
        })
        {
            Check($"\"{typed}\" is {date:yyyy-MM-dd}", Typed.Date(typed, today, british) == date, $"{Typed.Date(typed, today, british)}");
        }

        Check("5/2 is the 2nd of May on an American computer", Typed.Date("5/2", today, CultureInfo.GetCultureInfo("en-US")) == new DateOnly(2027, 5, 2));
        Check("31-12-2027 is read on an Indian one", Typed.Date("31-12-2027", today, CultureInfo.GetCultureInfo("en-IN")) == new DateOnly(2027, 12, 31));
        foreach (var typed in (string?[])[null, "", "32/12", "31 smarch", "9:30", "december 2027", "someday", "30 feb", "12"])
            Check($"\"{typed}\" is not a day", Typed.Date(typed, today, british) is null, $"{Typed.Date(typed, today, british)}");
    }

    private static void CountdownChecks()
    {
        Console.WriteLine("Timers");

        var clock = Monday();
        var engine = Engine(clock);
        var rang = 0;
        engine.Rang += () => rang++;

        Check("with nothing set there is no alarm and nothing is listened for", clock.Due is null && !clock.Listening);

        var tea = engine.StartTimer(M(5), " Tea ");
        var pasta = engine.StartTimer(M(10));
        Check("the alarm is set for the first of two", clock.Due == clock.UtcNow + M(5) && clock.Listening);
        Check("names are kept without the spaces round them", tea.Title == "Tea" && pasta.Title == "10-minute timer");

        clock.Pass(M(4.9));
        Check("nothing early", engine.Due.Count == 0 && clock.Rings == 0);
        clock.Pass(M(0.1));
        Check("the first is due on time, and is not called late", engine.Due.Single() is { Title: "Tea", IsReminder: false } due && due.Late == TimeSpan.Zero && rang == 1);
        Check("the alarm moves to the second", clock.Due == clock.UtcNow + M(5));
        clock.Pass(M(5));
        Check("both are due, oldest first, and each rang once", engine.Due.Count == 2 && engine.Due[0].Title == "Tea" && rang == 2);
        Check("two timers took two wake-ups and no more", clock.Rings == 2 && clock.Due is null, $"{clock.Rings}");

        engine.Snooze(M(5), tea.Id);
        Check("a snoozed one is not due", engine.Due.Single().Id == pasta.Id && clock.Due == clock.UtcNow + M(5));
        clock.Pass(M(5));
        Check("and comes back", engine.Due.Count == 2 && rang == 3);
        engine.Answer(tea.Id, pasta.Id);
        Check("stopping them leaves nothing at all", engine.Book.IsEmpty && engine.Due.Count == 0 && clock.Due is null && !clock.Listening);

        var held = engine.StartTimer(M(10));
        clock.Pass(M(4));
        engine.Hold(held.Id);
        Check("a paused timer sets no alarm", clock.Due is null && held.Left(clock) == M(6));
        clock.Pass(H(3));
        engine.Resume(held.Id);
        Check("and carries on with what it had", clock.Due == clock.UtcNow + M(6));
        engine.Restart(held.Id);
        Check("starting again gives it all back", clock.Due == clock.UtcNow + M(10));

        clock.SetWall(H(1));
        Check("the clock put on an hour does not end it", engine.Due.Count == 0 && held.Left(clock) == M(10) && clock.Due == clock.UtcNow + M(10));
        clock.SetWall(H(-3));
        clock.Pass(M(10));
        Check("nor does putting it back make it longer", engine.Due.Count == 1);
        engine.Answer(held.Id);

        var slept = engine.StartTimer(M(10));
        clock.Sleep(H(2));
        Check("one that ended during sleep is due on waking, and says how late",
            engine.Due.Single() is var missed && missed.Late == M(110) && missed.DueUtc == clock.UtcNow - M(110), string.Join(" | ", engine.Due));
        Check("the words say so", Wording.Due(engine.Due[0], clock.UtcNow, clock.Zone).StartsWith("Late: it finished today at ", StringComparison.Ordinal), Wording.Due(engine.Due[0], clock.UtcNow, clock.Zone));
        clock.Pass(M(30));
        Check("how late it was does not grow while it waits for an answer", engine.Due.Single().Late == M(110));
        engine.Answer(slept.Id);

        engine.StartTimer(M(30));
        clock.Sleep(M(10));
        Check("a sleep shorter than the timer counts towards it", engine.Due.Count == 0 && clock.Due == clock.UtcNow + M(20));
        clock.Sleep(H(1), tellsOnWaking: false);
        Check("and waking is enough even if Windows says nothing about it", engine.Due.Count == 1);
    }

    private static void StopwatchChecks()
    {
        Console.WriteLine("The stopwatch");

        var clock = Monday();
        var engine = Engine(clock);
        engine.ToggleStopwatch();
        Check("it sets no alarm", clock.Due is null);
        clock.Pass(M(1));
        engine.Lap();
        clock.SetWall(H(5));
        clock.Pass(M(2));
        engine.Lap();
        Check("laps are what it said, whatever happened to the clock on the wall", engine.Book.Stopwatch.Marks.SequenceEqual([M(1), M(3)]));

        engine.ToggleStopwatch();
        clock.Pass(M(10));
        Check("paused, it stays where it was", engine.Book.Stopwatch.Read(clock) == M(3));
        engine.Lap();
        Check("and marks no laps", engine.Book.Stopwatch.Marks.Count == 2);
        engine.ToggleStopwatch();
        clock.Sleep(M(7));
        Check("carrying on adds to it, sleep included", engine.Book.Stopwatch.Read(clock) == M(10));

        var later = clock.Restarted(M(20));
        engine = Engine(later, Reread(engine.Book));
        Check("a restart of the computer does not stop it", (engine.Book.Stopwatch.Read(later) - M(30)).Duration() < TimeSpan.FromSeconds(1), $"{engine.Book.Stopwatch.Read(later)}");
        Check("and the laps are still there", engine.Book.Stopwatch.Marks.Count == 2);
        engine.ClearStopwatch();
        Check("clearing it leaves nothing", engine.Book.IsEmpty && !later.Listening);
    }

    private static void ReminderChecks()
    {
        Console.WriteLine("Reminders");

        var clock = Monday();
        var engine = Engine(clock);
        var once = new Reminder { Text = "Ring the bank", Time = new TimeOnly(11, 30), Date = new DateOnly(2027, 1, 11) };
        engine.Put(once);
        Check("one for today is waited for", clock.Due == clock.UtcNow + M(90));
        clock.Pass(M(90));
        Check("and is due on time", engine.Due.Single() is { Title: "Ring the bank", IsReminder: true } due && due.Late == TimeSpan.Zero);
        clock.Pass(H(5));
        Check("it stays due until it is answered", engine.Due.Count == 1 && clock.Rings == 1);
        engine.Answer(once.Id);
        Check("and then it is gone", engine.Book.IsEmpty);

        var daily = Daily(9);
        engine.Put(daily);
        Check("one for nine o'clock every day, set in the afternoon, starts tomorrow", engine.Due.Count == 0 && Wording.When(clock.Due!.Value, clock.UtcNow, clock.Zone) == "tomorrow at 09:00");
        clock.PassUntil(9);
        Check("it comes", engine.Due.Count == 1);
        engine.Answer(daily.Id);
        Check("answered, it waits for the next day", engine.Due.Count == 0 && engine.Book.Reminders.Count == 1 && clock.Due == clock.UtcNow + H(24));

        engine.Snooze(M(10), daily.Id);
        Check("something that is not due cannot be snoozed", daily.Snoozed is null);
        clock.PassUntil(9);
        engine.Snooze(M(10), daily.Id);
        Check("snoozed, it is quiet", engine.Due.Count == 0);
        clock.Pass(M(10));
        Check("and comes back, still saying when it was meant for", engine.Due.Single() is var back && back.DueUtc == clock.UtcNow - M(10) && back.Late == TimeSpan.Zero);

        clock.PassUntil(9);
        Check("left alone for a day, it is one notice that says twice", engine.Due.Single().Times == 2 && engine.Due[0].DueUtc == clock.UtcNow, string.Join(" | ", engine.Due));
        engine.Answer(daily.Id);

        clock.Sleep(H(24 * 3 + 2));
        Check("three days asleep is one late notice, not three", engine.Due.Single() is { Times: 3 } three && three.Late == H(2), string.Join(" | ", engine.Due));
        Check("which says how often", Wording.Due(engine.Due[0], clock.UtcNow, clock.Zone).Contains("3 times", StringComparison.Ordinal), Wording.Due(engine.Due[0], clock.UtcNow, clock.Zone));
        engine.Answer(daily.Id);

        engine.Switch(daily.Id, false);
        Check("switched off, nothing is waited for", clock.Due is null && !clock.Listening);
        clock.Pass(H(48));
        engine.Switch(daily.Id, true);
        Check("switched on again, it does not bring up what was missed meanwhile", engine.Due.Count == 0 && clock.Due is not null);
        engine.Remove(daily.Id);

        var weekdays = Daily(9);
        weekdays.Days = [DayOfWeek.Monday, DayOfWeek.Friday];
        engine = Engine(clock = Monday());
        engine.Put(weekdays);
        clock.PassUntil(9, 1);
        Check("chosen days: nothing on the Tuesday", engine.Due.Count == 0);
        clock.Pass(H(24 * 3));
        Check("and one on the Friday", engine.Due.Count == 1 && clock.Local.StartsWith("Fri", StringComparison.Ordinal), clock.Local);

        clock.SetWall(TimeSpan.FromMinutes(-3));
        engine.Answer(weekdays.Id);
        clock.Pass(M(4));
        Check("the clock put right by three minutes does not bring it twice", engine.Due.Count == 0);
        clock.SetWall(H(-24 * 30));
        clock.Pass(H(24 * 8));
        Check("a clock put back a month does not silence it for a month", engine.Due.Count == 1);
    }

    private static void DaylightChecks()
    {
        Console.WriteLine("When the clocks change");

        // London, 28 March 2027: 01:00 becomes 02:00. 31 October: 02:00 becomes 01:00.
        var clock = new FakeClock(new DateTime(2027, 3, 27, 12, 0, 0), London);
        var engine = Engine(clock);
        var daily = Daily(9);
        engine.Put(daily);
        clock.Pass(H(20));
        Check("nine o'clock is still nine o'clock the morning after", engine.Due.Count == 1 && clock.Local == "Sun 09:00:00", clock.Local);
        engine.Remove(daily.Id);

        clock = new FakeClock(new DateTime(2027, 3, 27, 12, 0, 0), London);
        engine = Engine(clock);
        engine.Put(Daily(1, 30));
        clock.Pass(H(13.5));
        Check("a time that does not exist that night comes when it would have", engine.Due.Count == 1 && clock.Local == "Sun 02:30:00", clock.Local);

        clock = new FakeClock(new DateTime(2027, 10, 30, 12, 0, 0), London);
        engine = Engine(clock);
        daily = Daily(1, 30);
        engine.Put(daily);
        clock.Pass(H(12.5));
        Check("a time that happens twice comes the first time", engine.Due.Count == 1, clock.Local);
        engine.Answer(daily.Id);
        clock.Pass(H(6));
        Check("and not the second", engine.Due.Count == 0);

        clock = new FakeClock(new DateTime(2027, 3, 28, 0, 30, 0), London);
        engine = Engine(clock);
        engine.StartTimer(H(1));
        clock.Pass(M(59));
        Check("an hour's timer over the change is still an hour", engine.Due.Count == 0);
        clock.Pass(M(1));
        Check("to the minute", engine.Due.Count == 1);
    }

    private static void TravelChecks()
    {
        Console.WriteLine("Flying");

        // Nine in the morning in Delhi on Monday.
        var clock = new FakeClock(new DateTime(2027, 1, 11, 3, 0, 0), Delhi);
        var engine = Engine(clock);
        var daily = Daily(9);
        engine.Put(daily);
        clock.Pass(M(30));
        engine.Answer(daily.Id);
        clock.Fly(London);
        clock.Pass(H(12));
        Check("going west, Monday's does not come a second time", engine.Due.Count == 0, clock.Local);
        clock.PassUntil(9);
        Check("and Tuesday's comes at nine by the new clock", engine.Due.Count == 1 && clock.Local == "Tue 09:00:00", clock.Local);
        engine.Answer(daily.Id);

        clock.PassUntil(8);
        clock.Fly(Delhi);
        Check("going east past nine o'clock, it is late and not lost", engine.Due.Single().Late > H(4), string.Join(" | ", engine.Due));
        engine.Answer(daily.Id);

        engine.StartTimer(M(20));
        clock.Fly(NewYork);
        clock.Pass(M(20));
        Check("a timer takes no notice of where it is", engine.Due.Count(d => !d.IsReminder) == 1);
    }

    private static void RestartChecks()
    {
        Console.WriteLine("Restarting");

        var clock = Monday();
        var engine = Engine(clock);
        engine.StartTimer(M(30), "Oven");
        engine.Put(new Reminder { Text = "Meeting", Time = new TimeOnly(11, 0), Date = new DateOnly(2027, 1, 11) });

        var later = clock.Restarted(M(10));
        var again = Engine(later, Reread(engine.Book));
        again.Look();
        Check("both are still there, and on time", again.Due.Count == 0 && later.Due is { } next && (next - later.UtcNow - M(20)).Duration() < TimeSpan.FromSeconds(1));

        later = clock.Restarted(H(3));
        again = Engine(later, Reread(engine.Book));
        again.Look();
        Check("what came due while Islet was closed is due now, and late", again.Due.Count == 2 && again.Due.All(d => d.Late >= H(2)), string.Join(" | ", again.Due));

        // Killed with the notice on the screen.
        var third = Engine(later, Reread(again.Book));
        third.Look();
        Check("and again if Islet was killed before it was answered", third.Due.Count == 2);
        third.Snooze(M(5), [.. third.Due.Select(d => d.Id)]);
        var fourth = later.Restarted(M(1));
        third = Engine(fourth, Reread(third.Book));
        third.Look();
        Check("a snooze survives a restart too", third.Due.Count == 0 && fourth.Due is not null);
        fourth.Pass(M(5));
        Check("and ends when it should", third.Due.Count == 2);

        var saves = 0;
        clock = Monday();
        engine = new TimerEngine(clock, clock, new Book(), _ => { saves++; return true; });
        engine.StartTimer(H(5));
        engine.Put(Daily(9));
        clock.Pass(H(4));
        Check("nothing is written while nothing happens", saves == 2, $"{saves}");
    }

    /// <summary>
    /// Everything at once in random order, against one rule: whatever was due and not answered
    /// is due, and nothing is due before its time.
    /// </summary>
    private static void MuddleChecks()
    {
        Console.WriteLine("Ten thousand things in random order");

        var random = new Random(20261224);
        var wrong = new List<string>();
        for (var round = 0; round < 100 && wrong.Count == 0; round++)
        {
            var clock = Monday(new[] { London, Delhi, NewYork }[round % 3]);
            var engine = Engine(clock);
            var truth = new Dictionary<Guid, TimeSpan>();
            var steps = new List<string>();

            for (var step = 0; step < 100; step++)
            {
                var what = random.Next(10);
                steps.Add($"{what}");
                switch (what)
                {
                    case 0 or 1:
                        var length = M(random.Next(1, 300));
                        truth[engine.StartTimer(length).Id] = clock.Elapsed + length;
                        break;
                    case 2:
                        clock.Sleep(M(random.Next(1, 600)), random.Next(2) == 0);
                        break;
                    case 3:
                        clock.SetWall(M(random.Next(-600, 600)));
                        break;
                    case 4:
                        clock.Fly(new[] { London, Delhi, NewYork }[random.Next(3)]);
                        break;
                    case 5 when engine.Due.Count > 0:
                        var answered = engine.Due[random.Next(engine.Due.Count)].Id;
                        engine.Answer(answered);
                        truth.Remove(answered);
                        break;
                    case 6 when engine.Due.Count > 0:
                        var snoozed = engine.Due[random.Next(engine.Due.Count)];
                        engine.Snooze(M(7), snoozed.Id);
                        if (!snoozed.IsReminder) truth[snoozed.Id] = clock.Elapsed + M(7);
                        break;
                    case 7:
                        engine.Put(Daily(random.Next(24), random.Next(60)));
                        break;
                    default:
                        clock.Pass(M(random.Next(1, 200)));
                        break;
                }

                var expected = truth.Where(t => t.Value <= clock.Elapsed).Select(t => t.Key).ToHashSet();
                var shown = engine.Due.Where(d => !d.IsReminder).Select(d => d.Id).ToHashSet();
                if (!expected.SetEquals(shown)) wrong.Add($"round {round}, after {string.Join(' ', steps)}: {expected.Count} due, {shown.Count} shown");
                if (clock.Due is { } alarm && alarm <= clock.UtcNow) wrong.Add($"round {round}: an alarm in the past");
                if (engine.Due.Any(d => d.DueUtc > clock.UtcNow && !d.IsReminder)) wrong.Add($"round {round}: due before its time");

                var copy = Engine(clock.Restarted(TimeSpan.Zero), Reread(engine.Book));
                copy.Look();
                if (copy.Due.Count != engine.Due.Count) wrong.Add($"round {round}, after {string.Join(' ', steps)}: {engine.Due.Count} due, {copy.Due.Count} after a restart");
                if (wrong.Count > 0) break;
            }
        }

        Check("timers end exactly when they should, and a restart at any point changes nothing", wrong.Count == 0, wrong.FirstOrDefault());
    }
}
