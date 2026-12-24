// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Islet.Core;

namespace Islet.Modules.Power.Tests;

internal static partial class Checks
{
    /// <summary>
    /// Made here and not asked for by name, so that a computer with other time zone data, or
    /// a rule that a government changes, gives the same answers.
    /// </summary>
    private static readonly TimeZoneInfo India = TimeZoneInfo.CreateCustomTimeZone("India", new TimeSpan(5, 30, 0), "India", "India");

    /// <summary>Forward at 02:00 on the last Sunday of March, back at 03:00 on the last of October.</summary>
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.CreateCustomTimeZone("Berlin", TimeSpan.FromHours(1), "Berlin", "Winter", "Summer",
    [
        TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday)),
    ]);

    private static DateTime Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    // ---- which change is due ----

    private static void ThemeTimeChecks()
    {
        Console.WriteLine("When the theme changes");

        // 10:00 in India.
        var around = ThemeTimes.Around(Utc(2026, 6, 10, 4, 30), At(7), At(19), India)!.Value;
        Check("in the morning the last change was to light", around.Last == new ThemeChange(Utc(2026, 6, 10, 1, 30), false));
        Check("and the next is to dark this evening", around.Next == new ThemeChange(Utc(2026, 6, 10, 13, 30), true));

        around = ThemeTimes.Around(Utc(2026, 6, 10, 13, 30), At(7), At(19), India)!.Value;
        Check("on the stroke of the hour it has happened", around.Last.Dark && around.Last.AtUtc == Utc(2026, 6, 10, 13, 30) && !around.Next.Dark);
        around = ThemeTimes.Around(Utc(2026, 6, 10, 13, 30).AddTicks(-1), At(7), At(19), India)!.Value;
        Check("and a moment before it has not", !around.Last.Dark && around.Next.AtUtc == Utc(2026, 6, 10, 13, 30));

        around = ThemeTimes.Around(Utc(2026, 6, 10, 21, 0), At(7), At(19), India)!.Value;
        Check("after midnight it is still last night's dark", around.Last == new ThemeChange(Utc(2026, 6, 10, 13, 30), true));

        around = ThemeTimes.Around(Utc(2026, 6, 10, 4, 30), At(19), At(7), India)!.Value;
        Check("dark by day works too, for whoever wants it", around.Last.Dark && !around.Next.Dark);

        Check("the same time twice asks for nothing", ThemeTimes.Around(Utc(2026, 6, 10, 4, 30), At(7), At(7), India) is null);

        // Clocks go forward on 29 March 2026: 02:00 becomes 03:00, which is 01:00 UTC.
        around = ThemeTimes.Around(Utc(2026, 3, 28, 12, 0), At(7), At(19), Berlin)!.Value;
        Check("the evening before the clocks go forward is an ordinary one", around.Next.AtUtc == Utc(2026, 3, 28, 18, 0));
        around = ThemeTimes.Around(Utc(2026, 3, 28, 19, 0), At(7), At(19), Berlin)!.Value;
        Check("the morning after comes an hour sooner", around.Next.AtUtc == Utc(2026, 3, 29, 5, 0));
        around = ThemeTimes.Around(Utc(2026, 3, 29, 0, 30), At(2, 30), At(19), Berlin)!.Value;
        Check("a time that does not exist that night happens when it would have", around.Next == new ThemeChange(Utc(2026, 3, 29, 1, 30), false),
            $"{around.Next.AtUtc:O}");

        // Clocks go back on 25 October 2026: 03:00 becomes 02:00, which is 01:00 UTC.
        around = ThemeTimes.Around(Utc(2026, 10, 25, 0, 0), At(2, 30), At(19), Berlin)!.Value;
        Check("a time that happens twice counts the first time", around.Next == new ThemeChange(Utc(2026, 10, 25, 0, 30), false),
            $"{around.Next.AtUtc:O}");
        around = ThemeTimes.Around(Utc(2026, 10, 25, 0, 45), At(2, 30), At(19), Berlin)!.Value;
        Check("and not the second", around.Next == new ThemeChange(Utc(2026, 10, 25, 18, 0), true), $"{around.Next.AtUtc:O}");
    }

    private static void ThemeScheduleChecks()
    {
        Console.WriteLine("Switching the theme");

        // 10:00 on a June morning in India.
        var (clock, theme, options, schedule) = New();
        Check("switched on in the morning, it is light at once", theme.Sets.SequenceEqual([false]));
        Check("and it waits for the evening", clock.Due == Utc(2026, 6, 10, 13, 30) && schedule.Next is { Dark: true });

        clock.Pass(TimeSpan.FromHours(10));
        Check("in the evening it goes dark", theme.Dark && theme.Sets.Count == 2);
        clock.Pass(TimeSpan.FromDays(30));
        Check("a month is two changes a day, and one wake-up for each", theme.Sets.Count == 62 && clock.Rings == 61, $"{theme.Sets.Count}, {clock.Rings}");

        (clock, theme, options, schedule) = New();
        theme.Dark = true;
        clock.SetClock(clock.UtcNow);
        clock.Sleep(TimeSpan.FromHours(1));
        Check("a theme picked by hand is left alone, sleep or no sleep", theme.Dark && theme.Sets.Count == 1);
        clock.Pass(TimeSpan.FromHours(10));
        theme.Dark = false;
        clock.Pass(TimeSpan.FromHours(6));
        Check("and until the next time, not beyond it", !theme.Dark && theme.Sets.Count == 2);
        clock.Pass(TimeSpan.FromHours(20));
        Check("when the schedule goes on as before", theme.Dark);

        (clock, theme, options, schedule) = New();
        clock.Sleep(TimeSpan.FromHours(11));
        Check("asleep through the evening, it goes dark on waking", theme.Dark && theme.Sets.Count == 2);
        clock.Sleep(TimeSpan.FromHours(23));
        Check("asleep through a whole day, it changes nothing it need not", theme.Dark && theme.Sets.Skip(2).All(d => d));

        (clock, theme, options, schedule) = New();
        clock.Sleep(TimeSpan.FromDays(3.5));
        Check("days asleep are one change, not seven", theme.Sets.Count == 2 && theme.Dark);

        // Restarts.
        (clock, theme, options, schedule) = New();
        theme.Dark = true;
        schedule.Dispose();
        Check("closing lets go of the clock", clock.Closed);
        schedule = new ThemeSchedule(clock, clock, theme, PowerOptions.Parse(options.ToJson()), () => { });
        Check("a restart does not undo a choice made by hand", theme.Dark && theme.Sets.Count == 1);
        schedule.Dispose();
        clock.SetClock(clock.UtcNow.AddHours(11));
        theme.Dark = false;
        _ = new ThemeSchedule(clock, clock, theme, PowerOptions.Parse(options.ToJson()), () => { });
        Check("but catches up with a time that passed while Islet was closed", theme.Dark);

        // The clock.
        (clock, theme, options, schedule) = New();
        clock.Pass(TimeSpan.FromHours(9));
        Check("(dark now)", theme.Dark && theme.Sets.Count == 2);
        clock.SetClock(clock.UtcNow.AddSeconds(-2));
        clock.Pass(TimeSpan.FromMinutes(1));
        Check("Windows correcting the clock by two seconds does not flash the theme", theme.Sets.Count == 2);
        clock.SetClock(clock.UtcNow.AddHours(-6));
        Check("a clock put back six hours puts the theme back", !theme.Dark && clock.Due == Utc(2026, 6, 10, 13, 30));
        clock.SetClock(clock.UtcNow.AddHours(8));
        Check("and one put forward puts it forward", theme.Dark);
        clock.SetClock(Utc(2031, 1, 1, 4, 30));
        clock.SetClock(Utc(2026, 6, 10, 20, 0));
        Check("a clock that was years out for a moment leaves no trace", theme.Dark && clock.Due == Utc(2026, 6, 11, 1, 30));

        (clock, theme, options, schedule) = New();
        clock.Fly(TimeZoneInfo.CreateCustomTimeZone("Tokyo", TimeSpan.FromHours(9), "Tokyo", "Tokyo"));
        Check("in another time zone it follows the local clock", clock.Due == Utc(2026, 6, 10, 10, 0) && !theme.Dark);
        clock.Pass(TimeSpan.FromHours(1));
        clock.Fly(TimeZoneInfo.CreateCustomTimeZone("Kiritimati", TimeSpan.FromHours(14), "Kiritimati", "Kiritimati"));
        Check("and goes dark on landing where it is already evening", theme.Dark);

        (clock, theme, options, schedule) = New(Utc(2026, 3, 27, 12, 0), Berlin);
        var evenings = new List<string>();
        var seen = theme.Sets.Count;
        for (var minute = 0; minute < 60 * 24 * 4; minute++)
        {
            clock.Pass(TimeSpan.FromMinutes(1));
            if (theme.Sets.Count == seen) continue;
            seen = theme.Sets.Count;
            evenings.Add(clock.Local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        }

        Check("the same times on the wall either side of the clocks going forward",
            evenings.SequenceEqual(["19:00", "07:00", "19:00", "07:00", "19:00", "07:00", "19:00", "07:00"]), string.Join(" ", evenings));

        // PowerToys.
        (clock, theme, options, schedule) = New(running: true);
        clock.Pass(TimeSpan.FromDays(2));
        Check("while Light Switch runs, the theme is left to it", theme.Sets.Count == 0);
        theme.LightSwitchIsRunning = false;
        clock.Sleep(TimeSpan.FromMinutes(1));
        Check("closing Light Switch does not bring on a change that was its to make", theme.Sets.Count == 0);
        clock.Pass(TimeSpan.FromDays(1));
        Check("and the next one is Islet's", theme.Sets.Count == 2);

        // Editing the times. It is 10:00.
        (clock, theme, options, schedule) = New();
        theme.Dark = true;
        schedule.Edit(() => options.DarkAt = At(20));
        Check("moving tonight's time does not undo a choice made by hand", theme.Dark && theme.Sets.Count == 1 && clock.Due == Utc(2026, 6, 10, 14, 30));
        theme.Dark = false;
        schedule.Edit(() => options.LightAt = At(11));
        Check("a time that makes it dark now makes it dark now", theme.Dark && theme.Sets.Count == 2);
        schedule.Edit(() => options.LightAt = At(20));
        Check("two times the same wait for nothing", schedule.Next is null && clock.Due is null);
        schedule.Edit(() => options.LightAt = At(8));
        Check("and it carries on once they differ", !theme.Dark && schedule.Next is { Dark: true });

        static (FakeClock, FakeTheme, PowerOptions, ThemeSchedule) New(DateTime? now = null, TimeZoneInfo? zone = null, bool running = false)
        {
            var clock = new FakeClock(now ?? Utc(2026, 6, 10, 4, 30), zone ?? India);
            var theme = new FakeTheme { LightSwitchIsRunning = running };
            var options = new PowerOptions { ThemeByTime = true };
            return (clock, theme, options, new ThemeSchedule(clock, clock, theme, options, () => { }));
        }
    }

    // ---- settings ----

    private static void OptionsChecks()
    {
        Console.WriteLine("Settings");

        var fresh = new PowerOptions();
        Check("both parts start off", fresh is { BatteryMode: false, ThemeByTime: false });

        var options = new PowerOptions
        {
            BatteryMode = true, LowerBrightness = false, Brightness = 35, ChangePlan = true, Plan = FakeLaptop.Saver,
            PauseModules = ["clipboard"], ThemeByTime = true, LightAt = At(6, 45), DarkAt = At(20, 15),
            ThemeHandledUtc = Utc(2026, 6, 10, 1, 30),
        };
        var back = PowerOptions.Parse(options.ToJson());
        Check("everything survives the file", back.ToJson() == options.ToJson());
        Check("and the remembered time is still UTC", back.ThemeHandledUtc is { Kind: DateTimeKind.Utc } at && at == options.ThemeHandledUtc);

        back = PowerOptions.Parse("""{ "Brightness": 0, "PauseModules": null }""");
        Check("a hand-edited brightness cannot turn the screen black", back.Brightness == PowerOptions.MinBrightness);
        Check("a null list is an empty one", back.PauseModules.Count == 0);
        back = PowerOptions.Parse("""{ "Brightness": 900, "PauseModules": ["a", "", null, "a"], "DarkAt": "20:15:42" }""");
        Check("nor be more than all of it", back.Brightness == 100);
        Check("a list is tidied", back.PauseModules.SequenceEqual(["a"]));
        Check("times are whole minutes", back.DarkAt == At(20, 15));

        AtomicFile.WriteAllText(PowerOptions.FilePath, "{ not json");
        Check("a damaged file is the defaults, not a crash", PowerOptions.Load().ToJson() == fresh.ToJson());
        options.Save();
        Check("saved and loaded", PowerOptions.Load().ToJson() == options.ToJson());
        File.Delete(PowerOptions.FilePath);
        Check("the checks are not in anybody's real settings", !PowerOptions.FilePath.Contains("Roaming", StringComparison.OrdinalIgnoreCase));
    }

    // ---- the module as the app sees it ----

    private static (PowerModule Module, FakeLaptop Laptop, FakeTheme Theme, FakeDelay Delay, FakeClock Clock) Module()
    {
        File.Delete(PowerOptions.FilePath);
        var laptop = new FakeLaptop();
        var theme = new FakeTheme();
        var delay = new FakeDelay();
        var clock = new FakeClock(Utc(2026, 6, 10, 4, 30), India);
        var module = new PowerModule(laptop, theme, Notes.New())
        {
            OpenCable = () => laptop, OpenClock = () => clock, OpenAlarm = () => clock, NewDelay = () => delay,
        };
        return (module, laptop, theme, delay, clock);
    }

    private static void ModuleChecks()
    {
        Console.WriteLine("The module");

        var (module, laptop, theme, delay, clock) = Module();
        Check("off on a new install", !module.EnabledByDefault);
        module.Start();
        Check("on, with both parts off, it holds nothing", !laptop.Listening && !delay.Waiting && clock.Due is null && theme.Sets.Count == 0);
        Check("and offers no commands", !module.Commands().Any());

        module.EditBattery(o => o.BatteryMode = true);
        delay.Pass();
        var command = module.Commands().Single();
        Check("with battery mode in use there is one command", command.Title == "Turn battery mode on" && command.Id == "power.battery-mode");
        Check("which turns it on and says so", command.Run(default) == "Battery mode is on." && laptop.Screen == 50);
        command = module.Commands().Single();
        Check("and then offers the opposite, under the same id",
            command.Title == "Turn battery mode off" && command.Id == "power.battery-mode" && command.Run(default) == "Battery mode is off." && laptop.Screen == 100);

        laptop.Unplug();
        delay.Pass();
        module.EditBattery(o => o.Brightness = 40, soon: true);
        Check("a slider being dragged is not followed step by step", laptop.Screen == 50 && delay.Waiting);
        delay.Pass();
        Check("and is once it stops", laptop.Screen == 40);
        Check("every edit is saved", PowerOptions.Load().Brightness == 40);

        module.EditBattery(o => o.BatteryMode = false);
        Check("switching the part off puts everything back", laptop.Screen == 80 && !laptop.Listening && !module.Commands().Any());

        module.EditTheme(o => o.DarkAt = At(9));
        Check("editing times while that part is off changes nothing", theme.Sets.Count == 0 && clock.Due is null);
        module.EditTheme(o => o.ThemeByTime = true);
        Check("switching it on applies the theme for now", theme.Sets.SequenceEqual([true]));
        module.EditTheme(o => o.ThemeByTime = false);
        module.EditTheme(o => o.ThemeByTime = true);
        Check("and again when it is switched on again", theme.Sets.Count == 2);

        module.EditBattery(o => o.BatteryMode = true);
        delay.Pass();
        module.Stop();
        Check("stopping the module puts everything back and lets everything go",
            laptop.Screen == 80 && !laptop.Listening && clock.Closed && !module.IsRunning);

        (module, laptop, theme, delay, clock) = Module();
        var page = module.Options;
        module.Start();
        Check("a page opened before the module was on edits the settings the module uses", ReferenceEquals(page, module.Options));
    }

    // ---- the page ----

    private static void PageChecks()
    {
        Console.WriteLine("The settings page");

        var (module, laptop, theme, delay, _) = Module();
        module.Connect(new FakePauser());
        module.Start();
        var shown = (DependencyObject)module.CreateSettingsView();
        var controls = Controls(shown).ToList();
        var names = Names(controls);

        Check("every control has a name a screen reader can say", names.TrueForAll(n => n.Trim().Length > 0));
        Check("and no two have the same one", names.Distinct(StringComparer.Ordinal).Count() == names.Count, string.Join(" | ", names));
        Check("the plan in the list says when it would turn the screen off and sleep",
            Texts(shown).Any(t => t.Contains("off after 3 minutes and the laptop never goes to sleep", StringComparison.Ordinal)));
        Check("every control can be reached with Tab", controls.TrueForAll(c => c is { Focusable: true, IsTabStop: true }));
        Check("both parts are switched off", Box("Save power when").IsChecked == false && Box("Switch Windows between").IsChecked == false);
        Check("only modules the user has on are offered", names.Contains("Stop on battery: Clipboard") && !names.Any(n => n.Contains("Mixer", StringComparison.Ordinal)));

        // As a screen reader does it: through the pattern, which raises no Click.
        Toggle(Box("Save power when"));
        Check("a switch pressed by a screen reader works", module.Options.BatteryMode && laptop.Listening);
        Toggle(Box("Stop on battery: Clipboard"));
        Check("and a module can be chosen the same way", module.Options.PauseModules.SequenceEqual(["clipboard"]));
        Toggle(Box("Switch to another power plan"));
        Check("ticking the plan takes the one shown in the list", module.Options is { ChangePlan: true, Plan: not null });
        controls.OfType<ComboBox>().First().SelectedIndex = 0;
        Check("and choosing another takes that", module.Options.Plan == FakeLaptop.Balanced);
        controls.OfType<ComboBox>().First().SelectedIndex = 1;
        controls.OfType<Slider>().Single().Value = 30;
        Check("the slider is saved", PowerOptions.Load().Brightness == 30);
        delay.Pass();
        laptop.Unplug();
        delay.Pass();
        Check("and all of it happens", laptop.Screen == 30 && laptop.InForce == FakeLaptop.Saver);
        module.Stop();

        (module, laptop, theme, _, _) = Module();
        laptop.HasBatteryNow = false;
        var view = (DependencyObject)module.CreateSettingsView();
        Check("with no battery the first part says why", Texts(view).Any(t => t.Contains("no battery", StringComparison.Ordinal)));
        Check("and offers nothing to press, while the second part is all there",
            Controls(view).OfType<Slider>().ToList().Count == 0 && Controls(view).OfType<ComboBox>().Count() == 2);
        Check("nothing is said about Light Switch when it is not running", !Texts(view).Any(Mentions));
        theme.LightSwitchIsRunning = true;
        Check("and when it is, the page says only one should be on", Texts((DependencyObject)module.CreateSettingsView()).Any(Mentions));

        (module, laptop, _, _, _) = Module();
        laptop.Plans.Remove(FakeLaptop.Saver);
        view = (DependencyObject)module.CreateSettingsView();
        Check("with one power plan the page says so instead of offering a list of one",
            Controls(view).OfType<ComboBox>().Count() == 2 && Texts(view).Any(t => t.Contains("one power plan", StringComparison.Ordinal)));

        (module, _, _, _, _) = Module();
        module.Options.LightAt = At(6, 37);
        module.Options.Plan = new Guid("11111111-0000-0000-0000-000000000000");
        var before = module.Options.ToJson();
        _ = module.CreateSettingsView();
        Check("looking at the page changes nothing, even a time and a plan not on its lists", module.Options.ToJson() == before);

        CheckBox Box(string starts) => controls.OfType<CheckBox>().First(c => Names([c])[0].StartsWith(starts, StringComparison.Ordinal));

        static bool Mentions(string text) => text.Contains("Light Switch", StringComparison.Ordinal);

        static void Toggle(CheckBox box) =>
            ((System.Windows.Automation.Provider.IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(box).GetPattern(PatternInterface.Toggle)).Toggle();

        static List<string> Names(IEnumerable<Control> controls) =>
            [.. controls.Select(c => UIElementAutomationPeer.CreatePeerForElement(c)?.GetName() ?? "")];

        static IEnumerable<string> Texts(DependencyObject from) =>
            Below(from).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text);

        static IEnumerable<Control> Controls(DependencyObject from) =>
            Below(from).Where(c => c is ComboBox or CheckBox or ButtonBase or Slider).Cast<Control>();

        static IEnumerable<DependencyObject> Below(DependencyObject from)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var deeper in Below(child)) yield return deeper;
            }
        }
    }
}
