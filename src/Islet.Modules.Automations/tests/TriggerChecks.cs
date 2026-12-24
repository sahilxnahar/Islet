// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Automations.Tests;

/// <summary>What sets a rule off, and what does not.</summary>
internal static partial class Checks
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private static void NothingChecks()
    {
        using var bench = new Bench();
        Is("with no rules it listens to nothing", bench.Pc.Listening, Source.None);
        Check("and has no timer", !bench.Pc.HasTimer);
        bench.Pc.Pass(Day);
        Is("so nothing of it runs all day", bench.Pc.Rings, 0);

        foreach (var on in Enum.GetValues<Happening>())
        {
            var rule = bench.Add(new Trigger { On = on, Key = on is Happening.AppStarts or Happening.AppCloses or Happening.AppInFront ? "notepad.exe" : "", Number = 20, At = new TimeOnly(15, 0) });
            var needed = bench.Pc.Listening;
            bench.Module.Switch(rule, false);
            Check($"{on}: listens for {needed}, and for nothing once it is off",
                needed == Watcher.Needs(rule.When) && bench.Pc.Listening == Source.None && !bench.Pc.HasTimer);
            bench.Module.Remove(rule);
        }

        var both = bench.Add(Happening.Unplugged);
        bench.Add(Happening.MonitorConnected);
        Is("two rules listen for what both of them need", bench.Pc.Listening, Source.Cable | Source.Wake | Source.Monitors);
        bench.Module.Remove(both);
        Is("and deleting one stops listening for its part", bench.Pc.Listening, Source.Monitors);

        bench.Host.Stop(bench.Module);
        Check("switching the module off lets go of Windows", bench.Pc.IsDisposed && bench.Pc.Listening == Source.None && !bench.Pc.HasTimer);
    }

    private static void CableChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        bench.Add(Happening.Unplugged);
        bench.Add(Happening.PluggedIn, Bench.Dark);

        pc.Pass(60);
        Is("being plugged in already is not plugging it in", bench.Lamp.Ran.Count, 0);

        pc.Plug(false);
        Is("nothing at the moment the cable moves", bench.Lamp.Ran.Count, 0);
        pc.Pass(3);
        Is("unplugged, once it has stayed that way", string.Join(",", bench.Lamp.Ran.Select(r => r.Title)), "Light the lamp");
        bench.Lamp.Ran.Clear();

        pc.Plug(true);
        pc.Pass(3);
        Is("and plugged in", string.Join(",", bench.Lamp.Ran.Select(r => r.Title)), "Put the lamp out");
        bench.Lamp.Ran.Clear();

        for (var i = 0; i < 9; i++)
        {
            pc.Plug(i % 2 == 1);
            pc.Pass(0.4);
        }

        pc.Pass(10);
        Is("a loose cable that ends up out is one unplugging", bench.Lamp.Ran.Count, 1);
        bench.Lamp.Ran.Clear();

        pc.Power = FakePc.Battery(80, PowerSource.Unknown);
        pc.Say(Source.Cable);
        pc.Pass(5);
        pc.Plug(false);
        pc.Pass(5);
        Is("not knowing for a moment is not a change", bench.Lamp.Ran.Count, 0);

        pc.Power = FakePc.Battery(70, PowerSource.Mains);
        pc.Sleep(TimeSpan.FromHours(2));
        pc.Pass(5);
        Is("plugged in while it slept is noticed when it wakes", bench.Lamp.Ran.Count, 1);
    }

    private static void BatteryChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        pc.Plug(false);
        bench.Add(new Trigger { On = Happening.BatteryBelow, Number = 20 });

        pc.Charge(20);
        Is("at 20% it is not below 20%", bench.Lit(), 0);
        pc.Charge(19);
        Is("at 19% it is", bench.Lit(), 1);
        pc.Charge(18);
        pc.Charge(10);
        Is("and only once on the way down", bench.Lit(), 0);

        pc.Charge(19);
        pc.Charge(20);
        pc.Charge(19);
        Is("a reading that wavers by one is not a second time", bench.Lit(), 0);
        pc.Charge(22);
        pc.Charge(19);
        Is("charged a little and empty again is", bench.Lit(), 1);

        pc.Charge(60);
        pc.Power = FakePc.Battery(12, PowerSource.Battery);
        pc.Sleep(TimeSpan.FromHours(9));
        Is("so is falling below while it slept", bench.Lit(), 1);

        using var low = new Bench();
        low.Pc.Charge(10);
        low.Add(new Trigger { On = Happening.BatteryBelow, Number = 20 });
        low.Pc.Charge(9);
        Is("a rule made when it is below already waits for the next time", low.Lit(), 0);

        low.Add(new Trigger { On = Happening.BatteryAbove, Number = 80 }, null, Bench.Dark);
        low.Pc.Charge(80);
        Is("at 80% it is not above 80%", low.Lamp.Ran.Count, 0);
        low.Pc.Charge(81);
        low.Pc.Charge(82);
        Is("at 81% it is, once", low.Lamp.Ran.Count, 1);
        low.Pc.Charge(79);
        low.Pc.Charge(81);
        Is("wavering there does not count either", low.Lamp.Ran.Count, 1);

        using var none = new Bench();
        none.Pc.Power = BatteryStatus.None with { PercentRemaining = 0 };
        none.Add(new Trigger { On = Happening.BatteryBelow, Number = 20 });
        none.Pc.Say(Source.Battery);
        Is("a PC without a battery is not one that is empty", none.Lit(), 0);
    }

    private static void AppChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        pc.StartApp("code.exe");
        bench.Add(new Trigger { On = Happening.AppStarts, Key = "Notepad.EXE" });
        bench.Add(new Trigger { On = Happening.AppStarts, Key = "code.exe" });
        Is("an app that is open already has not started", bench.Lit(), 0);

        var window = pc.StartApp("notepad.exe");
        Is("an app starts, whatever the capitals in its name", bench.Lamp.Ran.Count, 1);
        Check("and the rule acts on its window", bench.Lamp.Ran[0].Window == window);
        bench.Lit();
        pc.StartApp("notepad.exe");
        Is("a second window of it is not a second start", bench.Lit(), 0);
        pc.StartApp("other.exe");
        Is("another app is not that one", bench.Lit(), 0);

        bench.Add(new Trigger { On = Happening.AppCloses, Key = "notepad.exe" }, null, Bench.Dark);
        pc.Pass(60);
        pc.CloseApp("notepad.exe");
        Is("it has not closed at once", bench.Lamp.Ran.Count, 0);
        pc.Pass(2);
        Is("but it has a moment later", bench.Lamp.Ran.Count, 1);
        bench.Lit();

        pc.Pass(60);
        pc.StartApp("notepad.exe");
        bench.Lit();
        pc.Pass(60);
        pc.CloseApp("notepad.exe");
        pc.Pass(1);
        pc.StartApp("notepad.exe");
        pc.Pass(10);
        Is("a window that closes to open another is neither", bench.Lamp.Ran.Count, 0);

        using var front = new Bench();
        front.Pc.StartApp("code.exe");
        front.Pc.StartApp("notepad.exe");
        front.Add(new Trigger { On = Happening.AppInFront, Key = "notepad.exe" });
        Is("the app in front already did not come to the front", front.Lit(), 0);
        front.Pc.Bring("code.exe");
        front.Pc.Bring("notepad.exe");
        Is("coming back to it does", front.Lit(), 1);
        front.Pc.InFront = null;
        front.Pc.Say(Source.Windows);
        front.Pc.Pass(10);
        front.Pc.Bring("notepad.exe");
        Is("the Start menu going over it does not", front.Lit(), 0);
        front.Pc.Say(Source.Windows);
        Is("nor does another of its windows", front.Lit(), 0);
    }

    private static void TimeChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        var rule = bench.Add(new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(13, 0) });

        pc.Pass(TimeSpan.FromMinutes(59.9));
        Is("nothing before it is time", bench.Lit(), 0);
        pc.Pass(TimeSpan.FromMinutes(0.2));
        Is("at one o'clock", bench.Lit(), 1);
        pc.Pass(TimeSpan.FromHours(23));
        Is("not again that day", bench.Lit(), 0);
        pc.Pass(TimeSpan.FromHours(1));
        Is("and the next day again", bench.Lit(), 1);
        Check("one timer for each day it waited", pc.Rings <= 3, $"{pc.Rings}");

        pc.Pass(Day * 5);
        Is("five more days, five more times", bench.Lit(), 5);

        using var days = new Bench();
        days.Add(new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(9, 0), Days = [DayOfWeek.Monday, DayOfWeek.Friday] });
        var on = new List<DayOfWeek>();
        days.Lamp.OnRun = _ => on.Add(days.Pc.UtcNow.DayOfWeek);
        days.Pc.Pass(Day * 14);
        Is("only on the chosen days", string.Join(",", on), "Friday,Monday,Friday,Monday");

        using var asleep = new Bench();
        var missed = asleep.Add(new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(13, 0) });
        asleep.Pc.Sleep(TimeSpan.FromHours(4));
        asleep.Pc.Pass(60);
        Is("asleep at the time, it is not done late", asleep.Lit(), 0);
        Check("and the row says so", asleep.Row(missed).Contains("Missed today at 13:00", StringComparison.Ordinal), asleep.Row(missed));
        asleep.Pc.Pass(Day);
        Is("the next day it is on time", asleep.Lit(), 1);

        using var first = new Bench();
        first.Add(new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(13, 0) });
        first.Pc.Sleep(TimeSpan.FromHours(4), timerFirst: true);
        Is("nor when the timer goes off before Windows says it woke", first.Lit(), 0);

        using var just = new Bench();
        just.Add(new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(13, 0) });
        just.Pc.Sleep(TimeSpan.FromMinutes(62));
        Is("woken two minutes after is near enough, and once", just.Lit(), 1);

        bench.Module.Switch(rule, false);
        pc.Pass(Day);
        Is("switched off, nothing", bench.Lit(), 0);
    }

    private static void TimeZoneChecks()
    {
        var london = TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time");
        DateTime Next(TimeOnly at, DateTime utc, TimeZoneInfo zone, DateOnly? last = null) =>
            Watcher.NextTime(new Trigger { On = Happening.TimeOfDay, At = at }, utc, zone, last);

        // 29 March 2026: 01:00 becomes 02:00. 25 October: 02:00 becomes 01:00.
        Is("half past one on the night it does not exist comes when it would have",
            Next(new TimeOnly(1, 30), new DateTime(2026, 3, 28, 12, 0, 0, DateTimeKind.Utc), london), new DateTime(2026, 3, 29, 1, 30, 0));
        var twice = Next(new TimeOnly(1, 30), new DateTime(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc), london);
        Is("on the night it comes twice, the first", twice, new DateTime(2026, 10, 25, 0, 30, 0));
        Is("and not the second", Next(new TimeOnly(1, 30), twice, london, new DateOnly(2026, 10, 25)), new DateTime(2026, 10, 26, 1, 30, 0));
        Is("in summer, an hour from UTC", Next(new TimeOnly(9, 0), new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), london), new DateTime(2026, 7, 1, 8, 0, 0));
        Is("half-hour zones too", Next(new TimeOnly(9, 0), new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById("India Standard Time")),
            new DateTime(2026, 7, 1, 3, 30, 0));

        using var bench = new Bench();
        bench.Add(new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(13, 0) });
        bench.Pc.ClockAtStart += TimeSpan.FromHours(6);
        bench.Pc.Say(Source.Clock);
        bench.Pc.Pass(60);
        Is("the clock put forward over it does not set it off", bench.Lit(), 0);
        bench.Pc.ClockAtStart -= TimeSpan.FromHours(6);
        bench.Pc.Say(Source.Clock);
        bench.Pc.Pass(TimeSpan.FromHours(2));
        Check("put back again, no more than once that day", bench.Lit() <= 1);

        using var back = new Bench();
        back.Add(new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(13, 0) });
        back.Pc.Pass(TimeSpan.FromHours(1.1));
        Is("done at one", back.Lit(), 1);
        back.Pc.ClockAtStart -= TimeSpan.FromHours(1);
        back.Pc.Say(Source.Clock);
        back.Pc.Pass(TimeSpan.FromHours(3));
        Is("the clock put back over it does not do it twice", back.Lit(), 0);

        using var away = new Bench();
        away.Add(new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(20, 0) });
        away.Pc.Zone = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        away.Pc.Say(Source.Clock);
        away.Pc.Pass(TimeSpan.FromHours(2.6));
        Is("flown to India, by the clock there", away.Lit(), 1);
    }

    private static void LockAndWakeChecks()
    {
        using var bench = new Bench();
        bench.Add(Happening.Unlocked);
        bench.Add(Happening.Woke, Bench.Dark);
        bench.Pc.Say(Source.Unlock);
        Is("unlocked", string.Join(",", bench.Lamp.Ran.Select(r => r.Title)), "Light the lamp");
        bench.Lamp.Ran.Clear();

        bench.Pc.Sleep(TimeSpan.FromHours(1));
        bench.Pc.Pass(1);
        bench.Pc.Say(Source.Wake);
        Is("woken, which Windows says twice, is once", string.Join(",", bench.Lamp.Ran.Select(r => r.Title)), "Put the lamp out");
        bench.Pc.Pass(60);
        bench.Pc.Sleep(TimeSpan.FromMinutes(5));
        Is("the next time is another", bench.Lamp.Ran.Count, 2);
    }

    private static void IdleChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        pc.Touch();
        bench.Add(new Trigger { On = Happening.Idle, Number = 10 });

        pc.Pass(TimeSpan.FromMinutes(9.9));
        Is("nine minutes is not ten", bench.Lit(), 0);
        pc.Pass(TimeSpan.FromMinutes(0.2));
        Is("ten minutes without anybody", bench.Lit(), 1);
        var rings = pc.Rings;
        pc.Pass(TimeSpan.FromHours(8));
        Is("once, however long they stay away", bench.Lit(), 0);
        Check("and looking only now and then", pc.Rings - rings <= 50, $"{pc.Rings - rings} looks in eight hours");

        pc.Touch();
        pc.Pass(TimeSpan.FromMinutes(25));
        Is("back, and away again", bench.Lit(), 1);

        using var busy = new Bench();
        busy.Pc.Touch();
        busy.Add(new Trigger { On = Happening.Idle, Number = 10 });
        for (var minute = 0; minute < 480; minute++)
        {
            busy.Pc.Pass(60);
            busy.Pc.Touch();
        }

        Check("somebody working all day costs a look every ten minutes or so", busy.Lit() == 0 && busy.Pc.Rings <= 60, $"{busy.Pc.Rings} looks in eight hours");

        using var film = new Bench();
        film.Pc.Touch();
        film.Pc.IsScreenHeldOn = true;
        film.Add(new Trigger { On = Happening.Idle, Number = 10 });
        film.Pc.Pass(TimeSpan.FromHours(2));
        Is("watching a film is somebody being there", film.Lit(), 0);
        film.Pc.IsScreenHeldOn = false;
        film.Pc.Pass(TimeSpan.FromMinutes(2));
        Is("until it ends", film.Lit(), 1);

        using var back = new Bench();
        back.Pc.Touch();
        back.Add(new Trigger { On = Happening.BackFromIdle, Number = 5 });
        back.Pc.Pass(TimeSpan.FromMinutes(4));
        back.Pc.Touch();
        back.Pc.Pass(10);
        Is("four minutes away is not five", back.Lit(), 0);
        back.Pc.Pass(TimeSpan.FromMinutes(30));
        Is("nothing while they are away", back.Lit(), 0);
        back.Pc.Touch();
        back.Pc.Pass(5);
        Is("back, noticed within five seconds", back.Lit(), 1);
        back.Pc.Pass(TimeSpan.FromMinutes(2));
        Is("and once", back.Lit(), 0);

        using var lid = new Bench();
        lid.Pc.Touch();
        lid.Add(new Trigger { On = Happening.Idle, Number = 10 });
        lid.Pc.Sleep(TimeSpan.FromHours(8));
        lid.Pc.Pass(30);
        Is("opening the lid after a night is not nobody being there", lid.Lit(), 0);
        lid.Pc.Pass(TimeSpan.FromMinutes(10));
        Is("but ten minutes after it is", lid.Lit(), 1);
    }

    private static void ThingChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        bench.Add(Happening.MonitorConnected);
        bench.Add(new Trigger { On = Happening.MonitorDisconnected, Key = "dell", Name = "Dell" }, null, Bench.Dark);

        IReadOnlyList<Thing> alone = pc.Monitors, desk = [.. alone, new("DELL", "Dell"), new("LG", "LG")];
        pc.Monitors = [.. alone, new("DELL", "Dell")];
        pc.Say(Source.Monitors);
        pc.Pass(1);
        pc.Monitors = desk;
        pc.Say(Source.Monitors);
        pc.Pass(3);
        Is("a dock with two monitors is one connecting", bench.Lit(), 1);
        pc.Pass(60);

        pc.Monitors = alone;
        pc.Say(Source.Monitors);
        pc.Pass(1);
        pc.Monitors = desk;
        pc.Say(Source.Monitors);
        pc.Pass(10);
        Is("gone and back while Windows rearranges is nothing", bench.Lamp.Ran.Count, 0);

        pc.Monitors = [.. alone, new("DELL", "Dell")];
        pc.Say(Source.Monitors);
        pc.Pass(3);
        Is("another monitor going is not the chosen one", bench.Lamp.Ran.Count, 0);
        pc.Monitors = alone;
        pc.Say(Source.Monitors);
        pc.Pass(3);
        Is("the chosen one is", bench.Lamp.Ran.Count, 1);

        using var sound = new Bench();
        sound.Add(new Trigger { On = Happening.SoundDeviceAppears, Key = "HEADSET", Name = "Headset" });
        sound.Add(new Trigger { On = Happening.SoundDeviceGoes, Key = "HEADSET", Name = "Headset" }, null, Bench.Dark);
        var speakers = sound.Pc.SoundDevices;
        sound.Pc.SoundDevices = [.. speakers, new("HDMI", "Monitor")];
        sound.Pc.Say(Source.Sound);
        sound.Pc.Pass(2);
        Is("another sound device is not the headset", sound.Lamp.Ran.Count, 0);
        sound.Pc.SoundDevices = [.. speakers, new("HEADSET", "Headset")];
        sound.Pc.Say(Source.Sound);
        sound.Pc.Pass(2);
        Is("the headset appears", sound.Lit(), 1);
        sound.Pc.Pass(60);
        sound.Pc.SoundDevices = speakers;
        sound.Pc.Say(Source.Sound);
        sound.Pc.Pass(2);
        Is("and goes", sound.Lamp.Ran.Count(r => r.Title == "Put the lamp out"), 1);
    }

    private static void WifiChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        bench.Add(new Trigger { On = Happening.WifiJoined, Key = "Office", Name = "Office" });
        bench.Add(new Trigger { On = Happening.WifiLeft, Key = "Home", Name = "Home" }, null, Bench.Dark);
        pc.Say(Source.Wifi);
        pc.Pass(5);
        Is("a change of something else about the network is nothing", bench.Lamp.Ran.Count, 0);

        pc.Wifi = "";
        pc.Say(Source.Wifi);
        pc.Pass(1);
        pc.Wifi = "Home";
        pc.Say(Source.Wifi);
        pc.Pass(5);
        Is("dropping out for a second is nothing", bench.Lamp.Ran.Count, 0);

        pc.Wifi = "Office";
        pc.Say(Source.Wifi);
        pc.Pass(3);
        Is("from home to the office is leaving one and joining the other",
            string.Join(",", bench.Lamp.Ran.Select(r => r.Title)), "Put the lamp out,Light the lamp");
        bench.Lamp.Ran.Clear();

        pc.Pass(60);
        pc.Wifi = "Home";
        pc.Sleep(TimeSpan.FromHours(1));
        pc.Pass(5);
        Is("home again is not the office", bench.Lamp.Ran.Count, 0);
        pc.Wifi = "";
        pc.Sleep(TimeSpan.FromHours(1));
        pc.Pass(5);
        Is("carried away asleep is noticed when it wakes", bench.Lamp.Ran.Count, 1);
    }

    private static void IsletStartsChecks()
    {
        using var bench = new Bench();
        bench.Add(Happening.IsletStarts);
        Is("writing the rule does not run it", bench.Lit(), 0);
        bench.Host.Stop(bench.Module);
        bench.Host.Start(bench.Module);
        Is("nor does switching the module on", bench.Lit(), 0);
        bench.Module.IsletStarted();
        Is("Islet starting does", bench.Lit(), 1);

        bench.Host.Stop(bench.Module);
        bench.Module.IsletStarted();
        Is("and not while the module is off", bench.Lit(), 0);
    }
}
