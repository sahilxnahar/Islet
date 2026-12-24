// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Automations.Tests;

/// <summary>What a rule does once it is set off, and everything that keeps it from doing it.</summary>
internal static partial class Checks
{
    private static void ConditionChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        var rule = bench.Add(new Trigger { On = Happening.Unlocked }, new Conditions { Power = PowerIs.OnBattery });
        pc.Say(Source.Unlock);
        Is("plugged in, a rule for battery does nothing", bench.Lit(), 0);
        Check("and its row says why", bench.Row(rule).Contains("did nothing because the PC was plugged in", StringComparison.Ordinal), bench.Row(rule));
        pc.Plug(false);
        pc.Say(Source.Unlock);
        Is("on battery it runs", bench.Lit(), 1);
        pc.Power = BatteryStatus.None;
        pc.Say(Source.Unlock);
        Is("a desktop is never on battery", bench.Lit(), 0);

        bench.Module.Put(rule with { If = new Conditions { Power = PowerIs.PluggedIn } });
        pc.Say(Source.Unlock);
        Is("and always plugged in", bench.Lit(), 1);

        bench.Module.Put(rule with { If = new Conditions { From = new TimeOnly(9, 0), To = new TimeOnly(12, 0) } });
        pc.Say(Source.Unlock);
        Is("at noon it is not between nine and noon", bench.Lit(), 0);
        bench.Module.Put(rule with { If = new Conditions { From = new TimeOnly(12, 0), To = new TimeOnly(9, 0) } });
        pc.Say(Source.Unlock);
        Is("and is between noon and nine the next morning", bench.Lit(), 1);

        bench.Module.Put(rule with { If = new Conditions { Days = [DayOfWeek.Tuesday] } });
        pc.Say(Source.Unlock);
        Is("a Wednesday is not a Tuesday", bench.Lit(), 0);
        bench.Module.Put(rule with { If = new Conditions { Days = [DayOfWeek.Tuesday, DayOfWeek.Wednesday] } });
        pc.Say(Source.Unlock);
        Is("and is one of the two", bench.Lit(), 1);

        var spotify = rule with { If = new Conditions { App = "spotify.exe", AppName = "Spotify" } };
        bench.Module.Put(spotify);
        pc.Say(Source.Unlock);
        Is("not while the app is not running", bench.Lit(), 0);
        Check("which the row says", bench.Row(spotify).Contains("Spotify was not running", StringComparison.Ordinal), bench.Row(spotify));
        pc.WithoutAWindow.Add("spotify.exe");
        pc.Say(Source.Unlock);
        Is("in the tray without a window is running", bench.Lit(), 1);

        bench.Module.Put(spotify with { If = spotify.If with { Power = PowerIs.PluggedIn, Days = [DayOfWeek.Sunday] } });
        pc.Say(Source.Unlock);
        Is("all of them have to be true", bench.Lit(), 0);
    }

    private static void StepChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        var rule = bench.Add(Happening.Unlocked, Bench.Light, Bench.Notice("Hello") with { Wait = 10 }, Bench.Opens(@"C:\Files\a.txt"), Bench.Dark with { Wait = 60 });
        pc.Say(Source.Unlock);
        Check("the first step at once, and the rest wait", bench.Lamp.Ran.Count == 1 && bench.Notices.Count == 0 && bench.Engine.IsRunning(rule.Id));
        Is("which the row says", bench.Row(rule), "Running now.");
        pc.Say(Source.Unlock);
        Is("set off again meanwhile, it does not begin a second time", bench.Lamp.Ran.Count, 1);
        pc.Pass(10);
        Check("ten seconds later the next two", bench.Notices is ["Hello"] && bench.Opener.Opened is [@"C:\Files\a.txt"] && bench.Lamp.Ran.Count == 1);
        pc.Pass(60);
        Check("and a minute after that the last", bench.Lamp.Ran is [_, ("Put the lamp out", _)] && !bench.Engine.IsRunning(rule.Id));
        Check("then it says it is done, with what the command said", bench.Row(rule) == "Last today at 12:01. Done. It is dark.", bench.Row(rule));
        Check("and holds no timer", !pc.HasTimer);
        Check("what a command said is not written to the file", !File.ReadAllText(RunLog.FilePath).Contains("dark", StringComparison.Ordinal));

        bench.Lit();
        pc.Say(Source.Unlock);
        bench.Module.Switch(rule, false);
        pc.Pass(600);
        Check("switched off half way, it goes no further", bench.Lamp.Ran.Count == 1 && bench.Notices.Count == 1);

        var other = bench.Add(Happening.Unlocked, Bench.Light, Bench.Dark with { Wait = 60 });
        bench.Lit();
        pc.Say(Source.Unlock);
        bench.Module.Remove(other);
        pc.Pass(600);
        Is("nor does one that was deleted", bench.Lamp.Ran.Count, 1);

        using var broken = new Bench();
        broken.Lamp.OnRun = _ => throw new InvalidOperationException("with somebody's own words in it");
        var fails = broken.Add(Happening.Unlocked, Bench.Light, Bench.Dark);
        broken.Pc.Say(Source.Unlock);
        Check("a command that goes wrong stops the rule there", broken.Lamp.Ran.Count == 1 && broken.Row(fails).EndsWith("Stopped at step 1 of 2. “Light the lamp” went wrong.", StringComparison.Ordinal), broken.Row(fails));
        var log = Path.Combine(Log.Directory, "islet.log");
        Check("and what it said is not in the log", !File.Exists(log) || !File.ReadAllText(log).Contains("own words", StringComparison.Ordinal));

        using var hand = new Bench();
        var off = hand.Add(new Trigger { On = Happening.Unlocked }, new Conditions { Power = PowerIs.OnBattery }, Bench.Dark);
        hand.Module.Switch(off, false);
        off = hand.Module.Store.Find(off.Id)!;
        Is("tried by hand, a rule that is off runs whatever its conditions, and passes on what was said", hand.Engine.RunByHand(off, null), "It is dark.");
        Check("the row says it was by hand", hand.Row(off).Contains("Tried by hand. Done.", StringComparison.Ordinal), hand.Row(off));
    }

    private static void WindowChecks()
    {
        using var bench = new Bench();
        var pc = bench.Pc;
        var word = pc.StartApp("word.exe");
        var here = bench.Add(Happening.Unlocked, Bench.Light, Bench.Light with { Wait = 5 });
        pc.Say(Source.Unlock);
        var excel = pc.StartApp("excel.exe");
        pc.Pass(5);
        Check("each step gets the window in front when it is taken", bench.Lamp.Ran[0].Window == word && bench.Lamp.Ran[1].Window == excel);
        bench.Module.Remove(here);
        bench.Lit();

        var paint = new Trigger { On = Happening.AppStarts, Key = "paint.exe" };
        var starts = bench.Add(paint, null, Bench.Light, Bench.Light with { Wait = 5 }, Bench.Light with { Wait = 5 });
        var window = pc.StartApp("paint.exe", toTheFront: false);
        pc.Pass(5);
        Check("a rule about an app gets that app's window, even behind another", bench.Lamp.Ran.Count == 2 && bench.Lamp.Ran.TrueForAll(r => r.Window == window));
        pc.CloseApp("paint.exe");
        pc.Pass(5);
        Check("and none at all once it is closed, never another's", bench.Lamp.Ran.Count == 3 && bench.Lamp.Ran[2].Window == IntPtr.Zero);
        bench.Lit();

        pc.Bring("word.exe");
        bench.Engine.RunByHand(starts, null);
        Check("tried by hand with that app closed, no window either", bench.Lamp.Ran[0].Window == IntPtr.Zero);
        bench.Module.Remove(starts);
        bench.Lit();

        var plain = bench.Add(Happening.Unlocked);
        bench.Engine.RunByHand(plain, null);
        Check("tried from the page, the window beneath Islet's", bench.Lamp.Ran[0].Window == pc.Beneath);
        bench.Lit();
        bench.Engine.RunByHand(plain, 55);
        Check("run from the palette, the one it was opened over", bench.Lamp.Ran[0].Window == 55);
    }

    private static void LoopChecks()
    {
        // Opening Notepad when Notepad starts, which is the shortest loop there is.
        using var bench = new Bench();
        var pc = bench.Pc;
        var opens = 0;
        bench.Opener.OnOpen = _ =>
        {
            opens++;
            if (opens > 200) throw new InvalidOperationException("It went round for ever.");
            pc.CloseApp("notepad.exe");
            pc.Pass(3);
            pc.StartApp("notepad.exe");
        };
        bench.Add(new Trigger { On = Happening.AppStarts, Key = "notepad.exe" }, null, Bench.Opens(@"C:\Files\a.txt"));
        pc.StartApp("notepad.exe");
        pc.Pass(600);
        Is("a rule is not set off by what it did itself", opens, 1);

        // Two rules, each doing what sets off the other.
        using var pair = new Bench();
        var runs = 0;
        pair.Lamp.OnRun = _ =>
        {
            if (++runs > 200) throw new InvalidOperationException("It went round for ever.");
            pair.Pc.SoundDevices = pair.Pc.SoundDevices.Count == 1 ? [.. pair.Pc.SoundDevices, new("HEADSET", "Headset")] : [pair.Pc.SoundDevices[0]];
            pair.Pc.Say(Source.Sound);
        };
        pair.Add(Happening.SoundDeviceAppears);
        pair.Add(Happening.SoundDeviceGoes);
        pair.Pc.SoundDevices = [.. pair.Pc.SoundDevices, new("HEADSET", "Headset")];
        pair.Pc.Say(Source.Sound);
        pair.Pc.Pass(600);
        Is("two rules do not chase each other: each runs once", runs, 2);

        // Slower than the five seconds, so that only counting can stop it.
        using var slow = new Bench();
        slow.Pc.Touch();
        slow.Opener.OnOpen = _ => slow.Pc.CloseApp("a.exe");
        var rule = slow.Add(new Trigger { On = Happening.AppCloses, Key = "a.exe" });
        slow.Pc.StartApp("a.exe");
        for (var i = 0; i < 30; i++)
        {
            slow.Pc.CloseApp("a.exe");
            slow.Pc.Pass(30);
            slow.Pc.StartApp("a.exe");
            slow.Pc.Pass(30);
        }

        Is("with nobody at the PC, six times in an hour is where it ends", slow.Lit(), 6);
        Check("the row says it was stopped, and why", slow.Row(rule).StartsWith("Stopped, because it went off more than 6 times in an hour with nobody at the PC.", StringComparison.Ordinal), slow.Row(rule));
        Is("and it is not listened for any more", slow.Pc.Listening, Source.None);

        slow.Module.StartAgain(rule);
        slow.Pc.CloseApp("a.exe");
        slow.Pc.Pass(5);
        Is("started again, it runs", slow.Lit(), 1);

        using var often = new Bench();
        var unlock = often.Add(Happening.Unlocked);
        for (var i = 0; i < 40; i++)
        {
            often.Pc.Touch();
            often.Pc.Say(Source.Unlock);
            often.Pc.Pass(1);
        }

        Is("ten times in a minute is the most, whoever is there", often.Lit(), 10);
        Check("and then it is stopped", often.Row(unlock).Contains("more than 10 times in a minute", StringComparison.Ordinal), often.Row(unlock));

        often.Host.Stop(often.Module);
        often.Host.Start(often.Module);
        often.Pc.Say(Source.Unlock);
        Is("still stopped after a restart", often.Lit(), 0);
        Check("because it is in the file", RunLog.Load().Of(unlock.Id) is { Stopped.Length: > 0 });
        often.Module.Switch(unlock, false);
        often.Module.Switch(unlock, true);
        often.Pc.Say(Source.Unlock);
        Is("off and on again starts it too", often.Lit(), 1);

        using var hour = new Bench();
        hour.Add(Happening.Unlocked);
        for (var i = 0; i < 120; i++)
        {
            hour.Pc.Touch();
            hour.Pc.Say(Source.Unlock);
            hour.Pc.Pass(20);
        }

        Is("sixty in an hour is the most", hour.Lit(), 60);

        using var work = new Bench();
        work.Add(new Trigger { On = Happening.AppInFront, Key = "code.exe" });
        work.Pc.StartApp("mail.exe");
        work.Pc.StartApp("code.exe");
        for (var i = 0; i < 40; i++)
        {
            work.Pc.Pass(75);
            work.Pc.Touch();
            work.Pc.Bring("mail.exe");
            work.Pc.Pass(15);
            work.Pc.Bring("code.exe");
        }

        Is("somebody going to and fro between two apps for an hour is not a loop", work.Lit(), 41);
    }

    private static void MissingChecks()
    {
        var late = new FakeModule("late", "Late") { FailsToStart = true }.With("late.do", "Do it");
        var never = new FakeModule("never", "Never") { IsAvailable = false }.With("never.do", "Do it");
        using var bench = new Bench(late, never);

        string After(params Step[] steps)
        {
            var rule = bench.Add(Happening.Unlocked, steps);
            bench.Pc.Say(Source.Unlock);
            var row = bench.Row(rule);
            var kept = bench.Module.Runs.Of(rule.Id);
            Check($"  failed, and says so: {kept?.What}", kept is { Failed: true } && kept.What.StartsWith("Did nothing.", StringComparison.Ordinal), kept?.What);
            bench.Module.Remove(rule);
            return row;
        }

        var gone = new Step { Do = StepKind.Command, Module = "old", ModuleName = "Old Thing", Command = "old.do", Title = "Do the old thing" };
        Is("a module this Islet does not have", After(Bench.Light, gone), "Does nothing for now. “Do the old thing” belongs to Old Thing, which this Islet does not have.");
        Is("and the step before it was not done either", bench.Lit(), 0);
        Is("a command that is gone", After(Bench.Light with { Command = "lamp.blink", Title = "Blink" }), "Does nothing for now. Lamp does not offer “Blink” at the moment.");
        Is("one that is called something else now", After(Bench.Light with { Title = "Light the garden" }),
            "Does nothing for now. “Light the garden” is now called “Light the lamp”, which may be something else. Edit the rule and choose it again.");
        Is("a module that did not start", After(new Step { Do = StepKind.Command, Module = "late", ModuleName = "Late", Command = "late.do", Title = "Do it" }),
            "Does nothing for now. “Do it” needs Late, which could not start.");
        Is("one that cannot work here", After(new Step { Do = StepKind.Command, Module = "never", ModuleName = "Never", Command = "never.do", Title = "Do it" }),
            "Does nothing for now. “Do it” needs Never, which does not work on this PC.");
        Is("another rule cannot be a step", After(new Step { Do = StepKind.Command, Module = "automations", ModuleName = "Automations", Command = "automations.run.x", Title = "Run it" }),
            "Does nothing for now. “Run it” belongs to Automations, which this Islet does not have.");

        bench.Host.Stop(bench.Lamp);
        Is("a module that is switched off", After(Bench.Light), "Does nothing for now. “Light the lamp” needs Lamp, which is switched off.");
        Check("nothing ran in any of these", bench.Lamp.Ran.Count == 0 && late.Ran.Count == 0 && never.Ran.Count == 0);

        var back = bench.Add(Happening.Unlocked);
        bench.Host.Start(bench.Lamp);
        bench.Pc.Say(Source.Unlock);
        Is("switched on again, the rule works again", bench.Lit(), 1);

        bench.Module.Remove(back);
        var half = bench.Add(Happening.Unlocked, Bench.Light, Bench.Dark with { Wait = 10 });
        bench.Pc.Say(Source.Unlock);
        bench.Host.Stop(bench.Lamp);
        bench.Pc.Pass(10);
        Check("switched off while the rule waits, it stops there and says so",
            bench.Lamp.Ran.Count == 1 && bench.Module.Runs.Of(half.Id)!.What == "Stopped at step 2 of 2. “Put the lamp out” needs Lamp, which is switched off.",
            bench.Module.Runs.Of(half.Id)!.What);

        using var files = new Bench();
        files.Opener.Problems[@"C:\Files\gone.txt"] = "It is no longer there.";
        var opens = files.Add(Happening.Unlocked, Bench.Light, Bench.Opens(@"C:\Files\gone.txt"));
        files.Pc.Say(Source.Unlock);
        Check("a file that is gone: nothing is done", files.Lit() == 0 && files.Opener.Opened.Count == 0);
        Check("and the row names it", files.Row(opens).EndsWith("Did nothing. gone.txt cannot be opened. It is no longer there.", StringComparison.Ordinal), files.Row(opens));

        using var slow = new Bench();
        slow.Opener.Later = new Queue<Action>();
        var waits = slow.Add(Happening.Unlocked, Bench.Opens(@"C:\Files\a.txt"), Bench.Light);
        slow.Pc.Say(Source.Unlock);
        Check("while a drive wakes up, it waits without holding anything up", slow.Engine.IsRunning(waits.Id) && slow.Lamp.Ran.Count == 0);
        slow.Module.Remove(waits);
        while (slow.Opener.Later.TryDequeue(out var answer)) answer();
        Check("an answer after the rule was deleted does nothing", slow.Opener.Opened.Count == 0 && slow.Lamp.Ran.Count == 0);
    }

    private static void ConfirmChecks()
    {
        var clipboard = new FakeModule("clip", "Clipboard").With("clip.forget", "Forget everything", confirm: "Forget everything? It cannot be undone.");
        using var bench = new Bench(clipboard);
        var forget = new Step { Do = StepKind.Command, Module = "clip", ModuleName = "Clipboard", Command = "clip.forget", Title = "Forget everything" };
        var rule = bench.Add(Happening.Unlocked, Bench.Light, forget);
        bench.Pc.Say(Source.Unlock);
        Check("something Islet asks about first is never done by a rule, nor is the rest of it", clipboard.Ran.Count == 0 && bench.Lamp.Ran.Count == 0);
        Check("and it says why", bench.Row(rule) == "Does nothing for now. Islet asks before “Forget everything”, and a rule never answers for you.", bench.Row(rule));
        bench.Engine.RunByHand(rule, null);
        Is("not by hand either", clipboard.Ran.Count, 0);

        // Fine when the rule was written, and when it began.
        clipboard.Offers[0] = clipboard.Make("clip.forget", "Forget everything");
        bench.Module.Put(rule with { Do = [forget with { Wait = 10 }] });
        bench.Pc.Say(Source.Unlock);
        clipboard.Offers[0] = clipboard.Make("clip.forget", "Forget everything", confirm: "Sure?");
        bench.Pc.Pass(10);
        Is("one that needs asking about by the time it is due is not done", clipboard.Ran.Count, 0);
    }

    private static void TwoWayChecks()
    {
        var power = new FakeModule("power", "Battery mode").With("power.battery-mode", "Turn battery mode on");
        using var bench = new Bench(power);
        var on = new Step { Do = StepKind.Command, Module = "power", ModuleName = "Battery mode", Command = "power.battery-mode", Title = "Turn battery mode on" };
        var rule = bench.Add(Happening.Unlocked, on, Bench.Light);
        bench.Pc.Say(Source.Unlock);
        Is("turns it on when that is on offer", power.Ran.Count, 1);

        power.Offers[0] = power.Make("power.battery-mode", "Turn battery mode off");
        bench.Lit();
        bench.Pc.Say(Source.Unlock);
        Is("on already, it is not turned off", power.Ran.Count, 1);
        Is("and the rest of the rule goes on", bench.Lit(), 1);
        Check("with a word about it", bench.Row(rule).EndsWith("Done. “Turn battery mode on” had nothing to do: right now Battery mode offers “Turn battery mode off”.", StringComparison.Ordinal), bench.Row(rule));

        var layouts = new FakeModule("layouts", "Layouts").With("layouts.open.1", "Open the set Work");
        using var named = new Bench(layouts);
        named.Add(Happening.Unlocked, new Step { Do = StepKind.Command, Module = "layouts", ModuleName = "Layouts", Command = "layouts.open.1", Title = "Open the set Job" });
        named.Pc.Say(Source.Unlock);
        Is("a set that was given another name is still that set", layouts.Ran.Count, 1);
    }

    private static void OpenChecks()
    {
        var folder = Path.Combine(Log.Directory, "open");
        Directory.CreateDirectory(folder);
        string File_(string name, string? text = "x")
        {
            var path = Path.Combine(folder, name);
            if (text is not null) File.WriteAllText(path, text);
            return path;
        }

        var started = new List<ProcessStartInfo>();
        var opener = new Opener(started.Add, isElevated: false);
        var note = File_("a note & more.txt");
        Is("a file is opened", opener.OpenNow(note), null);
        Check("as it is, with nothing after it, no verb, by the shell",
            started is [{ UseShellExecute: true, Arguments: "", Verb: "" } info] && info.FileName == note && info.ArgumentList.Count == 0);
        started.Clear();
        Is("a folder too", opener.OpenNow(folder), null);
        Check("with the backslash that keeps it from being a program of the same name", started is [var opened] && opened.FileName == folder + "\\");
        started.Clear();

        foreach (var (path, why) in new (string, string)[]
        {
            (note + "x", "gone"),
            ("notepad.exe", "not a whole path"),
            ("https://example.com/", "an address"),
            (@"shell:startup", "a name of the shell's"),
            (@"\\?\C:\Windows\notepad.exe", "a device path"),
            (note + "\" /x", "with something after it"),
            (File_("setup.msi"), "an installer"),
            (File_("tweak.reg"), "a change to the registry"),
            (File_("tweak.reg") + ".", "the same with a dot at the end"),
            (File_("setup.exe"), "a program that is named like an installer"),
        })
        {
            Check($"refused: {why}", opener.OpenNow(path) is not null && started.Count == 0);
            started.Clear();
        }

        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        Is("a program that always asks for administrator", opener.Problem(Path.Combine(system, "msconfig.exe")) ?? opener.Problem(Path.Combine(system, "OptionalFeatures.exe")), Opener.AsAdministrator);
        Is("one that does not is fine", opener.Problem(Path.Combine(system, "notepad.exe")), null);

        // A shortcut, made by Windows itself, and the same with "run as administrator" ticked.
        var plain = Path.Combine(folder, "plain.lnk");
        MakeShortcut(plain, Path.Combine(system, "notepad.exe"));
        Is("a shortcut to it", opener.Problem(plain), null);
        var ticked = Path.Combine(folder, "ticked.lnk");
        var bytes = File.ReadAllBytes(plain);
        bytes[21] |= 0x20;
        File.WriteAllBytes(ticked, bytes);
        Is("a shortcut with administrator ticked", opener.Problem(ticked), Opener.AsAdministrator);
        var installs = Path.Combine(folder, "installs.lnk");
        MakeShortcut(installs, Path.Combine(folder, "setup.msi"));
        Is("a shortcut to an installer", opener.Problem(installs), Opener.Installs);

        var elevated = new Opener(started.Add, isElevated: true);
        Is("with Islet as administrator nothing is opened", elevated.OpenNow(note), Opener.IsletIsElevated);
        Is("nothing at all was started by any of these", started.Count, 0);

        string? answer = "none yet";
        new Opener(started.Add, isElevated: false).Open(note, why => answer = why);
        Check("the answer comes back on this thread", PumpUntil(() => answer is null) && started.Count == 1);

        answer = "none yet";
        new Opener(_ => throw new System.ComponentModel.Win32Exception(1155), isElevated: false).Open(note, why => answer = why);
        Check("and says when no program opens that kind", PumpUntil(() => answer != "none yet") && answer == "No program is set to open that kind of file.", answer);
        answer = "none yet";
        new Opener(_ => throw new NotSupportedException(), isElevated: false).Open(note, why => answer = why);
        Check("whatever goes wrong there stays there", PumpUntil(() => answer != "none yet") && answer == "Windows could not open it.", answer);

        Directory.Delete(folder, recursive: true);
    }

    /// <summary>With the shell's own object, in a folder that is thrown away.</summary>
    private static void MakeShortcut(string at, string target)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.CreateShortcut(at);
        link.TargetPath = target;
        link.Save();
    }

    private static void ApprovalChecks()
    {
        using var bench = new Bench();
        var opens = bench.Add(Happening.Unlocked, Bench.Opens(@"C:\Files\a.txt"));
        var lights = bench.Add(Happening.Unlocked);
        bench.Pc.Say(Source.Unlock);
        Is("a rule written here opens what it says", bench.Opener.Opened.Count, 1);
        var here = File.ReadAllText(RuleStore.FilePath);

        // As a backup brings it: the rules without the marks.
        Restart(bench, () => File.WriteAllText(RuleStore.FilePath, WithoutMarks(here)));
        bench.Lit();
        bench.Pc.Say(Source.Unlock);
        Is("from a backup, one that opens something does nothing", bench.Opener.Opened.Count, 1);
        Is("and one that only runs a command works", bench.Lit(), 1);
        Check("the row says what it opens and waits", bench.Row(opens).StartsWith("Waiting for you.", StringComparison.Ordinal) && bench.Row(opens).Contains(@"opens C:\Files\a.txt", StringComparison.Ordinal), bench.Row(opens));
        Check("it cannot be tried by hand either", bench.Engine.RunByHand(bench.Module.Store.Find(opens.Id)!, null)!.Contains("Allow it", StringComparison.Ordinal) && bench.Opener.Opened.Count == 1);

        bench.Module.Switch(bench.Module.Store.Find(opens.Id)!, false);
        bench.Module.Switch(bench.Module.Store.Find(opens.Id)!, true);
        bench.Pc.Say(Source.Unlock);
        Is("nor does switching it off and on allow it", bench.Opener.Opened.Count, 1);

        bench.Module.Allow(bench.Module.Store.Find(opens.Id)!);
        bench.Pc.Pass(60);
        bench.Pc.Say(Source.Unlock);
        Is("allowed, it works", bench.Opener.Opened.Count, 2);
        Restart(bench, () => { });
        bench.Pc.Say(Source.Unlock);
        Is("and still after a restart", bench.Opener.Opened.Count, 3);

        // Somebody else's hand in the file.
        Restart(bench, () => File.WriteAllText(RuleStore.FilePath, File.ReadAllText(RuleStore.FilePath).Replace("a.txt", "b.txt", StringComparison.Ordinal)));
        bench.Pc.Say(Source.Unlock);
        Is("another path written into the file is not opened", bench.Opener.Opened.Count, 3);
        Check("a new time or name needs no new yes", bench.Module.Store.IsAllowed(opens with { Name = "Other", When = new Trigger { On = Happening.Woke } }));

        var camera = new FakeModule("camera", "Camera").With("camera.toggle", "Show the camera preview");
        using var watched = new Bench(camera);
        watched.Add(Happening.Unlocked, new Step { Do = StepKind.Command, Module = "camera", ModuleName = "Camera", Command = "camera.toggle", Title = "Show the camera preview" });
        var file = File.ReadAllText(RuleStore.FilePath);
        Restart(watched, () => File.WriteAllText(RuleStore.FilePath, WithoutMarks(file)));
        watched.Pc.Say(Source.Unlock);
        Is("nor does a rule from a backup switch on the camera", camera.Ran.Count, 0);

        static void Restart(Bench bench, Action meanwhile)
        {
            bench.Host.Stop(bench.Module);
            meanwhile();
            bench.Module.ReadAgain();
            bench.Host.Start(bench.Module);
        }

        static string WithoutMarks(string json)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
            node.Remove("seen");
            node.Remove("seenKey");
            return node.ToJsonString();
        }
    }

    private static void FileChecks()
    {
        using var bench = new Bench();
        var path = RuleStore.FilePath;
        Check("no file until there is a rule", !File.Exists(path));

        var full = new Rule
        {
            Name = "Everything",
            On = true,
            When = new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(7, 5), Days = [DayOfWeek.Monday] },
            If = new Conditions { Power = PowerIs.PluggedIn, From = new TimeOnly(22, 0), To = new TimeOnly(6, 0), Days = [DayOfWeek.Friday], App = "a.exe", AppName = "A" },
            Do = [Bench.Light with { Wait = 5 }, Bench.Opens(@"C:\Files\a.txt"), Bench.Notice("Hé “you”")],
        }.Tidied();
        bench.Module.Put(full);
        var read = RuleStore.Load();
        Check("saved and read, it is the same", read.Trouble is null && read.Rules is [var same] && same.Id == full.Id && same.On &&
            Wording.Sentence(same) == Wording.Sentence(full) && same.Do.SequenceEqual(full.Do) && read.IsAllowed(same));

        var second = bench.Add(Happening.Unlocked);
        var good = File.ReadAllText(path);

        File.WriteAllText(path, "{ this is not");
        var damaged = RuleStore.Load();
        Check("a damaged file: the copy before it, all switched off", damaged.Rules is [{ Name: "Everything", On: false }], $"{damaged.Rules.Count}");
        Check("it says so", damaged.Trouble!.Contains("damaged", StringComparison.Ordinal) && damaged.Trouble.Contains("switched off", StringComparison.Ordinal));
        Check("and the damaged file is kept", File.ReadAllText(path + ".unreadable") == "{ this is not" && !File.Exists(path));

        File.WriteAllText(path, "");
        File.Delete(path + ".bak");
        var nothing = RuleStore.Load();
        Check("damaged with no copy: no rules, and it says so", nothing.Rules.Count == 0 && nothing.Trouble is not null);

        File.WriteAllText(path, "null");
        Check("a file with nothing in it is not a crash", RuleStore.Load().Rules.Count == 0);

        var odd = good.Replace("\"rules\": [", "\"rules\": [ null, 5, { \"when\": null }, { \"when\": { \"on\": \"MoonRises\" } }, { \"when\": { \"on\": \"AppStarts\", \"key\": \"..\\\\..\" }, \"do\": [ null ] },", StringComparison.Ordinal);
        Check("(the odd file is not the good one)", odd != good);
        File.WriteAllText(path, odd);
        var partly = RuleStore.Load();
        Check("some rules that make no sense do not take the others with them", partly.Rules.Count == 2 && partly.Rules[1].Id == second.Id && partly.Rules[0].On, $"{partly.Rules.Count}");
        Check("the page says how many", partly.Trouble!.StartsWith("5 saved rules could not be read", StringComparison.Ordinal), partly.Trouble);
        Check("and a copy is kept", File.ReadAllText(path + ".unreadable") == odd && File.Exists(path));

        var twice = good.Replace(second.Id.ToString(), full.Id.ToString(), StringComparison.Ordinal);
        File.WriteAllText(path, twice);
        Check("the same id twice becomes two", RuleStore.Load().Rules is [var a, var b] && a.Id != b.Id);

        var wild = new Rule { When = new Trigger { On = Happening.BatteryBelow, Number = -40 }, Do = [Bench.Notice(new string('x', 5000) + "\r\n") with { Wait = int.MaxValue }] }.Tidied();
        Check("wild numbers and long words are brought within bounds", wild.When.Number == 1 && wild.Do[0].Wait == Rule.LongestWait && wild.Do[0].Text.Length == Rule.LongestText);

        File.WriteAllText(path, good);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var locked = RuleStore.Load();
            Check("a file that cannot be read is not a damaged one", locked.Rules.Count == 0 && locked.Trouble!.Contains("still in automations.json", StringComparison.Ordinal), locked.Trouble);
            locked.Put(full);
            Check("a save that fails is known to have failed", locked.SaveFailed);
        }

        Check("and nothing in it was lost", File.ReadAllText(path) == good);

        File.WriteAllText(RunLog.FilePath, "[[[");
        Check("a damaged record of runs is only forgotten", RunLog.Load().Of(full.Id) is null);

        using var app = new Bench();
        app.Pc.StartApp("secret.exe");
        app.Add(new Trigger { On = Happening.AppStarts, Key = "notepad.exe" });
        app.Pc.StartApp("notepad.exe");
        var written = string.Concat(Directory.GetFiles(Log.Directory).Select(ReadShared));
        Check("an app no rule is about is written down nowhere", !written.Contains("secret", StringComparison.OrdinalIgnoreCase));

        static string ReadShared(string file)
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd();
        }
    }

    private static void ModuleChecks()
    {
        using var bench = new Bench();
        Check("off by default", !new AutomationsModule().EnabledByDefault);
        var rule = bench.Add(Happening.Unlocked);
        bench.Module.Put(rule with { Name = "Evening" });
        var commands = ModuleCommands.From([bench.Module], bench.Host.IsRunning);
        Check("offers to run each rule", commands is [{ Title: "Run Evening", Confirm: null }]);
        commands[0].Run(new ModuleCommandContext(42, null));
        Check("which runs it, on the window it was asked from", bench.Lamp.Ran is [("Light the lamp", 42)]);
        Check("and never offers that to a rule", bench.Module.Others!.All().TrueForAll(o => o.Module == bench.Lamp));
        bench.Module.Remove(rule);
        Is("a command kept from before says the rule is gone", commands[0].Run(new ModuleCommandContext(42, null)), "That rule is no longer there.");

        bench.Add(Happening.Unplugged, Bench.Light, Bench.Dark with { Wait = 60 });
        bench.Pc.Plug(false);
        bench.Pc.Pass(5);
        bench.Host.Stop(bench.Module);
        bench.Pc.Pass(600);
        Check("switched off, whatever was going on stops", bench.Lamp.Ran.TrueForAll(r => r.Title != "Put the lamp out") && !bench.Pc.HasTimer);
        Check("and it offers nothing", !bench.Module.Commands().Any());
    }

    /// <summary>What this module knows about the others, held against what they say themselves.</summary>
    private static void OtherModulesSourceChecks()
    {
        if (SourceFolder() is not { } source)
        {
            Check("the source is here to compare with", false);
            return;
        }

        var code = Directory.EnumerateDirectories(source, "Islet.Modules.*")
            .Where(d => !d.EndsWith("Automations", StringComparison.Ordinal))
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.TopDirectoryOnly).Select(f => (Folder: d, Text: File.ReadAllText(f))))
            .GroupBy(f => f.Folder).ToDictionary(g => g.Key, g => string.Join("\n", g.Select(f => f.Text)));
        string? Whose(string id) => code.Values.FirstOrDefault(t => t.Contains($"\"{id}\"", StringComparison.Ordinal));

        foreach (var (id, ways) in KnownCommands.Ways)
        {
            var text = Whose(id);
            var lost = ways.Where(w => text is null || !text.Contains(w, StringComparison.Ordinal)).ToArray();
            Check($"{id} still reads as it did", lost.Length == 0, text is null ? "no such command" : string.Join("; ", lost));
        }

        foreach (var id in KnownCommands.Named)
            Check($"{id} is still a command", Whose(id) is not null || Whose(id[..(id.LastIndexOf('.') + 1)]) is not null || code.Values.Any(t => t.Contains($"$\"{id[..(id.LastIndexOf('.') + 1)]}", StringComparison.Ordinal)));

        foreach (var step in Examples.All.SelectMany(r => r.Do).Where(s => s.Do == StepKind.Command))
        {
            var text = code.Values.FirstOrDefault(t => t.Contains($"Id => \"{step.Module}\"", StringComparison.Ordinal) || t.Contains($"Name => \"{step.ModuleName}\"", StringComparison.Ordinal));
            var stem = step.Command[..(step.Command.LastIndexOf('.') + 1)];
            Check($"the example's {step.Command} is there, in {step.ModuleName}",
                text is not null && text.Contains($"\"{step.ModuleName}\"", StringComparison.Ordinal) &&
                (text.Contains($"\"{step.Command}\"", StringComparison.Ordinal) || text.Contains($"$\"{stem}{{", StringComparison.Ordinal)));
        }
    }

    private static void WordingChecks()
    {
        foreach (var example in Examples.All)
        {
            Check($"the example can be saved: {Wording.Sentence(example)}", example.Tidied().Missing() is null && !example.On);
        }

        Is("six of them", Examples.All.Count, 6);
        Is("a full sentence", Wording.Sentence(new Rule
        {
            When = new Trigger { On = Happening.BatteryBelow, Number = 20 },
            If = new Conditions { Power = PowerIs.OnBattery, From = new TimeOnly(9, 0), To = new TimeOnly(17, 0), App = "a.exe", AppName = "Teams" },
            Do = [Bench.Light, Bench.Opens(@"C:\Files\a.txt") with { Wait = 60 }, Bench.Notice("Hi")],
        }), "When the battery falls below 20%, if it is on battery, it is between 09:00 and 17:00 and Teams is running, light the lamp, 1 minute later open a.txt and say “Hi”.");

        foreach (var on in Enum.GetValues<Happening>())
            Check($"every kind has words of its own: {Wording.Kind(on)}", on == Happening.IsletStarts || Wording.Kind(on) != "Islet starts");

        foreach (var (typed, wanted) in new (string, TimeOnly?)[]
        {
            ("9:30", new(9, 30)), ("9.30", new(9, 30)), ("17", new(17, 0)), ("5pm", new(17, 0)), ("5:15 PM", new(17, 15)), ("12am", new(0, 0)),
            ("00:00", new(0, 0)), ("", null), ("25:00", null), ("9:75", null), ("noon", null), ("-1", null),
        })
            Is($"“{typed}” as a time", RuleEditor.ParseTime(typed), wanted);
    }
}
