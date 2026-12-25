// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using Islet.Core;
using Islet.Modules.Timers.Tests;

namespace Islet.Modules.Planner.Tests;

internal static partial class Checks
{
    /// <summary>A list with a pretend clock, and a pretend disk that remembers what it was given.</summary>
    private sealed class Rig : IDisposable
    {
        internal readonly FakeClock Clock;
        internal readonly TodoEngine Engine;
        internal readonly List<string> Said = [];
        internal int Saves;
        internal bool DiskFull;
        internal string Disk;

        internal Rig(FakeClock clock, string? disk = null, TimeOnly? morning = null, bool saysDays = true)
        {
            Clock = clock;
            Disk = disk ?? "{}";
            Engine = new TodoEngine(clock, clock, TodoFile.Parse(Disk), book =>
            {
                Saves++;
                if (DiskFull) return false;
                Disk = TodoFile.ToJson(book);
                return true;
            }, () => saysDays ? morning ?? new TimeOnly(9, 0) : null);
            Engine.Rang += () =>
            {
                foreach (var due in Engine.Due.Where(d => !Said.Contains(Name(d)))) Said.Add(Name(due));
            };
            Engine.Look();

            string Name(DueTodo d) => $"{d.Text} {d.Day:ddd}{(d.IsLate ? " late" : "")}{(d.Missed > 0 ? $" missed {d.Missed}" : "")} @{Local}";
        }

        internal string Local => TimeZoneInfo.ConvertTimeFromUtc(Clock.UtcNow, Clock.Zone).ToString("ddd HH:mm", CultureInfo.InvariantCulture);

        internal Todo Add(string typed)
        {
            var r = Sentences.Read(typed, Clock.UtcNow, Clock.Zone, British)!;
            if (!r.IsCertain) throw new InvalidOperationException($"{typed}: {r.Doubt}");
            return Engine.Add(r);
        }

        internal string SaidAll => string.Join("; ", Said.Select(s => s));

        internal string Today => string.Join(", ", Engine.ForToday().Select(t => t.Text));

        internal Rig Restart(TimeSpan after)
        {
            Dispose();
            return new Rig(Clock.Restarted(after), Disk);
        }

        public void Dispose() => Engine.Dispose();
    }

    private static Rig At(int hour, int minute = 0, TimeZoneInfo? zone = null, int day = 1, int month = 7) =>
        new(new FakeClock(Moments.ToUtc(new DateOnly(2026, month, day), new TimeOnly(hour, minute), zone ?? London), zone ?? London));

    private static void RepeatChecks()
    {
        static string Days(Repeat repeat, DateOnly from, int count)
        {
            var days = new List<DateOnly> { repeat.OnOrAfter(from) };
            while (days.Count < count) days.Add(repeat.NextAfter(days[^1]));
            return string.Join(" ", days.Select(d => d.ToString("d/M", CultureInfo.InvariantCulture)));
        }

        Same("the 31st of every month", "31/1 28/2 31/3 30/4 31/5", Days(new Repeat(Every.Month, Day: 31), new DateOnly(2026, 1, 5), 5));
        Same("the 30th, over a leap February", "30/1 29/2 30/3", Days(new Repeat(Every.Month, Day: 30), new DateOnly(2028, 1, 5), 3));
        Same("the 29th of February every year", "28/2 29/2 28/2", Days(new Repeat(Every.Year, Day: 29, Month: 2), new DateOnly(2027, 1, 1), 3));
        Same("Mondays and Thursdays", "2/7 6/7 9/7 13/7", Days(new Repeat(Every.Week, Weekdays.Monday | Weekdays.Thursday), new DateOnly(2026, 7, 1), 4));
        Same("weekdays, over a weekend", "3/7 6/7 7/7", Days(new Repeat(Every.Week, Weekdays.Workdays), new DateOnly(2026, 7, 3), 3));

        var random = new Random(7);
        var wrong = 0;
        for (var n = 0; n < 20_000; n++)
        {
            var repeat = random.Next(4) switch
            {
                0 => new Repeat(Every.Day),
                1 => new Repeat(Every.Week, (Weekdays)random.Next(1, 128)),
                2 => new Repeat(Every.Month, Day: random.Next(1, 32)),
                _ => new Repeat(Every.Year, Day: random.Next(1, 30), Month: random.Next(1, 13)),
            };
            var day = new DateOnly(2024, 1, 1).AddDays(random.Next(3000));
            if (!repeat.IsSound || repeat.NextAfter(day) <= day || repeat.OnOrAfter(day) < day || repeat.OnOrAfter(repeat.NextAfter(day)) != repeat.NextAfter(day)) wrong++;
        }

        Check("the next one is always later, and is itself one of them", wrong == 0, $"{wrong}");
        Check("a repeat no calendar has is not one", !new Repeat(Every.Week).IsSound && !new Repeat(Every.Month, Day: 32).IsSound && !new Repeat((Every)9).IsSound);
    }

    private static void ListChecks()
    {
        using var rig = At(10);
        var milk = rig.Add("buy milk");
        var bank = rig.Add("call the bank tomorrow 4pm");
        rig.Add("send the report friday");
        var plants = rig.Add("water the plants today");
        var post = rig.Add("post office");

        Same("today is what is for today and what has no day, in the order added", "buy milk, water the plants, post office", rig.Today);
        Same("later goes by the day", "call the bank, send the report", string.Join(", ", rig.Engine.ForLater().Select(t => t.Text)));

        rig.Engine.Move(post.Id, milk.Id);
        Same("moved up to the top", "post office, buy milk, water the plants", rig.Today);
        rig.Engine.Move(post.Id, plants.Id);
        Same("and down to the bottom", "buy milk, water the plants, post office", rig.Today);
        Check("onto itself is no move", !rig.Engine.Move(post.Id, post.Id) && !rig.Engine.Move(Guid.NewGuid(), post.Id));

        rig.Engine.Tick(milk.Id);
        Same("ticked off is not for today", "water the plants, post office", rig.Today);
        Same("and is done", "buy milk", string.Join(", ", rig.Engine.Done().Select(t => t.Text)));
        rig.Engine.Untick(milk.Id);
        Same("unticked it is where it was", "buy milk, water the plants, post office", rig.Today);

        rig.Engine.Change(bank.Id, Read("\"ring the bank\" today at 17:00")!);
        Same("changed, it keeps its place", "buy milk, ring the bank, water the plants, post office", rig.Today);

        using var again = rig.Restart(TimeSpan.FromMinutes(1));
        Same("after a restart it is the same list", "buy milk, ring the bank, water the plants, post office", again.Today);

        // Tomorrow comes.
        again.Clock.PassUntil(0, 1);
        again.Engine.Look();
        Same("what was not done yesterday is still for today", "buy milk, ring the bank, water the plants, post office", again.Today);

        using var many = At(10);
        for (var n = 0; n < TodoBook.MostDone + 20; n++)
        {
            many.Engine.Tick(many.Add($"x{n}").Id);
            many.Clock.Pass(TimeSpan.FromSeconds(1));
        }

        Check($"no more than {TodoBook.MostDone} that are done are kept, the newest", many.Engine.Done().Count == TodoBook.MostDone && many.Engine.Done()[0].Text == $"x{TodoBook.MostDone + 19}");

        using var calendar = At(10);
        calendar.Add("bins every monday");
        calendar.Add("rent 31 july");
        static DateOnly July(int day) => new(2026, 7, day);
        Check("the calendar has one that repeats on each of its days", calendar.Engine.On(July(6)).Count == 1 && calendar.Engine.On(July(27)).Count == 1 && calendar.Engine.On(July(7)).Count == 0);
        Check("and one that does not on its own", calendar.Engine.On(July(31)).Count == 1 && calendar.Engine.On(new DateOnly(2026, 8, 31)).Count == 1);
    }

    private static void DueChecks()
    {
        using var rig = At(10);
        Check("with nothing set, no alarm and nothing listened to", rig.Clock.Due is null && !rig.Clock.Listening);
        var milk = rig.Add("buy milk");
        Check("nor with only things that have no day", rig.Clock.Due is null && !rig.Clock.Listening);

        var bank = rig.Add("call the bank at 16:00");
        Check("one alarm for four o'clock", rig.Engine.NextUtc == Ten.AddHours(6) && rig.Clock.Listening, $"{rig.Engine.NextUtc:u}");
        rig.Clock.PassUntil(15, 59);
        Check("nothing at one minute to", rig.Engine.Due.Count == 0);
        rig.Clock.PassUntil(16, 0);
        Same("said at four, on time", "call the bank Wed @Wed 16:00", rig.SaidAll);
        Check("and it was on the disk as said before it was said", rig.Disk.Contains("\"Said\": true", StringComparison.Ordinal));
        Check("then nothing is waited for", rig.Clock.Due is null && !rig.Clock.Listening);

        using (var again = rig.Restart(TimeSpan.FromMinutes(5)))
        {
            Check("a restart does not say it again", again.Said.Count == 0 && again.Today.Contains("call the bank", StringComparison.Ordinal), again.SaidAll);
            again.Clock.SetWall(TimeSpan.FromHours(-3));
            again.Clock.Pass(TimeSpan.FromHours(5));
            Check("nor does a clock that is put back", again.Said.Count == 0, again.SaidAll);
        }

        // Answers.
        using var answers = At(10);
        var one = answers.Add("one at 11:00");
        var two = answers.Add("two at 11:00");
        var three = answers.Add("three at 11:00");
        answers.Clock.PassUntil(11, 0);
        Check("three at once are said together", answers.Engine.Due.Count == 3 && answers.Clock.Rings == 1);
        answers.Engine.Snooze(TimeSpan.FromMinutes(10), one.Id);
        answers.Engine.Close(two.Id);
        answers.Engine.Tick(three.Id);
        Check("each answer takes its own away", answers.Engine.Due.Count == 0);
        Same("closed and put off are still on the list, ticked is not", "one, two", answers.Today);
        answers.Clock.PassUntil(11, 9);
        Check("not after nine minutes", answers.Engine.Due.Count == 0);
        answers.Clock.PassUntil(11, 10);
        Check("again after ten, and not called late", answers.Engine.Due is [{ Text: "one", IsLate: false }]);
        answers.Engine.Delete(one.Id);
        Check("deleted, it is off the notice too", answers.Engine.Due.Count == 0);

        // A day and no time.
        using var days = At(8);
        days.Add("whole day today");
        days.Clock.PassUntil(9, 0);
        Same("a to-do for today is said at nine", "whole day Wed @Wed 09:00", days.SaidAll);
        days.Said.Clear();
        days.Add("written at nine today");
        days.Clock.PassUntil(23, 0);
        Check("one written down after nine is not said back", days.Said.Count == 0, days.SaidAll);

        using var never = new Rig(new FakeClock(Ten.AddHours(-2), London), saysDays: false);
        never.Add("whole day today");
        never.Add("bins every day");
        never.Clock.Pass(TimeSpan.FromDays(3));
        never.Engine.Look();
        Check("never, if that is what somebody chose, and then no alarm", never.Said.Count == 0 && never.Clock.Rings == 0, never.SaidAll);
        Same("they are on the list all the same", "whole day, bins", never.Today);

        // One that repeats.
        using var repeats = At(10);
        var stretch = repeats.Add("stretch every day at 15:00");
        repeats.Clock.PassUntil(15, 0);
        repeats.Engine.Tick(stretch.Id);
        Check("ticked, it moves to tomorrow and leaves one that is done", repeats.Engine.ForLater() is [{ Day.Day: 2 }] && repeats.Engine.Done() is [{ Repeat: null, Day.Day: 1 }]);
        repeats.Clock.PassUntil(15, 0);
        repeats.Clock.PassUntil(15, 0);
        repeats.Clock.PassUntil(15, 0);
        Same("left alone it says how often", "stretch Wed @Wed 15:00; stretch Thu @Thu 15:00; stretch Fri missed 1 @Fri 15:00; stretch Sat missed 2 @Sat 15:00", repeats.SaidAll);
        Check("and is on the list once", repeats.Engine.ForToday().Count == 1 && repeats.Engine.Due.Count == 1);
        repeats.Clock.PassUntil(10, 0);
        repeats.Engine.Tick(stretch.Id);
        Check("done the next morning, today's is still to come", repeats.Engine.ForToday() is [{ Day.Day: 5, Missed: 0 }], $"{repeats.Engine.Book.Find(stretch.Id)}");

        using var early = At(10);
        var bins = early.Add("bins every friday");
        early.Engine.Tick(bins.Id);
        Check("done before its day, it moves on a week", early.Engine.Book.Find(bins.Id) is { Day.Day: 10 });

        // A disk that is full.
        using var full = At(10);
        full.DiskFull = true;
        full.Add("x at 11:00");
        Check("a change that could not be saved is known", full.Engine.SaveFailed);
        full.DiskFull = false;
        full.Clock.PassUntil(11, 0);
        Check("and the next one that can be puts that right", !full.Engine.SaveFailed && full.Said.Count == 1);
        _ = milk;
        _ = bank;
    }

    private static void SleepChecks()
    {
        using var rig = At(15);
        rig.Add("call the bank at 16:00");
        rig.Clock.Sleep(TimeSpan.FromHours(3));
        Same("asleep at four, it is said late on waking", "call the bank Wed late @Wed 18:00", rig.SaidAll);

        using var off = At(15);
        off.Add("call the bank at 16:00");
        off.Add("pay rent tomorrow");
        off.Add("bins every day at 07:00");
        using (var on = off.Restart(TimeSpan.FromDays(2)))
        {
            Same("off for two days, each is said once and late", "call the bank Wed late @Fri 15:00; pay rent Thu late @Fri 15:00; bins Fri late missed 1 @Fri 15:00", on.SaidAll);
            using var more = on.Restart(TimeSpan.FromMinutes(1));
            Check("and not again at the next start", more.Said.Count == 0, more.SaidAll);
        }

        using var morning = At(8);
        morning.Add("pay rent today");
        morning.Clock.Sleep(TimeSpan.FromHours(3));
        Same("a to-do for the day is not late at eleven", "pay rent Wed @Wed 11:00", morning.SaidAll);

        using var years = At(8);
        years.Add("bins every day");
        using var back = years.Restart(TimeSpan.FromDays(3000));
        back.Clock.PassUntil(9, 0);
        Check("years later it is said once", back.Said.Count == 1 && back.Engine.Book.Items[0].Missed == 3000, back.SaidAll);

        // Wherever the laptop is, four o'clock is four o'clock.
        using var fly = At(10);
        fly.Add("call the bank at 16:00");
        fly.Clock.Fly(NewYork);
        fly.Clock.PassUntil(15, 59);
        Check("after a flight it waits for four o'clock there", fly.Said.Count == 0);
        fly.Clock.PassUntil(16, 0);
        Same("and is on time", "call the bank Wed @Wed 16:00", fly.SaidAll);

        using var east = At(10);
        east.Add("call the bank at 14:00");
        east.Clock.Fly(Kolkata);
        Same("flown past it, it is said late", "call the bank Wed late @Wed 14:30", east.SaidAll);
    }

    private static void DaylightChecks()
    {
        // The clocks go forward in London at one in the morning on 29 March 2026: half past one never happens.
        using var spring = At(22, day: 28, month: 3);
        spring.Add("feed the cat 29 March at 01:30");
        spring.Clock.Pass(TimeSpan.FromHours(6));
        Same("in the hour that never happens it is an hour on", "feed the cat Sun @Sun 02:30", spring.SaidAll);

        // And back at two on 25 October: half past one happens twice.
        using var autumn = At(22, day: 24, month: 10);
        autumn.Add("feed the cat 25 October at 01:30");
        autumn.Clock.Pass(TimeSpan.FromHours(8));
        Same("in the hour that happens twice it is said the first time only", "feed the cat Sun @Sun 01:30", autumn.SaidAll);

        foreach (var (what, month, day) in new[] { ("forward", 3, 28), ("back", 10, 24) })
        {
            using var daily = At(12, day: day, month: month);
            daily.Add("stretch every day at 09:00");
            daily.Clock.Pass(TimeSpan.FromHours(70));
            Check($"nine o'clock is nine o'clock when the clocks go {what}", daily.Said.Count == 3 && daily.Said.All(s => s.EndsWith("09:00", StringComparison.Ordinal)), daily.SaidAll);
        }

        using var cake = At(0, 10, day: 25, month: 10);
        cake.Clock.Pass(TimeSpan.FromMinutes(60));
        var oven = cake.Add("cake in 60 minutes");
        cake.Clock.Pass(TimeSpan.FromMinutes(59));
        Check("sixty minutes across the change are not fifty-nine", cake.Said.Count == 0, cake.SaidAll);
        cake.Clock.Pass(TimeSpan.FromMinutes(1));
        Check("but sixty", cake.Said.Count == 1, $"{oven}");
    }

    private static void UndoChecks()
    {
        using var rig = At(10);
        var a = rig.Add("a");
        var b = rig.Add("b at 15:00");
        rig.Add("c");
        Check("nothing to undo at first", rig.Engine.CanUndo is null && !rig.Engine.Undo());

        rig.Engine.Delete(b.Id);
        rig.Add("d");
        Same("deleted", "a, c, d", rig.Today);
        Check("with no alarm for it", rig.Clock.Due is null);
        rig.Engine.Undo();
        Same("put back where it was, and what was added since is still there", "a, b, c, d", rig.Today);
        Check("with its alarm", rig.Clock.Due is not null);

        rig.Engine.Tick(a.Id);
        rig.Engine.Tick(b.Id);
        rig.Engine.ClearDone();
        Check("what is done is cleared", rig.Engine.Done().Count == 0);
        rig.Engine.Undo();
        Check("and comes back", rig.Engine.Done().Count == 2);
        rig.Engine.Undo();
        rig.Engine.Undo();
        Same("and each tick is undone in turn", "a, b, c, d", rig.Today);

        var daily = rig.Add("stretch every day");
        var before = rig.Engine.Book.Find(daily.Id);
        rig.Engine.Tick(daily.Id);
        rig.Engine.Undo();
        Check("a tick on one that repeats is undone whole", rig.Engine.Done().Count == 0 && rig.Engine.Book.Find(daily.Id) == before);

        rig.Engine.Change(a.Id, Read("z")!);
        rig.Engine.Undo();
        Same("a change is undone", "a, b, c, d, stretch", rig.Today);

        rig.Engine.Delete(b.Id);
        rig.Clock.PassUntil(18, 0);
        Check("deleted, it says nothing at three", rig.Said.Count == 0);
        rig.Engine.Undo();
        Same("put back at six, it says it is late", "b Wed late @Wed 18:00", rig.SaidAll);

        using var again = rig.Restart(TimeSpan.Zero);
        Check("what was deleted is not on the disk to be undone after a restart", again.Engine.CanUndo is null);
    }

    private static void FileChecks()
    {
        var folder = Path.GetDirectoryName(TodoFile.FilePath)!;
        Check("the checks use a folder of their own", !folder.Contains("Roaming\\Islet", StringComparison.OrdinalIgnoreCase) && folder == Log.Directory, folder);
        Directory.CreateDirectory(folder);
        void Clean()
        {
            foreach (var file in Directory.GetFiles(folder, "todos.json*")) File.Delete(file);
        }

        static TodoBook Book(params string[] texts) => new() { Items = [.. texts.Select(t => new Todo { Text = t })] };
        string[] Files() => [.. Directory.GetFiles(folder, "todos.json*").Select(f => Path.GetFileName(f)!).Order()];
        string Text(TodoBook? book) => book is null ? "null" : string.Join(",", book.Items.Select(t => t.Text));

        Clean();
        var kept = TodoFile.Open();
        Check("no file is nothing", kept.Load() is null && kept.Outcome == Loaded.Nothing);
        Check("an empty list makes no file", kept.Save(new TodoBook()) && Files().Length == 0);

        var full = new Todo { Text = "pay \"rent\" 😀", Day = new DateOnly(2026, 7, 31), Time = new TimeOnly(0, 0), Repeat = new Repeat(Every.Week, Weekdays.Monday | Weekdays.Thursday), Missed = 2, AgainUtc = Ten, Said = true };
        kept.Save(new TodoBook { Items = [full] });
        Check("everything comes back as it was", TodoFile.Open().Load()!.Items is [var read] && read == full, File.ReadAllText(TodoFile.FilePath));

        kept.Save(Book("one"));
        kept.Save(Book("one", "two"));
        foreach (var damage in new[] { "", "{", "null", "[]", "{\"Items\": 5}", "\0\0\0\0", "{\"Items\":[{\"Day\":\"2026-02-30\"}]}" })
        {
            File.WriteAllText(TodoFile.FilePath, damage);
            var file = TodoFile.Open();
            var book = file.Load();
            var aside = file.SetAsideAs is { } name && File.ReadAllText(Path.Combine(folder, name)) == damage;
            Check($"damaged as {(damage.Length == 0 ? "an empty file" : damage.Replace('\0', '0'))}: the copy before it is read, and the damaged one kept", file.Outcome == Loaded.Older && Text(book) == "one" && aside, $"{file.Outcome} {Text(book)} {file.SetAsideAs}");
            File.WriteAllText(TodoFile.FilePath, "x");
            File.Delete(TodoFile.FilePath);
        }

        Check("each under a name of its own, none written over", Files().Count(f => f.Contains("unreadable", StringComparison.Ordinal)) == 7, string.Join(" ", Files()));

        Clean();
        File.WriteAllText(TodoFile.FilePath, "{broken one");
        File.WriteAllText(TodoFile.FilePath + ".bak", "{broken two");
        var both = TodoFile.Open();
        Check("both damaged: an empty list, and it says so", both.Load() is null && both.Outcome == Loaded.Damaged);
        both.Save(Book("new"));
        both.Save(Book("new", "newer"));
        Check("both are still there after two saves", File.ReadAllText(TodoFile.FilePath + ".unreadable") == "{broken one" && File.ReadAllText(TodoFile.FilePath + ".unreadable-2") == "{broken two", string.Join(" ", Files()));

        Clean();
        kept.Save(Book("precious"));
        using (new FileStream(TodoFile.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var locked = TodoFile.Open();
            Check("open in something else is not damaged", locked.Load() is null && locked.Outcome == Loaded.Locked && Files().Length == 1);
            Check("and nothing is saved over it", !locked.Save(Book("empty")) && !locked.Save(new TodoBook()));
        }

        var free = TodoFile.Open();
        Check("free again, it is read", Text(free.Load()) == "precious");
        Check("a list that becomes empty leaves no file and no copy", free.Save(new TodoBook()) && Files().Length == 0, string.Join(" ", Files()));

        var tidy = TodoFile.Parse("""{"Items":[null,{"Id":"11111111-1111-1111-1111-111111111111","Text":null,"Time":"10:00","Repeat":{"Every":"Week"}},{"Id":"11111111-1111-1111-1111-111111111111","Text":"b","Day":"2026-07-01","Missed":-3}],"More":1}""");
        Check("a file somebody edited is made sense of", tidy.Items is [{ Text: "", Time: null, Repeat: null }, { Text: "b", Missed: 0 }] && tidy.Items[0].Id != tidy.Items[1].Id);

        foreach (var text in new[] { "{}", "{\"MorningMinutes\":null}", "{\"MorningMinutes\":99999,\"Calendars\":[null,\"a\",\"A\",\"\"]}" })
        {
            var options = PlannerOptions.Parse(text);
            Check($"choices {text}", text.Length switch { 2 => options.Morning == new TimeOnly(9, 0), < 30 => options.Morning is null, _ => options.Morning == new TimeOnly(23, 59) && options.Calendars.Count == 1 });
        }

        var log = File.Exists(Log.FilePath) ? File.ReadAllText(Log.FilePath) : "";
        Check("nothing anybody wrote is in the log", log.Contains("planner:", StringComparison.Ordinal) && !log.Contains("precious", StringComparison.Ordinal) && !log.Contains("broken", StringComparison.Ordinal));
        Clean();
    }
}
