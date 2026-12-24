// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Pomodoro.Tests;

/// <summary>
/// Headless checks for the focus timer.
///
/// Same shape as tests\Checks.cs in Islet.Core and in the modules beside it: a
/// console program, no framework, no packages. Nothing in here opens a window,
/// starts a dispatcher timer, writes to the real settings file or goes near the
/// network. The settings round trip works inside a throwaway folder under %TEMP% and
/// deletes it again, so this is safe to run while Islet is live.
///
/// What it is really for is the cycle, which is the part of this module that is wrong
/// in a way nobody notices for a week. A break that follows the wrong focus block, a
/// second press of the hot key that silently restarts a block eighteen minutes in, a
/// long break that arrives after three blocks instead of four, a timer that credits
/// four blocks for an afternoon the laptop spent asleep — none of those look like
/// bugs on screen, and all of them are obvious here.
///
/// None of it needs a real clock. <see cref="PomodoroClock"/> is told what time it is
/// on every call, so a day of focus blocks runs through in microseconds and the same
/// instants come out the same way every run.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    /// <summary>A fixed instant to measure from. Any one would do; this one is readable.</summary>
    private static readonly DateTimeOffset Start = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        BlockBoundaryChecks();
        BreakFollowsFocusChecks();
        LongBreakChecks();
        PauseChecks();
        StartWhileRunningChecks();
        SkipAndStopChecks();
        AutoStartChecks();
        LapseChecks();
        ReadoutChecks();
        QuietChecks();
        OptionsChecks();
        LanguageChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    private static PomodoroClock NewClock(
        int focus = 25, int shortBreak = 5, int longBreak = 15, int run = 4,
        bool autoBreaks = true, bool autoFocus = false) =>
        new(new PomodoroOptions
        {
            FocusMinutes = focus,
            ShortBreakMinutes = shortBreak,
            LongBreakMinutes = longBreak,
            BlocksBeforeLongBreak = run,
            AutoStartBreaks = autoBreaks,
            AutoStartFocus = autoFocus,
        });

    private static DateTimeOffset At(double minutes) => Start + TimeSpan.FromMinutes(minutes);

    /// <summary>
    /// When Windows is asked to be quiet: while focus is counting down, and never
    /// otherwise. Only the decision; Do Not Disturb itself is not touched here.
    /// </summary>
    private static void QuietChecks()
    {
        Section("When notifications are silenced");

        var clock = NewClock(autoFocus: true);
        bool Quiet() => PomodoroModule.WantsQuiet(clock.Options, clock);

        Check("not before anything starts", !PomodoroModule.WantsQuiet(clock.Options, null) && !Quiet());
        clock.StartOrResume(At(0));
        Check("during a focus block", Quiet());
        clock.Pause(At(5));
        Check("not while it is held", !Quiet());
        clock.StartOrResume(At(6));
        Check("again once it carries on", Quiet());
        clock.Options.SilenceNotifications = false;
        Check("switching it off mid-block takes effect", !Quiet());
        clock.Options.SilenceNotifications = true;
        clock.Tick(At(26));
        Check("not during the break", clock.Phase == IslandTimerPhase.ShortBreak && !Quiet());
        clock.Tick(At(31));
        Check("again when the next block starts itself", clock.Phase == IslandTimerPhase.Focus && Quiet());
        clock.Tick(At(300));
        Check("not after a block the machine slept through", !Quiet());
        clock.StartOrResume(At(301));
        clock.Stop();
        Check("not after a stop", !Quiet());
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Where a block ends, to the second. The boundary is the whole of the timer:
    /// one second early and the island announces a block somebody is still in; one
    /// tick late and nothing is wrong, which is why only the early side bites.
    /// </summary>
    private static void BlockBoundaryChecks()
    {
        Section("Where a focus block ends");

        var clock = NewClock(focus: 25);
        clock.StartOrResume(Start);

        Eq("it starts in focus", IslandTimerPhase.Focus, clock.Phase);
        Eq("with the whole block left", TimeSpan.FromMinutes(25), clock.Remaining(Start));
        Eq("and nothing finished yet", 0, clock.CompletedBlocks);

        Eq("a tick in the middle ends nothing", PomodoroEvent.None, clock.Tick(At(12)));
        Eq("the remainder counts down", TimeSpan.FromMinutes(13), clock.Remaining(At(12)));

        // One second before the end. This is the check that fails if the comparison
        // in Tick is ever loosened to >= on the wrong side of the boundary.
        Eq("one second short of the end is not the end",
            PomodoroEvent.None, clock.Tick(Start + TimeSpan.FromSeconds(25 * 60 - 1)));

        Eq("still in focus a second before", IslandTimerPhase.Focus, clock.Phase);

        Eq("the end of the block ends it", PomodoroEvent.FocusEnded, clock.Tick(At(25)));
        Eq("and it counts", 1, clock.CompletedBlocks);

        // The remainder never goes negative, however late the tick is: the island
        // draws this figure, and "-0:03 left" is not a thing a timer should say.
        var late = NewClock(focus: 25);
        late.StartOrResume(Start);
        Eq("a remainder is never negative", TimeSpan.Zero, late.Remaining(At(40)));
    }

    /// <summary>
    /// A break follows a focus block. The one rule the whole technique is.
    /// </summary>
    private static void BreakFollowsFocusChecks()
    {
        Section("A break follows a focus block");

        var clock = NewClock(focus: 25, shortBreak: 5);
        clock.StartOrResume(Start);
        clock.Tick(At(25));

        Eq("the break follows", IslandTimerPhase.ShortBreak, clock.Phase);
        Eq("it is the short one", TimeSpan.FromMinutes(5), clock.Remaining(At(25)));
        Check("and it is running, not held", !clock.IsPaused);

        Eq("the break's own end is an event", PomodoroEvent.BreakEnded, clock.Tick(At(30)));

        // Breaks are not focus blocks. A tally that counted them would double.
        Eq("a finished break does not count as a block", 1, clock.CompletedBlocks);

        // With AutoStartFocus off — the default — the next focus block is set up and
        // held rather than started. The island shows it at its full length with a
        // button on it.
        Eq("the next focus block is ready", IslandTimerPhase.Focus, clock.Phase);
        Check("but held, not running", clock.IsPaused);
        Eq("at its full length", TimeSpan.FromMinutes(25), clock.Remaining(At(30)));

        // And it does not run down while it is held, however long it is left.
        Eq("a held block does not count down", TimeSpan.FromMinutes(25), clock.Remaining(At(90)));
        Eq("nor does it end on its own", PomodoroEvent.None, clock.Tick(At(90)));
    }

    /// <summary>
    /// The long break arrives after a run of blocks and not before — the one piece of
    /// arithmetic in the cycle that is off by one in every implementation that gets
    /// it wrong.
    /// </summary>
    private static void LongBreakChecks()
    {
        Section("The long break lands on the fourth block, not the third");

        var clock = NewClock(focus: 25, shortBreak: 5, longBreak: 15, run: 4);

        var now = Start;
        var breaks = new IslandTimerPhase[4];

        for (var block = 0; block < 4; block++)
        {
            clock.StartOrResume(now);
            now += TimeSpan.FromMinutes(25);

            Eq($"block {block + 1} ends", PomodoroEvent.FocusEnded, clock.Tick(now));
            breaks[block] = clock.Phase;

            // Run the break out too, so the next pass starts from a held focus block.
            now += clock.Remaining(now);
            clock.Tick(now);
        }

        Eq("block 1 leads to a short break", IslandTimerPhase.ShortBreak, breaks[0]);
        Eq("block 2 leads to a short break", IslandTimerPhase.ShortBreak, breaks[1]);
        Eq("block 3 leads to a short break", IslandTimerPhase.ShortBreak, breaks[2]);
        Eq("block 4 leads to the long one", IslandTimerPhase.LongBreak, breaks[3]);
        Eq("and four blocks are counted", 4, clock.CompletedBlocks);

        // A run of two is a legal setting, and it means every other break is long.
        var pair = NewClock(focus: 1, shortBreak: 1, longBreak: 9, run: 2);
        pair.StartOrResume(Start);
        pair.Tick(At(1));
        Eq("with a run of two, the first break is short", IslandTimerPhase.ShortBreak, pair.Phase);
        pair.Tick(At(2));
        pair.StartOrResume(At(2));
        pair.Tick(At(3));
        Eq("and the second is long", IslandTimerPhase.LongBreak, pair.Phase);
    }

    private static void PauseChecks()
    {
        Section("Holding a block and carrying on with it");

        var clock = NewClock(focus: 25);
        clock.StartOrResume(Start);

        Check("pausing a running block does something", clock.Pause(At(10)));
        Check("and it is held", clock.IsPaused);
        Eq("with what was left of it", TimeSpan.FromMinutes(15), clock.Remaining(At(10)));

        // The point of holding it: the clock on the wall carries on and this one does
        // not. A timer that stored an end time and forgot to freeze it would fail here
        // and nowhere else.
        Eq("and it stays that way an hour later", TimeSpan.FromMinutes(15), clock.Remaining(At(70)));
        Eq("a held block never ends on its own", PomodoroEvent.None, clock.Tick(At(70)));

        Check("pausing it again does nothing", !clock.Pause(At(70)));

        Check("carrying on does something", clock.StartOrResume(At(70)));
        Check("and it is running again", !clock.IsPaused);
        Eq("with the same fifteen minutes", TimeSpan.FromMinutes(15), clock.Remaining(At(70)));
        Eq("which now run from when it resumed", TimeSpan.FromMinutes(5), clock.Remaining(At(80)));
        Eq("and end fifteen minutes later", PomodoroEvent.FocusEnded, clock.Tick(At(85)));

        Check("pausing when nothing is running does nothing", !NewClock().Pause(Start));
    }

    /// <summary>
    /// What a second start does. The hot key is one key press and people press it
    /// twice; the answer must not be "throw the block away and begin again".
    /// </summary>
    private static void StartWhileRunningChecks()
    {
        Section("Starting a block while one is already running");

        var clock = NewClock(focus: 25);
        clock.StartOrResume(Start);

        Check("a second start changes nothing", !clock.StartOrResume(At(18)));
        Eq("the block is not restarted", TimeSpan.FromMinutes(7), clock.Remaining(At(18)));
        Eq("and it still ends when it always would", PomodoroEvent.FocusEnded, clock.Tick(At(25)));

        // Starting focus during a break is different: there is nothing to lose, and
        // somebody pressing start in the middle of a break means they are done with it.
        var breaking = NewClock(focus: 25, shortBreak: 5);
        breaking.StartOrResume(Start);
        breaking.Tick(At(25));
        Eq("a break is running", IslandTimerPhase.ShortBreak, breaking.Phase);

        Check("starting during a break does something", breaking.StartOrResume(At(27)));
        Eq("it abandons the break", IslandTimerPhase.Focus, breaking.Phase);
        Eq("for a whole focus block", TimeSpan.FromMinutes(25), breaking.Remaining(At(27)));
        Eq("and the tally is untouched", 1, breaking.CompletedBlocks);

        // Toggle is what the one hot key and the island's one button both call.
        var toggling = NewClock(focus: 25);
        Check("toggle starts when nothing is running", toggling.Toggle(Start));
        Eq("in focus", IslandTimerPhase.Focus, toggling.Phase);
        Check("toggle holds a running block", toggling.Toggle(At(5)));
        Check("it is held", toggling.IsPaused);
        Check("toggle carries on with a held one", toggling.Toggle(At(6)));
        Check("it is running", !toggling.IsPaused);
    }

    private static void SkipAndStopChecks()
    {
        Section("Skipping a block, and stopping the run");

        var clock = NewClock(focus: 25, shortBreak: 5);
        clock.StartOrResume(Start);

        Check("skipping does something", clock.Skip(At(18)));
        Eq("a skipped focus block still counts", 1, clock.CompletedBlocks);
        Eq("and the break follows it", IslandTimerPhase.ShortBreak, clock.Phase);
        Eq("at its full length from now", TimeSpan.FromMinutes(5), clock.Remaining(At(18)));

        Check("skipping the break does something", clock.Skip(At(20)));
        Eq("which goes back to focus", IslandTimerPhase.Focus, clock.Phase);
        Eq("and the tally is untouched", 1, clock.CompletedBlocks);

        // Skipping a held block starts the next one running, rather than leaving the
        // timer held on a block it has moved past.
        var held = NewClock(focus: 25);
        held.StartOrResume(Start);
        held.Pause(At(3));
        held.Skip(At(4));
        Check("skipping a held block leaves it running", !held.IsPaused);

        Check("stopping does something", clock.Stop());
        Eq("and nothing is running", IslandTimerPhase.Idle, clock.Phase);
        Eq("with nothing left", TimeSpan.Zero, clock.Remaining(At(30)));
        Eq("and the tally cleared", 0, clock.CompletedBlocks);

        Check("stopping again does nothing", !clock.Stop());
        Check("skipping nothing does nothing", !clock.Skip(Start));
    }

    private static void AutoStartChecks()
    {
        Section("What starts on its own, and what waits");

        // Both off: every transition sets the next block up and holds it.
        var manual = NewClock(focus: 25, shortBreak: 5, autoBreaks: false);
        manual.StartOrResume(Start);
        manual.Tick(At(25));

        Eq("the break is ready", IslandTimerPhase.ShortBreak, manual.Phase);
        Check("but waiting", manual.IsPaused);
        Eq("at its full length", TimeSpan.FromMinutes(5), manual.Remaining(At(25)));

        Check("and a button starts it", manual.StartOrResume(At(26)));
        Check("running now", !manual.IsPaused);
        Eq("ending five minutes after the button", PomodoroEvent.BreakEnded, manual.Tick(At(31)));

        // Both on: the cycle runs itself.
        var auto = NewClock(focus: 25, shortBreak: 5, autoBreaks: true, autoFocus: true);
        auto.StartOrResume(Start);
        auto.Tick(At(25));
        Check("the break starts itself", !auto.IsPaused);
        auto.Tick(At(30));
        Eq("and the next focus block follows", IslandTimerPhase.Focus, auto.Phase);
        Check("running", !auto.IsPaused);
        Eq("for the whole block", TimeSpan.FromMinutes(25), auto.Remaining(At(30)));
    }

    /// <summary>
    /// The laptop lid, closed in the middle of a block and opened at lunchtime. The
    /// cycle must not roll on through the afternoon it missed.
    /// </summary>
    private static void LapseChecks()
    {
        Section("A block the machine slept through");

        var clock = NewClock(focus: 25);
        clock.StartOrResume(Start);

        // Inside the grace: a late tick on a busy machine is still a normal end.
        var late = NewClock(focus: 25);
        late.StartOrResume(Start);
        Eq("a tick a minute late is an ordinary end",
            PomodoroEvent.FocusEnded, late.Tick(At(26)));

        Eq("hours later, the block has lapsed", PomodoroEvent.Lapsed, clock.Tick(At(240)));
        Eq("the run has stopped", IslandTimerPhase.Idle, clock.Phase);
        Eq("and nothing is on the island", TimeSpan.Zero, clock.Remaining(At(240)));
        Eq("a further tick says nothing", PomodoroEvent.None, clock.Tick(At(241)));

        // A break that lapsed is not a focus block, so nothing is credited for it.
        var onBreak = NewClock(focus: 1, shortBreak: 5);
        onBreak.StartOrResume(Start);
        onBreak.Tick(At(1));
        Eq("a lapsed break lapses too", PomodoroEvent.Lapsed, onBreak.Tick(At(240)));
        Eq("and nothing is on the island", IslandTimerPhase.Idle, onBreak.Phase);
    }

    /// <summary>
    /// What the island is handed. The clock is right and the readout is what anybody
    /// actually sees, so the two are worth checking separately.
    /// </summary>
    private static void ReadoutChecks()
    {
        Section("What the island is given to draw");

        var idle = IslandTimerState.Idle;
        Check("idle is not running", !idle.IsRunning);
        Eq("and has no label", "", idle.Label);

        var clock = NewClock(focus: 25);
        clock.StartOrResume(Start);

        var state = clock.Read(At(3));
        Check("a started block is running", state.IsRunning);
        Eq("it says focus", "Focus", state.Label);
        Eq("the clock reads the remainder", "22:00", state.Clock);
        Eq("the whole block is the total", TimeSpan.FromMinutes(25), state.Total);

        // Rounded up, so 0:00 appears only when the block has actually ended. A floor
        // here would show 0:00 for the last whole second of every block.
        Eq("a part second rounds up",
            "1:00", clock.Read(Start + TimeSpan.FromSeconds(25 * 60 - 59.6)).Clock);

        Eq("the last second still reads 0:01",
            "0:01", clock.Read(Start + TimeSpan.FromSeconds(25 * 60 - 1)).Clock);

        Eq("and the end reads 0:00", "0:00", clock.Read(At(25)).Clock);

        // An hour-and-a-half block is a legal setting, and mm:ss would read 90:00.
        var longBlock = NewClock(focus: 90);
        longBlock.StartOrResume(Start);
        Eq("an hour or more gets an hours figure", "1:30:00", longBlock.Read(Start).Clock);

        Near("a third of the way through is a third", 0.12, clock.Read(At(3)).Fraction);
        Near("the start is nothing", 0, clock.Read(Start).Fraction);
        Near("the end is all of it", 1, clock.Read(At(25)).Fraction);
        Near("an idle block has no fraction to draw", 0, idle.Fraction);

        var breaking = NewClock(focus: 1, shortBreak: 5, longBreak: 15, run: 2);
        breaking.StartOrResume(Start);
        breaking.Tick(At(1));
        Eq("a break says break", "Break", breaking.Read(At(1)).Label);

        breaking.Tick(At(6));
        breaking.StartOrResume(At(6));
        breaking.Tick(At(7));
        Eq("the long one says so", "Long break", breaking.Read(At(7)).Label);

        // The island redraws only when the value moves, so two readings of the same
        // instant must compare equal.
        Check("two readings of one instant are the same value",
            clock.Read(At(3)) == clock.Read(At(3)));

        Check("a second later is not", clock.Read(At(3)) != clock.Read(At(3.1)));
    }

    /// <summary>
    /// The settings round trip, including the files people hand-edit into nonsense.
    /// Inside a throwaway folder: nothing here touches the real pomodoro.json.
    /// </summary>
    private static void OptionsChecks()
    {
        Check("a file from before the switch existed gets quiet on",
            JsonSerializer.Deserialize<PomodoroOptions>("{\"FocusMinutes\":30}")?.SilenceNotifications == true);

        Section("The settings file");

        var fresh = new PomodoroOptions();
        Eq("a focus block is 25 minutes out of the box", 25, fresh.FocusMinutes);
        Eq("the break is 5", 5, fresh.ShortBreakMinutes);
        Eq("the long break is 15", 15, fresh.LongBreakMinutes);
        Eq("after four blocks", 4, fresh.BlocksBeforeLongBreak);
        Check("breaks start themselves", fresh.AutoStartBreaks);
        Check("the next focus block does not", !fresh.AutoStartFocus);

        // A zero-minute block would end on the tick it started; a run of one would
        // make every break the long one.
        var silly = new PomodoroOptions
        {
            FocusMinutes = 0,
            ShortBreakMinutes = -5,
            LongBreakMinutes = 9999,
            BlocksBeforeLongBreak = 1,
        };

        silly.Clamp();

        Eq("a zero-minute block is clamped up", 1, silly.FocusMinutes);
        Eq("so is a negative break", 1, silly.ShortBreakMinutes);
        Eq("an absurd long break is clamped down", 120, silly.LongBreakMinutes);
        Eq("and a run of one becomes two", 2, silly.BlocksBeforeLongBreak);

        // The round trip, in a folder that is deleted again.
        var folder = Path.Combine(Path.GetTempPath(), "islet-pomodoro-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            var file = Path.Combine(folder, "pomodoro.json");
            var written = new PomodoroOptions { FocusMinutes = 50, ShortBreakMinutes = 10, AutoStartFocus = true };

            File.WriteAllText(file, JsonSerializer.Serialize(written));
            var read = JsonSerializer.Deserialize<PomodoroOptions>(File.ReadAllText(file));

            Eq("the length comes back", 50, read?.FocusMinutes ?? 0);
            Eq("so does the break", 10, read?.ShortBreakMinutes ?? 0);
            Check("and the rule about what starts next", read?.AutoStartFocus == true);

            // An empty file, a truncated one, and one holding something else entirely.
            foreach (var junk in new[] { "", "{", "null", "[1,2,3]", "{\"FocusMinutes\":\"ages\"}" })
            {
                var survived = true;

                try
                {
                    var loaded = JsonSerializer.Deserialize<PomodoroOptions>(junk);
                    loaded?.Clamp();
                }
                catch (JsonException)
                {
                    // Which is exactly what Load catches and turns into the defaults.
                }
                catch (Exception)
                {
                    survived = false;
                }

                Check($"a file holding \"{junk}\" throws nothing Load does not catch", survived);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ------------------------------------------------------------------

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }

    private static void Near(string what, double expected, double actual, double tolerance = 0.005)
    {
        if (Math.Abs(expected - actual) <= tolerance)
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }
}
