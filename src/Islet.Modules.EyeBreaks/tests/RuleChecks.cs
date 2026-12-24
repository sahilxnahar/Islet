// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.EyeBreaks.Tests;

internal static partial class Checks
{
    /// <summary>A computer that is whatever the check says, and a clock that is moved by hand.</summary>
    private sealed class PretendWorld : IWorld
    {
        public TimeSpan Clock { get; set; } = TimeSpan.FromDays(3);

        public TimeSpan Idle { get; set; }

        public bool IsLocked { get; set; }

        internal Hold Hold { get; set; }

        /// <summary>How often Windows was asked the slow questions.</summary>
        internal int Asked { get; private set; }

        public Hold Busy(bool quietToo)
        {
            Asked++;
            return Hold == Hold.DoNotDisturb && !quietToo ? Hold.None : Hold;
        }
    }

    private static (PretendWorld World, BreakEngine Engine) Set(EyeBreakOptions? options = null)
    {
        var world = new PretendWorld();
        return (world, new BreakEngine(world, options ?? new EyeBreakOptions()));
    }

    /// <summary>Time goes by as it does in earnest: a tick as often as the rules ask for one.</summary>
    private static void Go(this BreakEngine engine, PretendWorld world, double minutes, bool away = false)
    {
        var until = world.Clock + TimeSpan.FromMinutes(minutes);
        while (world.Clock < until)
        {
            var step = engine.Next < until - world.Clock ? engine.Next : until - world.Clock;
            world.Clock += step;
            world.Idle = away ? world.Idle + step : TimeSpan.FromSeconds(2);
            engine.Tick();
        }
    }

    /// <summary>To the next break, and how many minutes that took. A day at the most.</summary>
    private static double ToBreak(this BreakEngine engine, PretendWorld world)
    {
        var began = world.Clock;
        while (engine.Phase != Phase.Break && world.Clock - began < TimeSpan.FromDays(1)) engine.Go(world, engine.Next.TotalMinutes);
        return (world.Clock - began).TotalMinutes;
    }

    private static void CountingChecks()
    {
        var (world, engine) = Set();
        engine.Go(world, 19.7);
        Check("nothing for the first 20 minutes", engine.Phase == Phase.Counting);
        Check("and Windows is not asked the slow questions for that long", world.Asked == 0);
        engine.Go(world, 0.5);
        Check("then a break", engine.Phase == Phase.Break && !engine.IsLong);
        Check("of 20 seconds", engine.Left.TotalSeconds is > 18 and <= 20, engine.Left.ToString());
        Check("one tick each 15 s while counting, and each second during a break", BreakEngine.Slow.TotalSeconds == 15 && engine.Next.TotalSeconds == 1);
        engine.Go(world, 0.5);
        Check("which ends by itself", engine.Phase == Phase.Counting && engine.Next == BreakEngine.Slow);
        var next = engine.ToBreak(world);
        Check("and the next is 20 minutes later", next is > 19.5 and < 20.5, $"{next:0.00}");

        (world, engine) = Set(new EyeBreakOptions { EveryMinutes = 45, Seconds = 60 });
        next = engine.ToBreak(world);
        Check("somebody can choose 45 minutes, and a minute", next is > 44.7 and < 45.3 && engine.Left.TotalSeconds > 58, $"{next:0.00}");

        (world, engine) = Set();
        engine.Go(world, 18);
        engine.Apply(new EyeBreakOptions { EveryMinutes = 10 });
        engine.Go(world, 0.25);
        Check("a shorter time counts what has been used already", engine.Phase == Phase.Break);
        (world, engine) = Set();
        engine.Go(world, 18);
        engine.Apply(new EyeBreakOptions { EveryMinutes = 30 });
        next = engine.ToBreak(world);
        Check("and so does a longer one", next is > 11.7 and < 12.6, $"{next:0.00}");
    }

    private static void AwayChecks()
    {
        var (world, engine) = Set();
        engine.Go(world, 15);
        engine.Go(world, 1.5, away: true);
        engine.Go(world, 1);
        Check("a minute and a half without a touch is somebody reading", engine.UntilNext.TotalMinutes is > 2 and < 3, engine.UntilNext.ToString());

        (world, engine) = Set();
        engine.Go(world, 15);
        engine.Go(world, 10, away: true);
        Check("ten minutes away and it starts again", engine.UntilNext.TotalMinutes == 20 && engine.Phase == Phase.Counting, engine.UntilNext.ToString());
        engine.Go(world, 300, away: true);
        Check("nothing comes while nobody is there", engine.Phase == Phase.Counting && engine.UntilNext.TotalMinutes == 20);
        var next = engine.ToBreak(world);
        Check("and it counts from when somebody is back", next is > 19.5 and < 20.5, $"{next:0.00}");

        // Asleep: the clock goes on and nothing ticks.
        (world, engine) = Set();
        engine.Go(world, 15);
        world.Clock += TimeSpan.FromHours(7);
        world.Idle = TimeSpan.FromSeconds(1);
        engine.Tick();
        Check("a night's sleep of the computer is time away", engine.UntilNext.TotalMinutes == 20 && engine.Phase == Phase.Counting);

        (world, engine) = Set();
        engine.Go(world, 10);
        world.IsLocked = true;
        engine.Go(world, 1);
        Check("the lock screen does not count as use", engine.UntilNext.TotalMinutes is > 9.9 and < 10.1, engine.UntilNext.ToString());

        // A film: nobody touches anything, and the screen is looked at all the same.
        foreach (var film in new[] { Hold.FullScreen, Hold.ScreenHeldOn, Hold.Microphone })
        {
            (world, engine) = Set();
            world.Hold = film;
            engine.Go(world, 45, away: true);
            Check($"a film of 45 minutes is use of the screen, though nobody touches anything ({film})", engine.Phase == Phase.Waiting && engine.Hold == film);
            world.Hold = Hold.None;
            world.Idle = TimeSpan.Zero;
            engine.Go(world, 0.3);
            Check("  and the break comes when it is over", engine.Phase == Phase.Break);
        }

        (world, engine) = Set();
        world.Hold = Hold.DoNotDisturb;
        engine.Go(world, 45, away: true);
        Check("Do Not Disturb with nobody there is nobody there", engine.Phase == Phase.Counting && engine.UntilNext.TotalMinutes == 20);

        (world, engine) = Set();
        engine.ToBreak(world);
        engine.Go(world, 0.2, away: true);
        Check("looking away during a break does not end it", engine.Phase == Phase.Break);
        world.IsLocked = true;
        engine.Tick();
        Check("locking the computer does", engine.Phase == Phase.Counting && engine.UntilNext.TotalMinutes == 20);
    }

    private static void WaitingChecks()
    {
        foreach (var hold in new[] { Hold.FullScreen, Hold.ScreenHeldOn, Hold.Microphone, Hold.DoNotDisturb })
        {
            var (world, engine) = Set();
            engine.Go(world, 19);
            world.Hold = hold;
            engine.Go(world, 90);
            Check($"one that is due waits, however long it takes: {hold}", engine.Phase == Phase.Waiting && engine.Hold == hold);
            Check("  with the slow timer", engine.Next == BreakEngine.Slow);
            Check("  and the page says so", Wording.Now(engine).StartsWith("A break is due", StringComparison.Ordinal));
            world.Hold = Hold.None;
            engine.Go(world, 0.25);
            Check("  it comes afterwards, once", engine.Phase == Phase.Break);
            engine.Go(world, 0.5);
            Check("  and the next is a whole stretch away", engine.UntilNext.TotalMinutes > 19);
        }

        var (w, e) = Set();
        e.ToBreak(w);
        w.Hold = Hold.Microphone;
        e.Go(w, 3 / 60.0);
        Check("a call that comes in during a break sends it away within three seconds", e.Phase == Phase.Waiting);
        w.Hold = Hold.None;
        e.Go(w, 0.25);
        Check("and it is had afterwards", e.Phase == Phase.Break);

        (w, e) = Set();
        e.Go(w, 19);
        w.Hold = Hold.FullScreen;
        e.Go(w, 5);
        w.Hold = Hold.None;
        e.Go(w, 5, away: true);
        Check("one that was waiting is not kept for somebody who went away", e.Phase == Phase.Counting && e.UntilNext.TotalMinutes == 20);
    }

    private static void AnswerChecks()
    {
        var (world, engine) = Set();
        engine.ToBreak(world);
        engine.Skip();
        Check("skipped, it is gone at once", engine.Phase == Phase.Counting && engine.UntilNext.TotalMinutes == 20);
        var next = engine.ToBreak(world);
        Check("and the next comes after the usual time", next is > 19.5 and < 20.5, $"{next:0.00}");

        engine.Later();
        Check("in five minutes: gone at once", engine.Phase == Phase.Later);
        next = engine.ToBreak(world);
        Check("and back in five minutes", next is > 4.9 and < 5.4, $"{next:0.00}");
        engine.Later();
        next = engine.ToBreak(world);
        Check("as often as somebody asks", next is > 4.9 and < 5.4, $"{next:0.00}");
        engine.Later();
        world.Hold = Hold.Microphone;
        engine.Go(world, 6);
        Check("after five minutes it waits for a call as well", engine.Phase == Phase.Waiting);
        engine.Skip();
        Check("one that waits can be skipped", engine.Phase == Phase.Counting && engine.UntilNext.TotalMinutes == 20);

        (world, engine) = Set();
        engine.Skip();
        engine.Later();
        Check("with no break there is nothing to answer", engine.Phase == Phase.Counting && engine.UntilNext.TotalMinutes == 20);
        world.Hold = Hold.FullScreen;
        engine.Now();
        engine.Go(world, 0.1);
        Check("one that is asked for comes at once, whatever is going on", engine.Phase == Phase.Break);
        engine.Later();
        world.Hold = Hold.None;
        next = engine.ToBreak(world);
        Check("and can be put off like any other", next is > 4.9 and < 5.4, $"{next:0.00}");

        (world, engine) = Set();
        engine.Go(world, 15);
        engine.Pause();
        engine.Go(world, 200);
        Check("paused, nothing comes", engine.Phase == Phase.Paused);
        engine.Now();
        Check("unless it is asked for", engine.Phase == Phase.Break);
        engine.Pause();
        engine.Resume();
        next = engine.ToBreak(world);
        Check("and afterwards it counts from nothing", next is > 19.5 and < 20.5, $"{next:0.00}");
    }

    private static void LongChecks()
    {
        var (world, engine) = Set(new EyeBreakOptions { LongBreaks = true });
        var kinds = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            engine.ToBreak(world);
            kinds.Add(engine.IsLong ? "long" : "short");
            if (i == 2) Check("the long one is five minutes", engine.Left.TotalMinutes is > 4.9 and <= 5, engine.Left.ToString());
            while (engine.Phase == Phase.Break) engine.Go(world, 1 / 60.0);
        }

        Check("two short ones and then a long one, which takes the place of the third", string.Join(' ', kinds) == "short short long short short long", string.Join(' ', kinds));

        (world, engine) = Set();
        engine.Go(world, 400);
        Check("without the tick there is never a long one", !engine.IsLong);

        (world, engine) = Set(new EyeBreakOptions { LongBreaks = true });
        engine.Go(world, 50);
        engine.Go(world, 3, away: true);
        engine.ToBreak(world);
        Check("three minutes away are not a long break", engine.IsLong || engine.UntilNext.TotalMinutes < 1);
        (world, engine) = Set(new EyeBreakOptions { LongBreaks = true });
        engine.Go(world, 50);
        engine.Go(world, 6, away: true);
        engine.ToBreak(world);
        engine.Skip();
        engine.ToBreak(world);
        Check("but six are, and it starts again from nothing", !engine.IsLong);

        (world, engine) = Set(new EyeBreakOptions { LongBreaks = true, EveryMinutes = 240, LongEveryMinutes = 45 });
        var next = engine.ToBreak(world);
        Check("a long one comes without the short ones too", engine.IsLong && next is > 44.7 and < 45.3, $"{next:0.00}");
        engine.Later();
        next = engine.ToBreak(world);
        Check("and is still a long one five minutes later", engine.IsLong && next is > 4.9 and < 5.4, $"{next:0.00}");
        engine.Skip();
        next = engine.ToBreak(world);
        Check("skipped, the next long one is as far away as ever", engine.IsLong && next is > 44.7 and < 45.3, $"{next:0.00}");
    }
}
