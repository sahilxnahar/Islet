// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Usage.Tests;

internal static partial class Checks
{
    private static readonly ProgramId Editor = new("editor.exe", "Editor");
    private static readonly ProgramId Browser = new("browser.exe", "Browser");
    private static readonly ProgramId Player = new("player.exe", "Player");

    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time");
    private static readonly TimeZoneInfo Delhi = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");

    /// <summary>A Monday.</summary>
    private static readonly DateOnly Monday = new(2027, 1, 11);

    private static TimeSpan M(double minutes) => TimeSpan.FromMinutes(minutes);

    private static TimeSpan H(double hours) => TimeSpan.FromHours(hours);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>A Monday at ten, on a computer that has never recorded anything.</summary>
    private static (UsageEngine Engine, FakeDesk Desk) Fresh(UsageOptions? options = null, Choices? choices = null, DateTime? utc = null, TimeZoneInfo? zone = null)
    {
        UsageStore.DeleteDays();
        var desk = new FakeDesk(utc ?? new DateTime(2027, 1, 11, 10, 0, 0), zone ?? London);
        return (new UsageEngine(desk, options ?? new UsageOptions(), choices ?? new Choices()), desk);
    }

    private static TimeSpan Spent(this DayRecord record, ProgramId program) => record.Programs.GetValueOrDefault(program.Key)?.Time ?? TimeSpan.Zero;

    private static TimeSpan Spent(this UsageEngine engine, ProgramId program) => engine.Current().Spent(program);

    private static DayRecord Stored(DateOnly day)
    {
        UsageStore.TryLoad(day, out var record);
        return record;
    }

    private static bool Is(this TimeSpan time, TimeSpan other) => (time - other).Duration() < TimeSpan.FromMilliseconds(5);

    /// <summary>That it is this long, and what it was if it is not.</summary>
    private static void Same(string what, TimeSpan saw, TimeSpan expected) => Check(what, saw.Is(expected), $"{saw}, not {expected}");

    private static void CountingChecks()
    {
        Console.WriteLine("Counting");

        var (engine, desk) = Fresh();
        Check("with nothing in front it counts nothing and waits for nothing", engine.Current().Programs.Count == 0 && !desk.IsWaiting);

        desk.Open(Editor);
        desk.Work(M(20));
        desk.Open(Browser);
        desk.Work(M(7));
        desk.Open(Editor);
        desk.Work(S(30));
        Same("each program gets the time it was in front", engine.Spent(Editor), M(20.5));
        Same("and no other time", engine.Spent(Browser), M(7));

        desk.Open(null);
        desk.Work(M(12));
        Same("the desktop is nobody's time", engine.Current().Total, M(27.5));

        desk.Open(Player);
        desk.Pop(Player);
        desk.Pop(Player);
        desk.Work(M(1));
        Same("the same program coming to the front again changes nothing", engine.Spent(Player), M(1));

        (engine, desk) = Fresh();
        desk.Open(Editor);
        desk.Work(H(8));
        Same("eight hours is eight hours", engine.Spent(Editor), H(8));
        Check("and it looked up about once in five minutes, not once a second", desk.Wakes is > 80 and < 200, $"{desk.Wakes} times");

        (engine, desk) = Fresh();
        desk.Open(Editor);
        desk.Work(M(2));
        desk.Pop(Browser, tells: false);
        desk.Work(M(60));
        Check("a change that Windows does not mention is found within minutes", engine.Spent(Browser) >= M(54), $"{engine.Spent(Browser)}");
    }

    private static void AwayChecks()
    {
        Console.WriteLine("Nobody there");

        var (engine, desk) = Fresh();
        desk.Open(Editor);
        desk.Work(M(10));
        desk.Rest(M(4));
        desk.Touch();
        desk.Work(M(1));
        Same("four minutes reading without a touch count", engine.Spent(Editor), M(15));

        desk.Rest(H(2));
        Same("two hours without one do not, from the last touch on", engine.Spent(Editor), M(15));
        Same("and none of it was ever written down", Stored(Monday).Spent(Editor), M(15));

        var wakes = desk.Wakes;
        desk.Rest(H(1));
        Check("while nobody is there it looks once a minute", desk.Wakes - wakes is >= 59 and <= 61, $"{desk.Wakes - wakes} in an hour");

        desk.Work(M(10));
        var back = engine.Spent(Editor) - M(15);
        Check("somebody who comes back to the same window is noticed within a minute", back >= M(9) && back <= M(10), $"{back} of 10 minutes");

        desk.Rest(H(1));
        desk.Open(Browser);
        desk.Work(M(3));
        Same("and at once if they change window", engine.Spent(Browser), M(3));

        (engine, desk) = Fresh();
        desk.Open(Editor);
        desk.Work(M(10));
        for (var n = 0; n < 20; n++)
        {
            desk.Rest(M(3));
            desk.Pop(n % 2 == 0 ? Browser : Editor);
        }

        Same("windows that come up by themselves are not somebody", engine.Current().Total, M(10));

        (engine, desk) = Fresh();
        desk.Open(Editor);
        desk.Rest(M(3));
        desk.Pop(Browser);
        desk.Rest(M(1));
        desk.Touch();
        desk.Work(M(1));
        Check("but if somebody is, each window gets its own part", engine.Spent(Editor).Is(M(3)) && engine.Spent(Browser).Is(M(2)), $"{engine.Spent(Editor)}, {engine.Spent(Browser)}");

        (engine, desk) = Fresh(new UsageOptions { AwayMinutes = 15 });
        desk.Open(Editor);
        desk.Rest(M(14));
        desk.Work(M(1));
        Same("a longer wait can be chosen", engine.Spent(Editor), M(15));

        (engine, desk) = Fresh();
        desk.Open(Player);
        desk.IsScreenHeldOn = true;
        desk.Rest(H(2));
        Same("a film nobody touches is not counted", engine.Spent(Player), TimeSpan.Zero);

        (engine, desk) = Fresh(new UsageOptions { CountWhileScreenHeldOn = true });
        desk.Open(Player);
        desk.IsScreenHeldOn = true;
        desk.Rest(H(2));
        Same("unless somebody asked for that", engine.Spent(Player), H(2));
        Check("which does not make it look more often", desk.Wakes < 50, $"{desk.Wakes} in two hours");
        desk.IsScreenHeldOn = false;
        desk.Rest(H(2));
        Check("and when the film ends it stops", engine.Spent(Player) <= H(2) + M(5), $"{engine.Spent(Player)}");
    }

    private static void AbsenceChecks()
    {
        Console.WriteLine("Locked, asleep, paused");

        foreach (var what in (Absence[])[Absence.Locked, Absence.SwitchedAway, Absence.Asleep, Absence.Paused])
        {
            var (engine, desk) = Fresh();
            desk.Open(Editor);
            desk.Work(M(12));
            desk.Rest(M(2));
            desk.Tell(what, true);
            Check($"{what}: it stops, saves, and waits for nothing", !desk.IsWaiting && Stored(Monday).Spent(Editor).Is(M(12)), $"{Stored(Monday).Spent(Editor)}");
            desk.Touch();
            desk.Work(H(3));
            Same($"{what}: nothing is counted, whoever types", engine.Current().Total, M(12));
            desk.Tell(what, false);
            desk.Work(M(5));
            Same($"{what}: and then it goes on", engine.Spent(Editor), M(17));
        }

        {
            var (engine, desk) = Fresh();
            desk.Open(Editor);
            desk.Work(M(5));
            desk.Tell(Absence.Locked, true);
            desk.Tell(Absence.Asleep, true);
            desk.Tell(Absence.Asleep, false);
            desk.Work(M(30));
            Same("awake but still locked is not back", engine.Current().Total, M(5));
            desk.Open(new ProgramId("other.exe", "Other"));
            desk.Work(M(1));
            Same("not even when a window comes up behind the lock", engine.Current().Total, M(5));
            desk.Tell(Absence.Locked, false);
            desk.Open(Editor);
            desk.Work(M(1));
            Same("unlocked is", engine.Spent(Editor), M(6));
        }

        {
            var (engine, desk) = Fresh();
            desk.Open(Editor);
            desk.Work(M(10));
            desk.Sleep(H(8));
            desk.Touch();
            desk.Work(M(6));
            Same("a night asleep is not counted", engine.Current().Total, M(16));

            // Not near a wake-up, where being woken late would give the sleep away by itself.
            desk.Sleep(M(2), late: true);
            desk.Touch();
            desk.Work(M(5));
            Same("nor two minutes that were only heard about afterwards", engine.Current().Total, M(21));
            desk.Sleep(H(3), late: true);
            desk.Touch();
            desk.Work(M(5));
            Same("nor three hours heard about afterwards", engine.Current().Total, M(26));
        }

        {
            var (engine, desk) = Fresh();
            desk.Open(Editor);
            desk.Work(M(10));
            desk.Sleep(H(9), tells: false);
            desk.Touch();
            desk.Work(M(5));
            var total = engine.Current().Total;
            Check("a night that Windows never mentions is not counted either", total <= M(15) && total >= M(9), $"{total}");
        }

        {
            var (engine, desk) = Fresh();
            desk.Open(Editor);
            desk.Work(M(10));
            desk.Tell(Absence.Asleep, true);
            desk.Open(Browser);
            desk.Work(M(10));
            Same("if it only says that it went to sleep, a window somebody opens is enough", engine.Spent(Browser), M(10));
        }

        {
            var (engine, desk) = Fresh(new UsageOptions { Paused = true });
            desk.Open(Editor);
            desk.Work(H(1));
            Check("paused before it began, it never looked", engine.Current().Programs.Count == 0 && desk.Wakes == 0 && !File.Exists(UsageStore.PathOf(Monday)));
        }
    }

    private static void MidnightChecks()
    {
        Console.WriteLine("Days");

        var (engine, desk) = Fresh(utc: new DateTime(2027, 1, 11, 23, 28, 0));
        desk.Open(Editor);
        desk.Work(H(1));

        // Not a multiple of five, so that one stretch between two looks has midnight in it.
        Same("the 32 minutes before midnight are that day's", Stored(Monday).Spent(Editor), M(32));
        Same("and the 28 after are the next day's", engine.Spent(Editor), M(28));
        Check("which is today", engine.Today == Monday.AddDays(1));

        desk.Tell(Absence.Locked, true);
        desk.Work(H(24));
        desk.Tell(Absence.Locked, false);
        Check("locked for a day, it wakes in the right one", engine.Today == Monday.AddDays(2) && engine.Current().Total == TimeSpan.Zero);

        (engine, desk) = Fresh(utc: new DateTime(2027, 1, 11, 18, 0, 0), zone: Delhi);
        desk.Open(Editor);
        desk.Work(H(1));
        Check("midnight is where the laptop is, not in Greenwich", Stored(Monday).Spent(Editor).Is(M(30)) && engine.Spent(Editor).Is(M(30)));
        desk.Fly(NewYork);
        desk.Work(H(1));
        engine.Dispose();
        Same("flown back a day, it goes on with that day", Stored(Monday).Spent(Editor), M(90));
        Same("and the other one is left as it was", Stored(Monday.AddDays(1)).Spent(Editor), M(30));

        // In Chile the clocks went forward at midnight, so that 8 September 2024 began at one.
        var chile = TimeZoneInfo.FindSystemTimeZoneById("Pacific SA Standard Time");
        (engine, desk) = Fresh(utc: new DateTime(2024, 9, 8, 3, 0, 0), zone: chile);
        desk.Open(Editor);
        desk.Work(H(2));
        engine.Dispose();
        var (before, after) = (Stored(new DateOnly(2024, 9, 7)).Spent(Editor), Stored(new DateOnly(2024, 9, 8)).Spent(Editor));
        Check("a midnight that does not exist is no trouble", before.Is(H(1)) && after.Is(H(1)), $"{before}, {after}");

        (engine, desk) = Fresh();
        desk.Open(Editor);
        desk.Work(M(20));
        desk.SetWall(H(3));
        desk.Work(M(20));
        Same("putting the clock right makes no time and loses none", engine.Spent(Editor), M(40));

        (engine, desk) = Fresh(new UsageOptions { KeepDays = 7 });
        for (var n = 1; n <= 20; n++) UsageStore.Save(Monday.AddDays(-n), Stored(Monday.AddDays(1)));
        File.WriteAllText(UsageStore.PathOf(Monday.AddDays(-15)) + ".unreadable", "x");
        engine.Dispose();
        engine = new UsageEngine(desk, new UsageOptions { KeepDays = 7 }, new Choices());
        Check("a week is kept and the rest is deleted, damaged files too",
            UsageStore.Days() is { Count: 6 } left && left[0] == Monday.AddDays(-6) && Directory.GetFiles(UsageStore.Folder).Length == 6, string.Join(' ', UsageStore.Days()));
        desk.Open(Editor);
        desk.Work(H(24));
        Check("and one more goes each midnight", UsageStore.Days()[0] == Monday.AddDays(-5), $"{UsageStore.Days()[0]}");
        engine.Dispose();
    }

    /// <summary>
    /// Thousands of things in random order, beside a tally kept second by second in the
    /// plainest way there is. Whatever is counted, somebody was there for.
    /// </summary>
    private static void RandomChecks()
    {
        Console.WriteLine("Anything in any order");

        ProgramId?[] programs = [Editor, Browser, Player, null];
        var worst = TimeSpan.Zero;
        var most = TimeSpan.Zero;
        string? wrong = null;

        for (var seed = 1; seed <= 40 && wrong is null; seed++)
        {
            var random = new Random(seed);
            var (engine, desk) = Fresh();
            var tally = new Dictionary<string, double>();
            var maybe = new Dictionary<string, double>();
            ProgramId? front = null;
            var absent = false;
            double quiet = 0;
            var returns = 0;

            void Second(bool touching)
            {
                if (!absent && front is { } p) maybe[p.Key] = maybe.GetValueOrDefault(p.Key) + 1;
                quiet++;
                if (touching) Touched();
            }

            void Touched()
            {
                if (quiet >= 300 && !absent) returns++;
                else foreach (var (key, time) in maybe) tally[key] = tally.GetValueOrDefault(key) + time;
                maybe.Clear();
                quiet = 0;
            }

            for (var step = 0; step < 250; step++)
            {
                switch (random.Next(8))
                {
                    case 0 or 1 or 2:
                        front = programs[random.Next(4)];
                        Touched();
                        desk.Open(front);
                        break;
                    case 3 or 4:
                        var work = random.Next(1, 1500);
                        desk.Work(S(work));
                        for (var n = 0; n < work; n++) Second(touching: true);
                        break;
                    case 5:
                        // Never near five minutes, where either answer would do.
                        var rest = random.Next(2) == 0 ? random.Next(1, 50) : random.Next(400, 5000);
                        desk.Rest(S(rest));
                        for (var n = 0; n < rest; n++) Second(touching: false);
                        break;
                    case 6:
                        front = programs[random.Next(4)];
                        desk.Pop(front);
                        break;
                    default:
                        maybe.Clear();
                        desk.Tell(Absence.Locked, true);
                        absent = true;
                        var gone = random.Next(1, 4000);
                        desk.Rest(S(gone));
                        desk.Touch();
                        desk.Tell(Absence.Locked, false);
                        absent = false;
                        quiet = 0;
                        break;
                }
            }

            engine.Dispose();
            var kept = new DayRecord();
            foreach (var day in UsageStore.Days()) kept.Add(Stored(day));

            // Rests add up to more than five minutes now and then; that is a return as well.
            var allowed = S(61 * (returns + 1));
            foreach (var p in (ProgramId[])[Editor, Browser, Player])
            {
                var over = kept.Spent(p) - S(tally.GetValueOrDefault(p.Key));
                if (over > most) most = over;
            }

            var under = S(tally.Values.Sum()) - kept.Total;
            if (under > worst) worst = under;
            if (most > S(1) || under > allowed) wrong = $"seed {seed}: over by {most}, under by {under} with {returns} returns";
        }

        Check("nothing is ever counted that the tally does not have", wrong is null, wrong);
        Console.WriteLine($"        (10,000 steps; over by {most.TotalSeconds:0.000} s at most, under by {worst.TotalMinutes:0.0} min at most in days of coming and going)");
    }

    private static void SavingChecks()
    {
        Console.WriteLine("Saving");

        var (engine, desk) = Fresh();
        desk.Open(Editor);
        var writes = 0;
        var last = DateTime.MinValue;
        var path = UsageStore.PathOf(Monday);
        var worst = TimeSpan.Zero;
        long largest = 0;
        for (var minute = 1; minute <= 120; minute++)
        {
            desk.Work(M(1));
            if (File.Exists(path) && Stored(Monday).Spent(Editor) is var kept)
            {
                var written = File.GetLastWriteTimeUtc(path);
                if (written != last) writes++;
                last = written;
                largest = Math.Max(largest, new FileInfo(path).Length);
                if (minute * M(1) - kept > worst) worst = minute * M(1) - kept;
            }

            // So that each write can be told from the one before by its time.
            Thread.Sleep(2);
        }

        Check("a crash at any minute loses five at most", worst <= M(5) + S(1), $"{worst}");
        Check("for about one write in five minutes", writes is >= 20 and <= 26, $"{writes} in two hours");
        Check("each of them small", largest < 1500, $"{largest} bytes");
        var many = new DayRecord();
        for (var n = 0; n < 40; n++) many.Add(new ProgramId($"someprogram{n}.exe", $"Some Program With A Name {n}"), M(n * 1.2345));
        UsageStore.Save(Monday.AddDays(5), many);
        var size = new FileInfo(UsageStore.PathOf(Monday.AddDays(5))).Length;
        Check("on a day with forty apps too", size < 5000, $"{size} bytes");
        Console.WriteLine($"        ({largest} bytes with one app, {size} with forty; {desk.Wakes} wake-ups in two hours)");

        var before = File.GetLastWriteTimeUtc(path);
        desk.Rest(H(3));
        var rested = File.GetLastWriteTimeUtc(path);
        desk.Rest(H(3));
        Check("with nobody there nothing is written", rested == File.GetLastWriteTimeUtc(path) && rested >= before);

        var total = engine.Spent(Editor);
        engine.Dispose();
        Check("closed, it lets go of Windows", desk is { Disposed: true, IsWaiting: false });
        engine = new UsageEngine(desk, new UsageOptions(), new Choices());
        Same("and started again it goes on from there", engine.Spent(Editor), total);

        // Somebody's backup program has hold of the file when it starts.
        engine.Dispose();
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            engine = new UsageEngine(desk, new UsageOptions(), new Choices());
            desk.Open(Editor);
            desk.Work(M(12));
            Check("a file that cannot be opened is not written over", engine.SaveFailed);
        }

        desk.Work(M(6));
        Check("and what was in it is added when it can be", Stored(Monday).Spent(Editor) >= total + M(12) && !engine.SaveFailed, $"{Stored(Monday).Spent(Editor)}");
        engine.Dispose();

        File.WriteAllText(path, "nonsense");
        engine = new UsageEngine(desk, new UsageOptions(), new Choices());
        desk.Open(Editor);
        desk.Work(M(6));
        Check("a damaged file is set aside and the day begins again", File.Exists(path + ".unreadable") && Stored(Monday).Spent(Editor) >= M(5) && !engine.SaveFailed);
        engine.Dispose();
    }

    private static void LimitChecks()
    {
        Console.WriteLine("Limits");

        var choices = new Choices { Limits = { [Player.Key] = 30 } };
        var (engine, desk) = Fresh(choices: choices);
        var said = new List<(ProgramId Program, TimeSpan At)>();
        engine.LimitReached += (program, _) => said.Add((program, engine.Current().Spent(program)));

        desk.Open(Player);
        desk.Work(M(20));
        desk.Open(Editor);
        desk.Work(H(1));
        Check("nothing is said before the limit", said.Count == 0);
        desk.Open(Player);
        desk.Work(M(9));
        Check("nor a minute short of it", said.Count == 0);
        desk.Work(M(2));
        Check("it is said when it is reached, to the second", said.Count == 1 && said[0].Program == Player && said[0].At >= M(30) && said[0].At < M(30) + S(2), said.Count > 0 ? $"{said[0].At}" : "never");
        desk.Work(H(2));
        desk.Open(Editor);
        desk.Open(Player);
        Check("once, and the program goes on being counted", said.Count == 1 && engine.Spent(Player) > H(2));

        engine.Dispose();
        engine = new UsageEngine(desk, new UsageOptions(), choices);
        engine.LimitReached += (program, _) => said.Add((program, default));
        desk.Work(M(10));
        Check("not again after a restart", said.Count == 1);
        choices.Limits[Player.Key] = 180;
        engine.LimitChanged(Player.Key);
        desk.Work(M(30));
        Check("a higher limit is a new one", said.Count == 2, $"{said.Count}");
        desk.Work(H(14));
        Check("and tomorrow it starts from nothing", said.Count == 3 && engine.Today == Monday.AddDays(1), $"{said.Count}, {engine.Today}");
        engine.Dispose();

        (engine, desk) = Fresh(choices: choices);
        said.Clear();
        choices.Limits[Player.Key] = 30;
        engine.LimitReached += (program, _) => said.Add((program, default));
        desk.IsDoNotDisturb = true;
        desk.Open(Player);
        desk.Work(M(50));
        Check("it waits for Do Not Disturb to end, without asking all the time", said.Count == 0 && desk.Wakes < 40, $"{said.Count}, {desk.Wakes} times");
        desk.IsDoNotDisturb = false;
        desk.Work(M(6));
        Check("and is said then", said.Count == 1);
        engine.Dispose();

        (engine, desk) = Fresh(choices: choices);
        said.Clear();
        engine.LimitReached += (program, _) => said.Add((program, default));
        desk.Open(Player);
        desk.Work(M(20));
        desk.Rest(H(3));
        Check("time with nobody there does not use it up", said.Count == 0);
        engine.Dispose();
    }

    private static void NameChecks()
    {
        Console.WriteLine("Which program");

        var names = new ProgramNames();
        Check("only the file name is kept, never the folder with somebody's name in it",
            names.Of(@"C:\Users\Somebody\AppData\Local\Thing\Thing.exe") is { Key: "thing.exe", Name: "Thing" });
        Check("parts of Windows are nobody's time", names.Of(@"C:\Windows\SystemApps\LockApp.exe") is null && names.Of(@"C:\x\SearchHost.exe") is null && names.Of("") is null);
        var notepad = names.Of(Path.Combine(Environment.SystemDirectory, "cmd.exe"));
        Check("a program is called what it calls itself", notepad is { Key: "cmd.exe", Name.Length: > 5 }, $"{notepad}");
        Check("a name is one short line", ProgramNames.Tidy("A\r\nB" + new string('x', 200), "a.exe") is { Length: ProgramNames.LongestName + 1 } tidy && !tidy.Contains('\n'));
        Check("typed names are understood", ProgramNames.KeyOf(" \"C:\\A b\\Chrome.EXE\" ") == "chrome.exe" && ProgramNames.KeyOf("a<b") is null && ProgramNames.KeyOf("  ") is null);

        CheckLength("nothing", 0);
        CheckLength("under a minute", 59);
        CheckLength("1 min", 119);
        CheckLength("2 h", 7200);
        CheckLength("2 h 5 min", 7510);

        static void CheckLength(string says, int seconds) => Check($"{seconds} s is \"{says}\"", Wording.Length(S(seconds)) == says, Wording.Length(S(seconds)));
    }

    private static void PrivacyChecks()
    {
        Console.WriteLine("What is on the disk");

        var secret = new ProgramId("secretthing.exe", "Secret Thing");
        var hidden = new ProgramId("hiddenthing.exe", "Hidden Thing");
        var choices = new Choices { LeftOut = { [hidden.Key] = hidden.Name }, Limits = { [secret.Key] = 5 } };
        UsageStore.Save(choices);
        new UsageOptions { KeepDays = 90 }.Save();
        var (engine, desk) = Fresh(choices: choices);
        desk.Open(secret);
        desk.Work(M(20));
        desk.Open(hidden);
        desk.Work(M(20));
        Same("an app that is left out is not counted", engine.Current().Total, M(20));
        engine.Dispose();
        Check("nor written down", !Stored(Monday).Programs.ContainsKey(hidden.Key));

        var loose = new List<string>();
        foreach (var file in Directory.GetFiles(Log.Directory, "*", SearchOption.AllDirectories))
        {
            var bytes = File.ReadAllBytes(file);
            var text = System.Text.Encoding.UTF8.GetString(bytes) + System.Text.Encoding.Unicode.GetString(bytes);
            if (text.Contains("secret", StringComparison.OrdinalIgnoreCase) || text.Contains("hidden", StringComparison.OrdinalIgnoreCase)) loose.Add(Path.GetFileName(file));
        }

        Check("no program can be read in any file: not the record, the lists, the settings or the log", loose.Count == 0, string.Join(' ', loose));
        Check("everything about programs is in one folder", Directory.GetFiles(UsageStore.Folder).Length == 2, string.Join(' ', Directory.GetFiles(UsageStore.Folder).Select(Path.GetFileName)));
        Check("and it can be read back", Stored(Monday).Spent(secret).Is(M(20)) && UsageStore.LoadChoices() is { LeftOut.Count: 1, Limits.Count: 1 });

        File.WriteAllText(UsageOptions.FilePath, "{ broken");
        Check("settings that cannot be read mean paused, in case that is what they said", UsageOptions.Load().Paused);
        Check("odd ones are put right", UsageOptions.Parse("""{ "KeepDays": -3, "AwayMinutes": 0 }""") is { KeepDays: 1, AwayMinutes: 1 });
        File.Delete(UsageOptions.FilePath);
        File.Delete(UsageOptions.FilePath + ".bak");
        File.Delete(Path.Combine(UsageStore.Folder, "choices.dat"));
    }

    private static void ForgettingChecks()
    {
        Console.WriteLine("Forgetting");

        var (engine, desk) = Fresh();
        UsageStore.Save(Monday.AddDays(-1), new DayRecord { Programs = { [Player.Key] = new ProgramTime { Name = "Player", Seconds = 60 } } });
        File.WriteAllText(UsageStore.PathOf(Monday.AddDays(-2)) + ".unreadable", "x");
        File.WriteAllText(UsageStore.PathOf(Monday) + ".tmp", "x");
        desk.Open(Editor);
        desk.Work(M(20));
        UsageStore.Save(new Choices { LeftOut = { ["a.exe"] = "A" } });
        Check("deleting says that it worked", UsageStore.DeleteDays());
        engine.ForgetEverything();
        Check("nothing is left but the lists, whatever state a file was in",
            Directory.GetFiles(UsageStore.Folder).Select(Path.GetFileName).SequenceEqual(["choices.dat"]) && engine.Current().Programs.Count == 0);
        desk.Work(M(2));
        engine.Dispose();
        Same("and nothing comes back but what is new", Stored(Monday).Total, M(2));

        using (File.Open(UsageStore.PathOf(Monday), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Check("a file that will not go is owned up to", !UsageStore.DeleteDays());
        }

        File.Delete(Path.Combine(UsageStore.Folder, "choices.dat"));
        UsageStore.DeleteDays();
    }
}
