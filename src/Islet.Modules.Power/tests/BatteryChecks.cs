// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Power.Tests;

internal static partial class Checks
{
    private static PowerOptions Wants(int? brightness = 50, Guid? plan = null, params string[] pause) => new()
    {
        BatteryMode = true,
        LowerBrightness = brightness is not null,
        Brightness = brightness ?? 50,
        ChangePlan = plan is not null,
        Plan = plan,
        PauseModules = [.. pause],
    };

    private static (FakeLaptop Laptop, BatteryMode Mode, string Note) New()
    {
        var laptop = new FakeLaptop();
        var note = Notes.New();
        return (laptop, new BatteryMode(laptop, note), note);
    }

    // ---- making the changes and putting them back ----

    private static void BatteryModeChecks()
    {
        Console.WriteLine("Battery mode");

        var (laptop, mode, note) = New();
        var before = laptop.State;
        laptop.Unplug();
        mode.Enter(Wants(50), onMains: false);
        Check("the screen is lowered", laptop.Screen == 50, $"{laptop.Screen}");
        Check("only the battery value is changed, so mains is right the moment the cable goes in",
            laptop.Plans[FakeLaptop.Balanced] is { Mains: 100, Battery: 50 });
        Check("there is a note on disk while it is on", File.Exists(note));
        laptop.PlugIn();
        Check("plugging in brightens the screen before Islet has done anything", laptop.Screen == 100);
        mode.Leave();
        Check("everything is as it was found", laptop.State == before, laptop.State);
        Check("the note is gone", !File.Exists(note));

        (laptop, mode, note) = New();
        before = laptop.State;
        laptop.Unplug();
        mode.Enter(Wants(50, FakeLaptop.Saver), onMains: false);
        Check("the chosen plan is in force", laptop.InForce == FakeLaptop.Saver);
        Check("the brightness lowered is the one of the plan being switched to",
            laptop.Screen == 50 && laptop.Plans[FakeLaptop.Balanced].Battery == 80);
        laptop.PlugIn();
        mode.Leave();
        Check("plan and both brightnesses are put back", laptop.State == before && laptop.Screen == 100, laptop.State);

        (laptop, mode, note) = New();
        laptop.Plans[FakeLaptop.Balanced].Battery = 30;
        before = laptop.State;
        laptop.Unplug();
        mode.Enter(Wants(50), onMains: false);
        Check("a screen that is already darker is not brightened", laptop.Screen == 30 && laptop.Changes == 0);
        Check("with nothing changed there is no note", mode.IsOn && !File.Exists(note));
        mode.Leave();
        Check("and nothing to put back", laptop.State == before && laptop.Changes == 0);

        (laptop, mode, _) = New();
        laptop.Unplug();
        mode.Enter(Wants(null, FakeLaptop.Balanced), onMains: false);
        Check("choosing the plan already in force changes nothing", laptop.Changes == 0);

        (laptop, mode, _) = New();
        laptop.Unplug();
        mode.Enter(Wants(50, new Guid("11111111-0000-0000-0000-000000000000")), onMains: false);
        Check("a plan that has been deleted is skipped and the brightness still lowered",
            laptop.InForce == FakeLaptop.Balanced && laptop.Screen == 50);

        (laptop, mode, note) = New();
        Directory.CreateDirectory(note + ".tmp");
        laptop.Unplug();
        mode.Enter(Wants(50, FakeLaptop.Saver), onMains: false);
        Check("if the note cannot be written, nothing is changed", laptop.Changes == 0 && laptop.Screen == 80);
        mode.Leave();
        Check("and leaving changes nothing either", laptop.Changes == 0);

        (laptop, mode, note) = New();
        before = laptop.State;
        laptop.Unplug();
        mode.Enter(Wants(50, FakeLaptop.Saver), onMains: false);
        laptop.PlugIn();
        laptop.RefusesBrightness = laptop.RefusesPlans = true;
        mode.Leave();
        Check("what Windows refuses to take back stays in the note", File.Exists(note));
        laptop.RefusesBrightness = laptop.RefusesPlans = false;
        new BatteryMode(laptop, note).RecoverIfInterrupted();
        Check("and is put back at the next start", laptop.State == before && !File.Exists(note), laptop.State);

        (laptop, mode, note) = New();
        before = laptop.State;
        laptop.Unplug();
        mode.Enter(Wants(50), onMains: false);
        laptop.RefusesBrightness = true;
        mode.Leave();
        laptop.RefusesBrightness = false;
        mode.Enter(Wants(40), onMains: false);
        mode.Leave();
        Check("or the next time it comes on, without mistaking its own value for the user's", laptop.State == before, laptop.State);

        (laptop, mode, note) = New();
        before = laptop.State;
        laptop.Unplug();
        mode.Enter(Wants(50), onMains: false);
        laptop.RefusesNext = 1;
        mode.Change(Wants(30), onMains: false);
        mode.Leave();
        Check("one refusal in the middle of an edit does not lose what the user had", laptop.State == before, laptop.State);

        // Edited while it is on.
        (laptop, mode, note) = New();
        before = laptop.State;
        laptop.Unplug();
        mode.Enter(Wants(50), onMains: false);
        laptop.Shown.Clear();
        mode.Change(Wants(30), onMains: false);
        Check("moving the level moves the screen", laptop.Screen == 30);
        Check("without a flash of the old brightness on the way", laptop.Shown.TrueForAll(s => s <= 50), string.Join(",", laptop.Shown));
        mode.Change(Wants(30, FakeLaptop.Saver), onMains: false);
        Check("choosing a plan while it is on switches to it", laptop.InForce == FakeLaptop.Saver && laptop.Screen == 30);
        mode.Change(Wants(null, FakeLaptop.Saver), onMains: false);
        Check("unticking brightness gives that plan its own back", laptop.Screen == 70);
        mode.Change(Wants(null), onMains: false);
        Check("unticking the plan gives the plan back", laptop.InForce == FakeLaptop.Balanced && laptop.Screen == 80);
        Check("and with nothing left the note goes", !File.Exists(note));
        laptop.PlugIn();
        mode.Leave();
        Check("after all that everything is as it was found", laptop.State == before, laptop.State);

        // Modules.
        (laptop, mode, note) = New();
        var modules = new FakePauser();
        mode.Modules = modules;
        mode.Enter(Wants(null, null, "clipboard", "mixer", "gone"), onMains: false);
        Check("a running module that was chosen is stopped, and nothing else", string.Join(" ", modules.Log) == "-clipboard");
        Check("modules leave no note, because a restart starts them anyway", !File.Exists(note));
        mode.Change(Wants(null, null, "watch"), onMains: false);
        Check("changing the choice starts one and stops the other", modules.Running.SetEquals(["clipboard"]));
        mode.Leave();
        Check("only what was stopped is started again", modules.Running.SetEquals(["clipboard", "watch"]) && !modules.Log.Contains("+mixer"));

        // The words.
        (laptop, mode, _) = New();
        laptop.Unplug();
        mode.Enter(Wants(50, FakeLaptop.Saver), onMains: false);
        Check("the page can say what was done",
            string.Join("; ", mode.Actions()) == "brightness 50%, was 70%; Power saver plan, was Balanced", string.Join("; ", mode.Actions()));
    }

    private static void ByHandChecks()
    {
        Console.WriteLine("What somebody changes by hand");

        var (laptop, mode, note) = New();
        laptop.Unplug();
        mode.Enter(Wants(50), onMains: false);
        laptop.Slide(65);
        laptop.PlugIn();
        mode.Leave();
        Check("a brightness set by hand stays", laptop.Screen == 65 && laptop.Plans[FakeLaptop.Balanced].Battery == 65);
        Check("and the note is gone", !File.Exists(note));

        (laptop, mode, note) = New();
        laptop.Unplug();
        mode.Enter(Wants(50, FakeLaptop.Saver), onMains: false);
        laptop.PickPlan(FakeLaptop.High);
        laptop.PlugIn();
        mode.Leave();
        Check("a plan picked by hand stays", laptop.InForce == FakeLaptop.High);
        Check("and the brightness of the plan that was left is still tidied up", laptop.Plans[FakeLaptop.Saver].Battery == 70);

        (laptop, mode, _) = New();
        laptop.Unplug();
        mode.Enter(Wants(50, FakeLaptop.Saver), onMains: false);
        laptop.Slide(65);
        laptop.PlugIn();
        mode.Leave();
        Check("one thing changed by hand does not stop the other being put back",
            laptop.InForce == FakeLaptop.Balanced && laptop.Plans[FakeLaptop.Saver].Battery == 65);

        (laptop, mode, _) = New();
        laptop.Unplug();
        mode.Enter(Wants(50), onMains: false);
        laptop.Slide(65);
        mode.Change(Wants(30), onMains: false);
        mode.Leave();
        Check("a level edited after a change by hand goes back to what the hand chose", laptop.Plans[FakeLaptop.Balanced].Battery == 65);

        (laptop, mode, _) = New();
        var before = laptop.State;
        mode.Enter(Wants(50), onMains: true);
        Check("switched on by hand while plugged in, the screen is lowered too", laptop.Screen == 50);
        laptop.Unplug();
        Check("and stays lowered when the cable comes out", laptop.Screen == 50);
        laptop.PlugIn();
        mode.Leave();
        Check("and both values are put back", laptop.State == before && laptop.Screen == 100, laptop.State);
    }

    // ---- game mode and battery mode together ----

    private static void GameModeChecks()
    {
        Console.WriteLine("Game mode and battery mode at once");

        var options = Wants(50, FakeLaptop.Saver);

        var (laptop, mode, _) = New();
        var before = laptop.State;
        laptop.StartGame();
        laptop.Unplug();
        mode.Enter(options, onMains: false);
        Check("game first: the game keeps its plan", laptop.InForce == FakeLaptop.High);
        Check("game first: the screen is lowered all the same", laptop.Screen == 50);
        laptop.EndGame();
        Check("game first: when it ends, the battery plan is what is left, and still dim",
            laptop.InForce == FakeLaptop.Saver && laptop.Screen == 50);
        laptop.PlugIn();
        mode.Leave();
        Check("game first, game ends first: all as it was found", laptop.State == before, laptop.State);

        (laptop, mode, _) = New();
        laptop.StartGame();
        laptop.Unplug();
        mode.Enter(options, onMains: false);
        laptop.PlugIn();
        mode.Leave();
        Check("game first: plugging in does not take the game's plan", laptop.InForce == FakeLaptop.High && laptop.Screen == 95);
        laptop.EndGame();
        Check("game first, battery ends first: all as it was found", laptop.State == before, laptop.State);

        (laptop, mode, _) = New();
        laptop.Unplug();
        mode.Enter(options, onMains: false);
        laptop.StartGame();
        laptop.EndGame();
        Check("battery first: after the game the battery plan is back", laptop.InForce == FakeLaptop.Saver);
        laptop.PlugIn();
        mode.Leave();
        Check("battery first, game ends first: all as it was found", laptop.State == before, laptop.State);

        // The one that goes wrong if each simply puts back what it found: game mode remembers
        // the battery plan, and restores it to a laptop that is plugged in.
        (laptop, mode, _) = New();
        laptop.Unplug();
        mode.Enter(options, onMains: false);
        laptop.StartGame();
        laptop.PlugIn();
        mode.Leave();
        Check("battery first: plugging in during the game leaves the game its plan", laptop.InForce == FakeLaptop.High);
        laptop.EndGame();
        Check("battery first, battery ends first: not left on the battery plan", laptop.InForce == FakeLaptop.Balanced);
        Check("and all as it was found", laptop.State == before, laptop.State);

        // Windows refused the game its plan, so nothing covers the one underneath.
        (laptop, mode, _) = New();
        laptop.StartGame(highAllowed: false);
        laptop.Unplug();
        mode.Enter(options, onMains: false);
        Check("a game without a plan of its own does not hold the battery plan off", laptop.InForce == FakeLaptop.Saver && laptop.Screen == 50);
        laptop.PlugIn();
        mode.Leave();
        laptop.EndGame();
        Check("and that too ends as it was found", laptop.State == before, laptop.State);
    }

    // ---- being killed ----

    /// <summary>
    /// Kills it after every single change there is, starts again, and looks. With the game
    /// and without, with the cable in or out at the next start.
    /// </summary>
    private static void KilledChecks()
    {
        Console.WriteLine("Killed at every possible moment");

        foreach (var (name, game) in new[] { ("no game", 0), ("a game started first", 1), ("a game started after", 2) })
        {
            var moments = 0;
            var wrong = new List<string>();

            for (var after = 0; ; after++)
            {
                var (laptop, mode, note) = New();
                var before = laptop.State;
                var finished = false;

                if (game == 1) laptop.StartGame();
                laptop.Unplug();
                laptop.DiesAfter = after;

                try
                {
                    mode.Enter(Wants(50, FakeLaptop.Saver), onMains: false);
                    if (game == 2) laptop.StartGame();
                    mode.Change(Wants(30, FakeLaptop.Saver), onMains: false);
                    laptop.PlugIn();
                    mode.Leave();
                    finished = true;
                }
                catch (KilledException)
                {
                    moments++;
                }

                laptop.DiesAfter = null;
                if (after % 2 == 0) laptop.PlugIn();

                // A new start: game mode's note first, then this one's. In that order.
                laptop.EndGame();
                new BatteryMode(laptop, note).RecoverIfInterrupted();

                if (laptop.State != before) wrong.Add($"after {after}: {laptop.State}");
                if (File.Exists(note)) wrong.Add($"after {after}: the note was left behind");
                if (finished) break;
            }

            Check($"{name}: all {moments} of them recover to what was found", moments > 4 && wrong.Count == 0, string.Join(" | ", wrong));
        }

        var (one, first, path) = New();
        one.Unplug();
        first.Enter(Wants(50), onMains: false);
        one.Slide(65);
        new BatteryMode(one, path).RecoverIfInterrupted();
        Check("after a kill, what was changed by hand still stays", one.Screen == 65 && !File.Exists(path));

        (one, first, path) = New();
        one.Unplug();
        first.Enter(Wants(50), onMains: false);
        var changes = one.Changes;
        first.RecoverIfInterrupted();
        Check("recovery does not touch a battery mode that is on", one.Changes == changes && File.Exists(path));

        foreach (var (what, text) in new[]
        {
            ("half a note", "{ \"Plan\": { \"Fou"), ("an empty note", ""), ("a note saying null", "null"),
            ("a note with nothing in it", "{}"), ("a note about somebody else's thing", "[1,2]"),
        })
        {
            (one, first, path) = New();
            AtomicFile.WriteAllText(path, text);
            first.RecoverIfInterrupted();
            Check($"{what} changes nothing and is cleared away", one.Changes == 0 && !File.Exists(path));
        }
    }

    /// <summary>
    /// Thousands of evenings in no sensible order. As long as nobody touches the brightness
    /// or the plan by hand, ending plugged in with no game has to be where it started.
    /// </summary>
    private static void MuddleChecks()
    {
        Console.WriteLine("In any order at all");

        // Each has a laptop and a note of its own, so several can go at once. The note is a real
        // file, written without waiting for the disk to confirm it.
        Directory.CreateDirectory(Path.GetDirectoryName(Notes.New())!);
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 3000, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var random = new Random(seed);
            var laptop = new FakeLaptop();
            var note = Notes.New();
            var mode = new BatteryMode(laptop, note) { Write = File.WriteAllText };
            var before = laptop.State;
            var story = new List<string>();

            for (var step = 0; step < 14; step++)
            {
                switch (random.Next(6))
                {
                    case 0: laptop.Unplug(); Do("unplug"); break;
                    case 1: laptop.PlugIn(); Do("plug in"); break;
                    case 2: if (!laptop.GameOn) laptop.StartGame(random.Next(3) > 0); Do("game"); break;
                    case 3: laptop.EndGame(); Do("game over"); break;
                    case 4: mode.Enter(Some(), laptop.Read() == PowerSource.Mains); Do("on"); break;
                    default:
                        if (random.Next(2) == 0) mode.Change(Some(), laptop.Read() == PowerSource.Mains);
                        else mode.Leave();
                        Do("edit or off");
                        break;
                }
            }

            mode.Leave();
            laptop.EndGame();
            laptop.PlugIn();
            if (laptop.State != before || File.Exists(note)) wrong.Add($"seed {seed}: {laptop.State} after {string.Join(", ", story)}");
            return;

            void Do(string what) => story.Add(what);

            PowerOptions Some() => Wants(
                random.Next(4) == 0 ? null : random.Next(2, 9) * 10,
                random.Next(3) switch { 0 => null, 1 => FakeLaptop.Saver, _ => FakeLaptop.High });
        });

        Check("3000 muddles all end as they began", wrong.IsEmpty, string.Join(" | ", wrong.Take(3)));
    }

    // ---- the cable ----

    private static void CableChecks()
    {
        Console.WriteLine("The cable");

        var options = Wants(50);
        var (laptop, delay, mode, watch) = Watching(options);
        Check("it listens to Windows", laptop.Listening);
        delay.Pass();
        Check("plugged in at the start, nothing happens", !mode.IsOn);

        var told = 0;
        watch.Changed += () => told++;
        laptop.Unplug();
        Check("unplugging waits first", !mode.IsOn && delay.Waiting);
        delay.Pass();
        Check("and then it is on, and says so", mode.IsOn && laptop.Screen == 50 && told == 1);
        var started = delay.Started;
        for (var i = 0; i < 20; i++) laptop.Mention();
        Check("Windows mentioning the charge starts no wait and changes nothing", delay.Started == started && mode.IsOn);
        laptop.PlugIn();
        delay.Pass();
        Check("plugging in puts it back", !mode.IsOn && laptop.Plans[FakeLaptop.Balanced].Battery == 80);
        Check("nothing is left waiting", !delay.Waiting);

        var changes = laptop.Changes;
        for (var i = 0; i < 10; i++)
        {
            laptop.Unplug();
            laptop.PlugIn();
        }

        delay.Pass();
        Check("a loose cable that ends plugged in does nothing at all", laptop.Changes == changes && !mode.IsOn);

        laptop.Unplug();
        started = delay.Started;
        for (var i = 0; i < 5; i++) laptop.Mention();
        Check("a mention during the wait does not start it again", delay.Waiting && delay.Started == started);
        delay.Pass();
        laptop.PlugIn();
        laptop.Unplug();
        delay.Pass();
        Check("a flicker while on battery leaves it on", mode.IsOn && !delay.Waiting);

        laptop.MoveCable(PowerSource.Unknown);
        delay.Pass();
        Check("not knowing is not a change", mode.IsOn);

        // By hand.
        laptop.MoveCable(PowerSource.Battery);
        delay.Pass();
        watch.Turn(false);
        Check("switched off by hand on battery, it goes off", !mode.IsOn && laptop.Screen == 80);
        laptop.Mention();
        watch.OptionsChanged();
        Check("and stays off while the cable is out", !mode.IsOn);
        laptop.PlugIn();
        delay.Pass();
        laptop.Unplug();
        delay.Pass();
        Check("and comes on by itself the next time", mode.IsOn);

        laptop.PlugIn();
        delay.Pass();
        watch.Turn(true);
        Check("switched on by hand while plugged in, it comes on", mode.IsOn && laptop.Screen == 50);
        laptop.Unplug();
        delay.Pass();
        Check("stays on when the cable comes out", mode.IsOn);
        laptop.PlugIn();
        delay.Pass();
        Check("and ends when it goes in", !mode.IsOn && laptop.Screen == 100);

        // Edited.
        laptop.Unplug();
        delay.Pass();
        options.Brightness = 20;
        watch.OptionsChanged();
        Check("an edit takes effect while it is on", laptop.Screen == 20);
        options.LowerBrightness = false;
        watch.OptionsChanged();
        Check("unticking everything turns it off", !mode.IsOn && !watch.CanBeUsed && laptop.Screen == 80);
        options.LowerBrightness = true;
        watch.OptionsChanged();
        Check("ticking something again turns it on", mode.IsOn);

        watch.Dispose();
        Check("closing puts everything back and stops listening",
            !mode.IsOn && !laptop.Listening && laptop.Plans[FakeLaptop.Balanced].Battery == 80);

        // Starting on battery.
        (laptop, delay, mode, watch) = Watching(Wants(50), before: l => l.Unplug());
        Check("started on battery it waits too, so the other modules are up first", !mode.IsOn && delay.Waiting);
        watch.Turn(true);
        delay.Pass();
        Check("and finding out where the cable is does not undo what was asked by hand", mode.IsOn);
        laptop.PlugIn();
        watch.Dispose();
        delay.Pass();
        Check("a wait left over from before closing does nothing", !mode.IsOn && !delay.Waiting);

        (laptop, delay, mode, watch) = Watching(Wants(50), before: l => { l.HasBatteryNow = false; l.MoveCable(PowerSource.Mains); });
        delay.Pass();
        watch.Turn(true);
        Check("with no battery it cannot be turned on", !mode.IsOn && !watch.CanBeUsed);
        watch.Dispose();

        static (FakeLaptop, FakeDelay, BatteryMode, BatteryWatch) Watching(PowerOptions options, Action<FakeLaptop>? before = null)
        {
            var (laptop, mode, _) = New();
            before?.Invoke(laptop);
            var delay = new FakeDelay();
            return (laptop, delay, mode, new BatteryWatch(laptop, delay, mode, () => options));
        }
    }

    // ---- stopping modules, with the real host ----

    private static void PauserChecks()
    {
        Console.WriteLine("Stopping modules");

        var host = new ModuleHost();
        var clipboard = new FakeModule("clipboard", "Clipboard");
        var watch = new FakeModule("watch", "Watched windows");
        host.Register(clipboard);
        host.Register(watch);
        host.Register(new FakeModule("game-mode", "Game mode"));
        host.Register(new FakeModule("camera", "Camera", available: false));
        host.Register(new FakeModule(PowerModule.ModuleId, "Battery mode"));
        host.StartAll();

        var off = new HashSet<string>(StringComparer.Ordinal);
        var pauser = new ModulePauser(host, m => !off.Contains(m.Id));

        Check("offers every module but itself, game mode and what cannot run",
            pauser.Candidates().Select(c => c.Id).SequenceEqual(["clipboard", "watch"]));
        Check("and will not stop those two if a file asks for it", !pauser.Pause("game-mode") && !pauser.Pause(PowerModule.ModuleId));
        Check("a name it has never heard of is not an error", !pauser.Pause("nope"));

        Check("stops a running one", pauser.Pause("clipboard") && !host.IsRunning("clipboard"));
        Check("one that is already stopped was not stopped by this", !pauser.Pause("clipboard"));
        pauser.Resume("clipboard");
        Check("does not start it from inside the call", !host.IsRunning("clipboard"));
        Drain();
        Check("but straight afterwards", host.IsRunning("clipboard") && clipboard.Starts == 2);

        pauser.Pause("clipboard");
        pauser.Resume("clipboard");
        Check("asked again before it had started, it is still stopped and still ours", pauser.Pause("clipboard"));
        Drain();
        Check("and does not come back until it is resumed", !host.IsRunning("clipboard"));
        pauser.Resume("clipboard");
        Drain();
        Check("and then does", host.IsRunning("clipboard"));

        pauser.Pause("clipboard");
        off.Add("clipboard");
        pauser.Resume("clipboard");
        Drain();
        Check("one the user has since switched off stays off", !host.IsRunning("clipboard"));
        off.Clear();

        host.Start(clipboard);
        pauser.Pause("clipboard");
        host.Start(clipboard);
        var starts = clipboard.Starts;
        pauser.Resume("clipboard");
        Drain();
        Check("one the user has since started is not started twice", clipboard.Starts == starts && host.IsRunning("clipboard"));

        // Closing Islet: the host stops every module in turn, battery mode among them.
        pauser.Pause("clipboard");
        starts = clipboard.Starts;
        var ran = false;
        var thread = new System.Threading.Thread(() =>
        {
            var closing = new ModulePauser(host, _ => true);
            closing.Pause("watch");
            Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                closing.Resume("watch");
                host.StopAll();
                ran = true;
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        thread.Join();
        Check("closing Islet does not start one again on the way out", ran && watch.Starts == 1 && !host.IsRunning("watch"));
    }

    /// <summary>Lets the dispatcher do everything it has been left to do.</summary>
    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
}
