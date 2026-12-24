// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Power.Harness;

/// <summary>
/// The parts that only mean something on a real laptop. Run it by hand, one part at a time:
/// <c>look</c>, <c>battery</c>, <c>game</c>, <c>killed</c>, <c>events</c>, <c>theme</c>, <c>idle</c>.
///
/// Everything it changes is written down first and put back at the end, whatever happened.
/// Nothing here can pull the cable out, so what Windows itself does at that moment is not
/// covered by any of it.
/// </summary>
internal static partial class Program
{
    private static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    private static readonly Guid High = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    private static readonly WindowsPlans Plans = new();
    private static readonly bool[] BothSources = [true, false];
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var part = args.FirstOrDefault() ?? "look";
        if (part == "hold") return Hold(args[1] == "game");

        // Only these three touch the plans. The others can run beside them, and must not put
        // back something that one of them is in the middle of.
        var plans = part is "battery" or "game" or "killed";
        if (plans && GameMode.ActivePlan is { } now && (now == High || now == Saver))
        {
            Console.WriteLine("Game mode, or something like it, is already in charge of the power plan. Not starting.");
            return 2;
        }

        var before = Snapshot();
        try
        {
            switch (part)
            {
                case "look": Look(); break;
                case "battery": Battery(); break;
                case "game": Game(); break;
                case "killed": Killed(); break;
                case "events": Events(); break;
                case "theme": Theme(); break;
                case "idle": Idle(); break;
                default: Console.WriteLine("look, battery, game, killed, events, theme or idle"); return 2;
            }
        }
        finally
        {
            if (plans)
            {
                GameMode.Leave();
                Check("the computer is as it was found", Same(before, Snapshot()), Describe(Snapshot()));
                PutBack(before);
            }
        }

        Console.WriteLine(_failed == 0 ? "All passed." : $"{_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok || saw is null ? "" : $"  — saw: {saw}")}");
    }

    // ---- the state of the computer ----

    private sealed record State(Guid Plan, List<(Guid Plan, bool Mains, int? Value)> Brightness);

    private static State Snapshot() => new(GameMode.ActivePlan!.Value,
        [.. from plan in Plans.All().Select(p => p.Id).Concat([High, Saver]).Distinct()
            from mains in BothSources
            select (plan, mains, Plans.ReadBrightness(plan, mains))]);

    private static bool Same(State a, State b) => a.Plan == b.Plan && a.Brightness.All(b.Brightness.Contains);

    private static string Describe(State s) => $"{Plans.NameOf(s.Plan)}; " +
        string.Join(", ", s.Brightness.Select(b => $"{Plans.NameOf(b.Plan)} {(b.Mains ? "mains" : "battery")} {b.Value}"));

    private static void PutBack(State s)
    {
        if (Same(s, Snapshot())) return;
        foreach (var (plan, mains, value) in s.Brightness)
            if (value is { } percent) Plans.WriteBrightness(plan, mains, percent);
        GameMode.SetPlanUnderneath(s.Plan);
        Plans.Refresh();
        Console.WriteLine($"Put back by the harness: {Describe(Snapshot())}");
    }

    /// <summary>What the screen itself says, which is not something the module ever asks.</summary>
    private static int Screen()
    {
        using var ask = Process.Start(new ProcessStartInfo("powershell.exe",
            "-NoProfile -Command (Get-CimInstance -Namespace root/wmi WmiMonitorBrightness).CurrentBrightness")
        { RedirectStandardOutput = true, UseShellExecute = false })!;
        var said = ask.StandardOutput.ReadToEnd();
        ask.WaitForExit();
        return int.TryParse(said, out var percent) ? percent : -1;
    }

    private static PowerOptions Wants(int brightness) => new()
    {
        BatteryMode = true, LowerBrightness = true, Brightness = brightness, ChangePlan = true, Plan = Saver,
    };

    private static string Note(string name) => Path.Combine(Log.Directory, name);

    // ---- the parts ----

    private static void Look()
    {
        var power = Core.Power.Read();
        Console.WriteLine($"  battery {power.HasBattery}, source {power.Source}, {power.PercentRemaining}%");
        foreach (var plan in Plans.All()) Console.WriteLine($"  offered: {plan.Name} {plan.Id}, idle on battery {Plans.IdleOnBattery(plan.Id)}");
        Console.WriteLine($"  {Describe(Snapshot())}");
        Console.WriteLine($"  PowerToys Light Switch running: {new WindowsTheme().LightSwitchIsRunning}");
        Check("a plan that does not exist is known not to", !Plans.Exists(Guid.NewGuid()));
        Check("and has no brightness", Plans.ReadBrightness(Guid.NewGuid(), true) is null);
    }

    private static void Battery()
    {
        var start = Screen();
        var note = Note("live.json");
        var mode = new BatteryMode(Plans, note);

        mode.Enter(Wants(60), onMains: true);
        Thread.Sleep(500);
        Check("the real screen went to 60%", Screen() == 60, $"{Screen()}");
        Check("the plan is Power saver", GameMode.ActivePlan == Saver);
        Check("the note is there", File.Exists(note));
        mode.Leave();
        Thread.Sleep(500);
        Check("and the real screen came back", Screen() == start, $"{Screen()}, was {start}");
        Check("the note is gone", !File.Exists(note));

        // As when unplugged: only the battery value may move, and on mains nothing shows.
        mode.Enter(Wants(60), onMains: false);
        Check("on battery only the battery value is lowered",
            Plans.ReadBrightness(Saver, onMains: false) == 60 && Plans.ReadBrightness(Saver, onMains: true) != 60);
        mode.Leave();
    }

    /// <summary>The real GameMode class, both ways round, ending both ways round.</summary>
    private static void Game()
    {
        var before = Snapshot();
        var options = Wants(60);

        foreach (var gameFirst in new[] { true, false })
        {
            foreach (var gameEndsFirst in new[] { true, false })
            {
                var name = $"{(gameFirst ? "game" : "battery")} first, {(gameEndsFirst ? "game" : "battery")} ends first";
                var mode = new BatteryMode(Plans, Note("game.json"));

                if (gameFirst) Play();
                mode.Enter(options, onMains: false);
                if (!gameFirst) Play();
                Check($"{name}: the game has High performance", GameMode.ActivePlan == High);
                Check($"{name}: and Power saver is waiting underneath", GameMode.PlanUnderneath == Saver);

                if (gameEndsFirst)
                {
                    GameMode.Leave();
                    Check($"{name}: Power saver after the game", GameMode.ActivePlan == Saver);
                    mode.Leave();
                }
                else
                {
                    mode.Leave();
                    Check($"{name}: the game keeps its plan", GameMode.ActivePlan == High);
                    GameMode.Leave();
                }

                Check($"{name}: as it was found", Same(before, Snapshot()), Describe(Snapshot()));
            }
        }
    }

    private static void Play() => GameMode.Enter(new GameModeOptions { HighPerformancePower = true, SilenceNotifications = false });

    /// <summary>A second process makes the changes and is killed. This one then starts like Islet does.</summary>
    private static void Killed()
    {
        var before = Snapshot();

        foreach (var game in new[] { false, true })
        {
            // The one switch that lets two processes share a data folder that is not the real one.
            // See Log.Directory. Nothing in here looks for an update.
            var folder = Directory.CreateTempSubdirectory("islet-power-killed").FullName;
            var start = new ProcessStartInfo(Environment.ProcessPath!, $"hold {(game ? "game" : "plain")}")
            {
                RedirectStandardOutput = true, UseShellExecute = false,
            };
            start.Environment["ISLET_UPDATE_FEED"] = "none";
            start.Environment["ISLET_TEST_DATA"] = folder;

            using (var victim = Process.Start(start)!)
            {
                var said = victim.StandardOutput.ReadLine();
                Check($"{(game ? "in a game" : "no game")}: the other process made its changes", said == "holding" && !Same(before, Snapshot()), said);
                victim.Kill();
                victim.WaitForExit();
            }

            Check("  they outlive it", !Same(before, Snapshot()));
            Check("  and so does the note", File.Exists(Path.Combine(folder, "battery-mode-restore.json")));

            start.Arguments = "hold recover";
            using (var next = Process.Start(start)!)
            {
                next.StandardOutput.ReadToEnd();
                next.WaitForExit();
            }

            Check("  the next start puts everything back", Same(before, Snapshot()), Describe(Snapshot()));
            Check("  and leaves no note", !File.Exists(Path.Combine(folder, "battery-mode-restore.json")));
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The other process. Its data folder is the one it was given, or it does nothing.</summary>
    private static int Hold(bool game)
    {
        if (!Log.Directory.Contains("islet-power-killed", StringComparison.Ordinal)) return 3;

        if (Environment.GetCommandLineArgs()[^1] == "recover")
        {
            PowerModule.RecoverIfInterrupted();
            return 0;
        }

        new BatteryMode(Plans, BatteryMode.DefaultNotePath).Enter(Wants(60), onMains: true);
        if (game) Play();
        Console.WriteLine("holding");
        Thread.Sleep(30_000);
        return 0;
    }

    private static void Events()
    {
        using var cable = new WindowsCable();
        var heard = 0;
        cable.Changed += () => heard++;
        cable.Listen();
        Wait(1);
        Check("Windows accepts the registration and calls once straight away", heard == 1, $"{heard}");

        using var clock = new WindowsClock();
        var jumps = 0;
        clock.Jumped += () => jumps++;
        clock.Listen();

        using var alarm = new ClockAlarm();
        DateTime? rang = null;
        alarm.Rang += () => rang = DateTime.UtcNow;
        var due = DateTime.UtcNow.AddSeconds(3);
        alarm.Set(DateTime.UtcNow.AddHours(5));
        alarm.Set(due);
        Wait(2.5);
        Check("the alarm does not ring early", rang is null);
        Wait(2.5);
        Check("the alarm rings at the time it was given", rang is { } at && at >= due.AddMilliseconds(-20) && at < due.AddSeconds(1.5),
            rang is null ? "never" : $"{(rang.Value - due).TotalMilliseconds:0} ms after");
        Console.WriteLine($"        ({(rang - due)?.TotalMilliseconds:0} ms after)");

        rang = null;
        alarm.Set(DateTime.UtcNow.AddMinutes(-10));
        Wait(1.5);
        Check("a time that has passed rings at once, as after sleep", rang is not null);
        rang = null;
        alarm.Set(DateTime.UtcNow.AddSeconds(1));
        alarm.Clear();
        Wait(2.5);
        Check("a cleared alarm does not ring", rang is null);

        // The messages Windows would send, to the hidden window .NET keeps in this process and to
        // no other. The computer is neither put to sleep nor told a different time.
        var window = OwnBroadcastWindow();
        Check("found this process's own window for Windows' messages", window != IntPtr.Zero);
        heard = 0;
        SendMessage(window, WmTimeChange, 0, IntPtr.Zero);
        Wait(0.5);
        Check("a change of the clock arrives", jumps == 1 && heard == 0, $"{jumps}, {heard}");
        SendMessage(window, WmPowerBroadcast, ResumeSuspend, IntPtr.Zero);
        Wait(0.5);
        Check("waking up reaches both parts", jumps == 2 && heard == 1, $"{jumps}, {heard}");
        SendMessage(window, WmPowerBroadcast, PowerStatusChange, IntPtr.Zero);
        Wait(0.5);
        Check("the charge changing reaches neither", jumps == 2 && heard == 1, $"{jumps}, {heard}");
    }

    /// <summary>
    /// What waiting costs, against a process that waits for nothing. Forty seconds before
    /// counting, because Windows keeps the threads it used for a while after the last of the work.
    /// </summary>
    private static void Idle()
    {
        // Islet has this one already: it is the thread every module's Windows events come from.
        SystemEvents.UserPreferenceChanged += static (_, _) => { };
        Wait(1);
        Wait(40);
        var (bare, _) = Count();

        using var cable = new WindowsCable();
        cable.Listen();
        using var clock = new WindowsClock();
        clock.Listen();
        using var alarm = new ClockAlarm();
        alarm.Set(DateTime.UtcNow.AddHours(5));
        Wait(40);
        var (listening, before) = Count();
        Thread.Sleep(5000);
        var (_, after) = Count();
        Console.WriteLine($"        threads: {bare} without, {listening} with both parts waiting; {(after - before).TotalMilliseconds:0} ms of CPU in 5 s");

        static (int Threads, TimeSpan Cpu) Count()
        {
            using var me = Process.GetCurrentProcess();
            return (me.Threads.Count, me.TotalProcessorTime);
        }
    }

    private static void Theme()
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true)!;
        var apps = key.GetValue("AppsUseLightTheme");
        var system = key.GetValue("SystemUsesLightTheme");
        var told = 0;
        UserPreferenceChangedEventHandler hear = (_, _) => Interlocked.Increment(ref told);
        SystemEvents.UserPreferenceChanged += hear;

        try
        {
            var dark = !QuickActions.IsDarkMode();
            new WindowsTheme().Set(dark);
            Check("the theme switched", QuickActions.IsDarkMode() == dark);
            Wait(2);
            Check("and other programs were told", told > 0);
        }
        finally
        {
            // The other way round first, so that everybody is told again.
            new WindowsTheme().Set(!QuickActions.IsDarkMode());
            if (apps is not null) key.SetValue("AppsUseLightTheme", apps, RegistryValueKind.DWord);
            if (system is not null) key.SetValue("SystemUsesLightTheme", system, RegistryValueKind.DWord);
            Wait(1);
            SystemEvents.UserPreferenceChanged -= hear;
        }

        Check("and is back", Equals(key.GetValue("AppsUseLightTheme"), apps) && Equals(key.GetValue("SystemUsesLightTheme"), system));
    }

    /// <summary>Waits with the dispatcher running, which is where every event arrives.</summary>
    private static void Wait(double seconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background,
            (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static IntPtr OwnBroadcastWindow()
    {
        var found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            var name = new char[256];
            var length = GetClassName(window, name, name.Length);
            if (owner != Environment.ProcessId || !new string(name, 0, length).StartsWith(".NET-BroadcastEventWindow", StringComparison.Ordinal)) return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private const uint WmTimeChange = 0x001E;
    private const uint WmPowerBroadcast = 0x0218;
    private const int PowerStatusChange = 0xA;
    private const int ResumeSuspend = 0x7;

    private delegate bool WindowProc(IntPtr window, IntPtr context);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowProc proc, IntPtr context);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, [Out] char[] name, int length);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out int process);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
