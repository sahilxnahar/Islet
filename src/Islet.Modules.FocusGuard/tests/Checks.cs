// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Islet.Modules.Usage;

namespace Islet.Modules.FocusGuard.Tests;

/// <summary>
/// Headless checks for the Focus guard. Safe to run while Islet is live: which program is in
/// front, the clock and the Pomodoro are pretend ones, and no real window is looked at or touched.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        Run(OfferChecks);
        Run(AnswerChecks);
        Run(LeftAloneChecks);
        Run(StrictChecks);
        Run(StubbornChecks);
        Run(BlockChecks);
        Run(PomodoroChecks);
        Run(SleepChecks);
        Run(MuddleChecks);
        Run(CallChecks);
        Run(OptionsChecks);
        Run(ModuleChecks);
        Run(CommandChecks);
        Run(PageChecks);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
        Console.WriteLine();
        Console.WriteLine(section.Method.Name);
        var began = Stopwatch.GetTimestamp();
        try
        {
            section();
        }
        catch (Exception ex)
        {
            Check($"{section.Method.Name} ran to the end", false, ex.ToString());
        }

        Console.WriteLine($"        ({Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s)");
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (ok) _passed++;
        else _failed++;

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok || saw is null ? "" : $"  — saw: {saw}")}");
    }

    private static readonly ProgramId Chat = new("chat.exe", "Chat");
    private static readonly ProgramId Game = new("game.exe", "Game");
    private static readonly ProgramId Editor = new("editor.exe", "Editor");
    private static readonly ProgramId Islet = new("islet.exe", "Islet");

    private static FocusGuardOptions Both(bool strict = false) => new() { Programs = [Chat, Game], Strict = strict };

    private static TimeSpan Seconds(double s) => TimeSpan.FromSeconds(s);

    private static TimeSpan Minutes(double m) => TimeSpan.FromMinutes(m);
}

/// <summary>A desktop with windows on it, a clock that is moved by hand, and a note of all that was done.</summary>
internal sealed class PretendWorld : IGuardWorld
{
    private readonly Dictionary<IntPtr, ProgramId> _windows = [];
    private readonly List<IntPtr> _order = [];
    private readonly HashSet<IntPtr> _small = [];
    private TimeSpan? _wake;

    internal TimeSpan Time { get; private set; } = TimeSpan.FromHours(5);

    internal TimeSpan Idle { get; set; } = TimeSpan.FromSeconds(2);

    internal Hold Hold { get; set; }

    /// <summary>These do not go away when they are asked to.</summary>
    internal HashSet<IntPtr> Stuck { get; } = [];

    internal HashSet<IntPtr> WithoutButton { get; } = [];

    internal List<string> Did { get; } = [];

    internal bool IsOpen { get; set; }

    internal int Opened { get; set; }

    internal int BusyAsked { get; private set; }

    internal int Looks { get; private set; }

    internal TimeSpan? Wake => _wake is { } at ? at - Time : null;

    public Moment Now => new(Time, Idle);

    public event Action? Fronted;

    public event Action? Woke;

    public InFront? Front()
    {
        Looks++;
        return _order.Count > 0 && _windows.TryGetValue(_order[^1], out var program) ? new InFront(_order[^1], program, program.Key == "islet.exe") : null;
    }

    public Hold Busy(InFront front)
    {
        BusyAsked++;
        return Hold;
    }

    public bool PutAway(IntPtr window, string key)
    {
        if (WithoutButton.Contains(window)) return false;
        Did.Add($"put away {key}");
        if (_windows[window].Key != key) throw new InvalidOperationException("another program's window");
        if (Stuck.Contains(window)) return true;
        _small.Add(window);
        _order.Remove(window);
        Later.Add(() => Fronted?.Invoke());
        return true;
    }

    public bool IsAway(IntPtr window) => _small.Contains(window);

    public void BringBack(IntPtr window)
    {
        Did.Add($"bring back {_windows[window].Key}");
        _small.Remove(window);
        _order.Add(window);
        Later.Add(() => Fronted?.Invoke());
    }

    public void WakeAfter(TimeSpan? time) => _wake = Time + time;

    /// <summary>What Windows says afterwards, and not in the middle of being asked.</summary>
    internal List<Action> Later { get; } = [];

    internal IntPtr To(ProgramId program, int number = 1)
    {
        var window = program.Key.GetHashCode(StringComparison.Ordinal) * 10L + number;
        var handle = new IntPtr(window);
        _windows[handle] = program;
        _small.Remove(handle);
        _order.Remove(handle);
        _order.Add(handle);
        Fronted?.Invoke();
        Settle();
        return handle;
    }

    /// <summary>The desktop, the Start menu or the lock screen.</summary>
    internal void ToWindows()
    {
        _order.Add(IntPtr.Zero);
        Fronted?.Invoke();
        Settle();
    }

    internal void Settle()
    {
        while (Later.Count > 0)
        {
            var next = Later[0];
            Later.RemoveAt(0);
            next();
        }
    }

    /// <summary>Time goes by, and the timer rings on the way.</summary>
    internal void Pass(TimeSpan time)
    {
        Settle();
        var until = Time + time;
        while (_wake is { } at && at <= until)
        {
            Time = at > Time ? at : Time;
            _wake = null;
            Woke?.Invoke();
            Settle();
        }

        Time = until;
    }

    /// <summary>The clock goes on and no timer does. Then it wakes up.</summary>
    internal void Sleep(TimeSpan time)
    {
        Time += time;
        if (_wake is { } at) _wake = at + time;
        Fronted?.Invoke();
        Settle();
    }

    public void Dispose()
    {
        IsOpen = false;
        _wake = null;
        if (Fronted is not null || Woke is not null) throw new InvalidOperationException("still being listened to");
    }
}
