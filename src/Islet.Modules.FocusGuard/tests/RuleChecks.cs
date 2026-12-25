// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Modules.Usage;
using Islet.Shared;

namespace Islet.Modules.FocusGuard.Tests;

internal static partial class Checks
{
    private static (GuardEngine Engine, PretendWorld World) Made(FocusGuardOptions? options = null)
    {
        var world = new PretendWorld();
        return (new GuardEngine(() =>
        {
            world.IsOpen = true;
            world.Opened++;
            return world;
        }, options ?? Both()), world);
    }

    private static (GuardEngine Engine, PretendWorld World) On(FocusGuardOptions? options = null, double minutes = 25)
    {
        var made = Made(options);
        made.Engine.StartOwn(Minutes(minutes));
        return made;
    }

    private static string Text(GuardEngine e) => e.Saying is { } s ? $"{s.What} {s.About.Name}" : "nothing";

    private static void Is(string what, GuardEngine engine, string expected) => Check($"{what}: {expected}", Text(engine) == expected, Text(engine));

    private static void Did(string what, PretendWorld world, params string[] expected) =>
        Check($"{what}: {(expected.Length == 0 ? "nothing is done to a window" : string.Join(", ", expected))}", world.Did.SequenceEqual(expected), string.Join(", ", world.Did));

    private static void OfferChecks()
    {
        var (engine, world) = Made();
        world.To(Chat);
        Is("no block", engine, "nothing");
        Check("and nobody even looks", world is { Opened: 0, Looks: 0 });

        engine.StartOwn(Minutes(25));
        Is("a block starts with one in front", engine, "Offer Chat");
        world.To(Editor);
        Is("another program", engine, "nothing");
        Check("a program that is not on the list is not asked about anything further", world.BusyAsked == 1, $"{world.BusyAsked}");
        world.To(Chat);
        Is("back again", engine, "Offer Chat");
        var first = engine.Saying;
        world.Pass(Minutes(1));
        Check("a minute later it is the same notice, and not a new one", ReferenceEquals(first, engine.Saying));
        world.To(Game);
        Is("straight to the other one", engine, "Offer Game");
        world.ToWindows();
        Is("the desktop", engine, "nothing");
        world.To(Game);
        world.To(Game, 2);
        Check("another window of the same program is what is asked about now", engine.Saying is { } s && s.Window == world.Front()!.Value.Window);
        Did("all that time", world);

        world.To(Islet);
        Is("Islet comes to the front, to be answered with", engine, "Offer Game");
        world.To(Editor);
        Is("and then something else", engine, "nothing");

        var noise = 0;
        engine.Changed += () => noise++;
        for (var i = 0; i < 50; i++) world.To(Editor);
        Check("programs that are not on the list make no noise", noise == 0, $"{noise}");
        Check("and there is no timer but the end of the block", world.Wake > Minutes(20), $"{world.Wake}");

        engine.Apply(Both().Without("chat.exe"));
        world.To(Chat);
        Is("taken off the list", engine, "nothing");
        engine.Apply(Both());
        Is("and put on it while it is in front", engine, "Offer Chat");
        engine.Dispose();
    }

    private static void AnswerChecks()
    {
        var (engine, world) = On();
        world.To(Editor);
        world.To(Chat);
        engine.BackToWork();
        world.Settle();
        Did("back to work", world, "put away chat.exe");
        Is("and the notice is gone", engine, "nothing");
        Check("the editor is in front", world.Front()?.Program == Editor);
        world.Pass(Minutes(1));
        Is("a minute later", engine, "nothing");
        world.To(Chat);
        Is("opened again", engine, "Offer Chat");

        engine.FiveMinutes();
        Is("five minutes", engine, "nothing");
        world.Pass(Minutes(4.9));
        Is("after 4.9 of them", engine, "nothing");
        world.Pass(Minutes(0.2));
        Is("after five", engine, "Offer Chat");
        engine.FiveMinutes();
        world.To(Game);
        Is("the other program is not part of that", engine, "Offer Game");
        world.To(Editor);
        world.Pass(Minutes(6));
        Is("five minutes are over and it is not in front", engine, "nothing");
        world.To(Chat);
        Is("until it is", engine, "Offer Chat");

        engine.Allow();
        world.To(Editor);
        world.To(Chat);
        world.Pass(Minutes(5));
        Is("allowed", engine, "nothing");
        engine.StartOwn(Minutes(10));
        Is("a longer block, started over the one that is on, is still that block", engine, "nothing");
        world.Pass(Minutes(11));
        engine.StartOwn(Minutes(10));
        Is("the next block asks again", engine, "Offer Chat");

        engine.Close();
        Is("closed", engine, "nothing");
        Did("all of that", world, "put away chat.exe");

        // Answers that come late.
        world.To(Editor);
        engine.BackToWork();
        engine.FiveMinutes();
        engine.Allow();
        world.To(Chat);
        Is("answers to nothing change nothing", engine, "Offer Chat");
        world.To(Islet);
        engine.BackToWork();
        Did("back to work, by the palette in front of it", world, "put away chat.exe", "put away chat.exe");
        engine.Dispose();

        (engine, world) = On();
        world.To(Chat);
        world.Hold = Hold.Asking;
        engine.BackToWork();
        Did("back to work, and it has begun to ask something", world);
        Check("which is what it says", engine.Hold == Hold.Asking);
        engine.Dispose();
    }

    private static void LeftAloneChecks()
    {
        foreach (var strict in new[] { false, true })
        {
            foreach (var hold in new[] { Hold.FullScreen, Hold.Call, Hold.Asking })
            {
                var (engine, world) = On(Both(strict));
                world.To(Editor);
                world.Hold = hold;
                world.To(Chat);
                world.Pass(Minutes(3));
                Is($"{hold}{(strict ? ", strict" : "")}", engine, "nothing");
                Did("  and", world);
                Check("  the page can say why", engine.Hold == hold);
                Check("  it looks again only now and then", world.Wake <= GuardEngine.HeldLook && world.BusyAsked <= 13, $"{world.BusyAsked}");
                world.Hold = Hold.None;
                world.Pass(Seconds(16));
                Is("  when that is over", engine, strict ? "PutAway Chat" : "Offer Chat");
                engine.Dispose();
            }

            // Whatever a file says, or a program calls itself.
            foreach (var key in new[] { "explorer.exe", "taskmgr.exe", "systemsettings.exe", "consent.exe", "lockapp.exe", "islet.exe", "credentialuibroker.exe", "narrator.exe" })
            {
                var (engine, world) = On(new FocusGuardOptions { Programs = [new ProgramId(key, "Something")], Strict = strict });
                world.To(new ProgramId(key, "Something"));
                world.Pass(Minutes(1));
                Check($"{key} is never asked about or put away{(strict ? ", strict" : "")}", engine.Saying is null && world.Did.Count == 0 && world.BusyAsked == 0);
                engine.Dispose();
            }
        }

        var (one, there) = On();
        there.To(Chat);
        there.Hold = Hold.FullScreen;
        there.Pass(Seconds(3.1));
        Is("the notice is up and the film goes full screen", one, "nothing");
        one.Dispose();
    }

    private static void StrictChecks()
    {
        var (engine, world) = On(Both(strict: true));
        world.To(Editor);
        world.To(Chat);
        Is("strict", engine, "PutAway Chat");
        Did("  and", world, "put away chat.exe");
        Check("  what was in front before is again", world.Front()?.Program == Editor);
        world.Pass(Seconds(7.9));
        Is("  said for 8 seconds", engine, "PutAway Chat");
        world.Pass(Seconds(0.2));
        Is("  and no longer", engine, "nothing");

        world.Did.Clear();
        world.To(Chat);
        engine.FiveMinutes();
        world.Settle();
        Did("five minutes after all", world, "put away chat.exe", "bring back chat.exe");
        Check("  and it is in front", world.Front()?.Program == Chat);
        Is("  with no notice", engine, "nothing");
        world.Pass(Minutes(5.1));
        Did("  for five minutes", world, "put away chat.exe", "bring back chat.exe", "put away chat.exe");

        world.Did.Clear();
        engine.Allow();
        world.Settle();
        world.Pass(Minutes(5));
        world.To(Editor);
        world.To(Chat);
        Did("allowed after all", world, "bring back chat.exe");
        engine.Dispose();

        // Typing.
        (engine, world) = On(Both(strict: true));
        world.To(Editor);
        world.Idle = Seconds(0.05);
        world.To(Chat);
        world.Pass(Seconds(2));
        Did("somebody is typing in it", world);
        Is("  for two seconds", engine, "nothing");
        world.Pass(Seconds(1.5));
        Is("  for longer than three", engine, "Offer Chat");
        world.Pass(Seconds(20));
        Did("  and for longer still", world);
        world.Idle = Seconds(1);
        world.Pass(Seconds(0.3));
        Did("  a pause", world, "put away chat.exe");
        Is("  and it says so", engine, "PutAway Chat");
        engine.Dispose();

        (engine, world) = On(Both(strict: true));
        world.Idle = TimeSpan.Zero;
        world.To(Chat);
        world.Pass(Seconds(1));
        world.To(Editor);
        world.Idle = Seconds(5);
        world.Pass(Seconds(5));
        Did("gone by itself before the pause", world);
        engine.Dispose();
    }

    private static void StubbornChecks()
    {
        // Running as administrator: Windows takes the request and does nothing.
        var (engine, world) = On(Both(strict: true));
        world.To(Editor);
        world.Stuck.Add(world.To(Editor));
        var window = world.To(Chat);
        world.Settle();
        world.Did.Clear();
        engine.Stop();
        engine.StartOwn(Minutes(25));
        world.Stuck.Add(window);
        world.To(Chat);
        Is("asked to go", engine, "PutAway Chat");
        world.Pass(Seconds(1.1));
        Is("still there a second later", engine, "WouldNot Chat");
        world.Pass(Minutes(1));
        Did("and it is asked once, not for ever", world, "put away chat.exe");
        world.To(Editor);
        world.To(Chat);
        Is("the next time it comes", engine, "WouldNot Chat");
        Did("  it is not tried again", world, "put away chat.exe");
        engine.Allow();
        Is("allowed", engine, "nothing");
        engine.Dispose();

        (engine, world) = On();
        world.Stuck.Add(world.To(Chat));
        engine.BackToWork();
        world.Pass(Seconds(1.1));
        Is("the same after Back to work", engine, "WouldNot Chat");
        engine.Dispose();

        foreach (var strict in new[] { false, true })
        {
            (engine, world) = Made(Both(strict));
            world.WithoutButton.Add(world.To(Chat));
            engine.StartOwn(Minutes(25));
            engine.BackToWork();
            Is($"one that has no minimise button{(strict ? ", strict" : "")}", engine, "WouldNot Chat");
            Did("  and", world);
            engine.Dispose();
        }

        // One that comes back by itself.
        (engine, world) = On(Both(strict: true));
        for (var i = 0; i < 10; i++)
        {
            world.To(Chat);
            world.Pass(Seconds(2));
        }

        Did("one that comes back every two seconds is put away three times", world, "put away chat.exe", "put away chat.exe", "put away chat.exe");
        Is("  and then asked about", engine, "Offer Chat");
        world.To(Editor);
        world.Pass(Minutes(1));
        world.To(Chat);
        Check("  a minute later it is put away again", world.Did.Count == 4, $"{world.Did.Count}");
        engine.Dispose();
    }

    private static void BlockChecks()
    {
        var (engine, world) = On(minutes: 25);
        var finished = 0;
        engine.Finished += () => finished++;
        Check("a block of 25 minutes", engine is { IsWatching: true, CanStop: true, IsOwn: true } && engine.Left == Minutes(25));
        world.To(Chat);
        world.Pass(Minutes(24.9));
        Check("nearly over", engine.IsWatching && finished == 0);
        world.Pass(Minutes(0.2));
        Check("over, by itself, and said once", engine is { IsWatching: false, CanStop: false } && finished == 1);
        Is("  with the notice", engine, "nothing");
        Check("  and nothing listens any more", world is { IsOpen: false, Wake: null } && !engine.HasWorld);
        world.To(Game);
        Is("  so the next one", engine, "nothing");

        engine.StartOwn(Minutes(25));
        world.To(Chat);
        engine.Stop();
        Check("stopped early, at once", !engine.CanStop && engine.Saying is null && !world.IsOpen && finished == 1);
        engine.Stop();
        engine.StartOwn(TimeSpan.Zero);
        Check("a block of nothing is none", !engine.CanStop);
        engine.StartOwn(Minutes(25));
        engine.Allow();
        engine.Stop();
        engine.StartOwn(Minutes(25));
        Is("what was allowed ended with its block", engine, "Offer Chat");
        engine.Dispose();
        Check("and switched off, nothing is left", !world.IsOpen && engine.Saying is null);
    }

    private static void PomodoroChecks()
    {
        var (engine, world) = Made();
        engine.Follow(Focus.None, TimeSpan.Zero);
        engine.Follow(Focus.Hidden, Minutes(10));
        Check("a timer that is no Pomodoro is no block", engine is { CanStop: false, IsWatching: false } && world.Opened == 0);
        world.To(Chat);
        engine.Follow(Focus.Running, Minutes(25));
        Is("a Pomodoro block", engine, "Offer Chat");
        Check("  which is not one of its own", engine is { IsOwn: false, CanStop: true, Left: null });

        var noise = 0;
        engine.Changed += () => noise++;
        for (var s = 1; s <= 600; s++) engine.Follow(Focus.Running, Minutes(25) - Seconds(s));
        Check("told every second, it does nothing with it", noise == 0 && world.Opened == 1, $"{noise}");

        engine.Allow();
        engine.Follow(Focus.Held, Minutes(15));
        Check("paused: nothing is watched", engine is { IsWatching: false, CanStop: true } && !world.IsOpen);
        engine.Follow(Focus.Running, Minutes(15));
        Is("carried on, and what was allowed still is", engine, "nothing");
        engine.Follow(Focus.Hidden, Minutes(3));
        Check("another timer on the island hides it: nothing is watched", !engine.IsWatching);
        engine.Follow(Focus.Running, Minutes(12));
        Is("  and back, still allowed", engine, "nothing");
        engine.Follow(Focus.Hidden, Minutes(3));
        engine.Follow(Focus.Running, Minutes(25));
        Is("back with more time left than before: another block, so it asks", engine, "Offer Chat");

        engine.Stop();
        Check("stopped here", engine is { IsWatching: false, CanStop: false, IsStoodDown: true } && !world.IsOpen);
        engine.Follow(Focus.Running, Minutes(20));
        engine.Follow(Focus.Held, Minutes(20));
        engine.Follow(Focus.Running, Minutes(20));
        Check("  it stays so for the rest of the block, paused or not", engine is { IsWatching: false, IsStoodDown: true });
        engine.Follow(Focus.None, TimeSpan.Zero);
        Check("a break: nothing is stopped or on", engine is { IsWatching: false, CanStop: false, IsStoodDown: false });
        engine.Follow(Focus.Running, Minutes(25));
        Is("the next block", engine, "Offer Chat");

        // Both.
        var finished = 0;
        engine.Finished += () => finished++;
        engine.StartOwn(Minutes(5));
        Check("one started here on top", engine is { IsOwn: true, IsWatching: true });
        world.Pass(Minutes(6));
        Check("  ends, and the Pomodoro is still guarded, so nothing is said to be over", engine is { IsOwn: false, IsWatching: true } && finished == 0);
        engine.StartOwn(Minutes(30));
        engine.Follow(Focus.None, TimeSpan.Zero);
        Check("  the Pomodoro ends, and the one started here goes on", engine is { IsOwn: true, IsWatching: true });
        engine.Follow(Focus.Running, Minutes(25));
        engine.Stop();
        Check("  stopping stops both", engine is { IsWatching: false, CanStop: false, IsStoodDown: true });
        engine.StartOwn(Minutes(5));
        Check("  and starting one again is possible at once", engine is { IsWatching: true, CanStop: true });
        engine.Dispose();
    }

    private static void SleepChecks()
    {
        var (engine, world) = On(minutes: 25);
        world.To(Editor);
        world.Sleep(TimeSpan.FromHours(8));
        Check("asleep past the end of the block: it is over on waking", !engine.IsWatching && !world.IsOpen);

        engine.StartOwn(Minutes(60));
        world.To(Chat);
        engine.FiveMinutes();
        world.Sleep(Minutes(10));
        Is("asleep for longer than the five minutes: it asks on waking", engine, "Offer Chat");
        Check("  and the block has 50 minutes left", engine.Left == Minutes(50), $"{engine.Left}");
        engine.Dispose();
    }

    /// <summary>Anything in any order. Whatever happens, these stay true.</summary>
    private static void MuddleChecks()
    {
        var random = new Random(20260731);
        var wrong = "";
        for (var round = 0; round < 400 && wrong.Length == 0; round++)
        {
            var strict = round % 2 == 0;
            var (engine, world) = Made(Both(strict));
            var programs = new[] { Chat, Game, Editor, Islet };
            for (var step = 0; step < 120; step++)
            {
                var before = world.Did.Count;
                var hold = world.Hold;
                var asked = false;
                switch (random.Next(16))
                {
                    case 0: engine.StartOwn(Minutes(random.Next(1, 30))); break;
                    case 1: engine.Stop(); break;
                    case 2: engine.Follow((Focus)random.Next(4), Minutes(random.Next(0, 25))); break;
                    case 3: engine.BackToWork(); asked = true; break;
                    case 4: engine.FiveMinutes(); asked = true; break;
                    case 5: engine.Allow(); asked = true; break;
                    case 6: world.Hold = (Hold)random.Next(4); hold = Hold.None; break;
                    case 7: world.Idle = Seconds(random.NextDouble() * 2); break;
                    case 8: world.ToWindows(); break;
                    case 9: world.Sleep(Minutes(random.Next(1, 20))); break;
                    case 10: engine.Close(); break;
                    default: world.To(programs[random.Next(4)], random.Next(1, 3)); break;
                }

                world.Settle();
                world.Pass(Seconds(random.NextDouble() * 10));
                var did = world.Did.Skip(before).ToList();
                if (did.Exists(static d => d.Contains("editor", StringComparison.Ordinal) || d.Contains("islet", StringComparison.Ordinal))) wrong = "something was done to a program that is not on the list";
                if (hold != Hold.None && world.Hold != Hold.None && did.Exists(static d => d.StartsWith("put", StringComparison.Ordinal))) wrong = "put away during a call or a film";
                if (!strict && !asked && did.Count > 0) wrong = "put away without being asked to";
                if (!engine.IsWatching && (world.IsOpen || engine.Saying is not null || world.Wake is not null)) wrong = "something goes on after the block";
                if (engine.IsWatching != world.IsOpen) wrong = "watching without listening";
                if (engine.IsWatching && !engine.CanStop) wrong = "a block that cannot be stopped";
                if (wrong.Length > 0) wrong = $"round {round}, step {step}: {wrong} ({string.Join(", ", did)})";
                if (wrong.Length > 0) break;
            }

            engine.Dispose();
        }

        Check("48,000 things in any order: nothing off the list is touched, nothing in a call or a film, nothing unasked, and nothing goes on after a block", wrong.Length == 0, wrong);
    }

    private static void CallChecks()
    {
        Sounding meet = new(10, "meet.exe"), helper = new(11, "meet.exe"), dictation = new(20, "dictate.exe"), music = new(30, "music.exe"), nobody = new(40, null);
        Check("nobody listens", !Calls.IsCall([], [music], "chat.exe"));
        Check("a call in another program", Calls.IsCall([meet], [meet], "chat.exe"));
        Check("which listens with one part and plays with another", Calls.IsCall([meet], [helper], "chat.exe"));
        Check("dictation, which plays nothing, is no call", !Calls.IsCall([dictation], [music], "chat.exe"));
        Check("but one that listens itself is left alone", Calls.IsCall([dictation], [], "dictate.exe"));
        Check("two that Windows does not name are not taken for one", !Calls.IsCall([nobody], [new Sounding(41, null)], "chat.exe"));
        Check("the same one is", Calls.IsCall([nobody], [nobody], "chat.exe"));
        Check("Islet listening, for its own dictation, is no call", !Calls.IsCall([new Sounding((uint)Environment.ProcessId, "islet.exe")], [new Sounding((uint)Environment.ProcessId, "islet.exe")], "chat.exe"));
    }
}
