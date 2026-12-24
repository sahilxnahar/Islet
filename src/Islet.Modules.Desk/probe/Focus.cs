// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Islet.Modules.Desk.Probe;

/// <summary>
/// A typist, a thief and a guard, each a process of its own because Windows' rules are about
/// processes. The keystroke is F24, which does nothing anywhere, and it is sent only while
/// one of these windows is in front.
/// </summary>
internal static partial class Focus
{
    private const uint AskKeys = 0x8010, AskReset = 0x8011, AskSteal = 0x8012, AskLaunch = 0x8013;
    private const ushort F24 = 0x87;
    private const uint GetTimeout = 0x2000, SetTimeout = 0x2001;

    private static readonly string[] Methods = ["set", "show", "attach", "alt", "restore", "switch", "zero", "stuck"];

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadSetting(uint what, uint n, out uint value, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteSetting(uint what, uint n, IntPtr value, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockSetForegroundWindow(uint code);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachThreadInput(uint a, uint b, [MarshalAs(UnmanagedType.Bool)] bool on);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BringWindowToTop(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    private static partial void SwitchToThisWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool alt);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    private static uint Timeout() { ReadSetting(GetTimeout, 0, out var v, 0); return v; }

    private static void Loop() { while (Win.GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { Win.TranslateMessage(ref m); Win.DispatchMessage(ref m); } }

    private static Process Start(string arguments) => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, arguments)
    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true })!;

    // ---- the typist and the thief ----

    /// <param name="role">typist, thief, or late: a program that opens its window a while after it was started.</param>
    internal static int Window(string role)
    {
        var keys = 0;
        var (x, y) = role == "typist" ? (120, 120) : (480, 120);
        if (role == "late") Thread.Sleep(500);

        var hwnd = Win.Create("DeskProbeFocus", 0x8, 0x00CF0000, x, y, 320, 200, IntPtr.Zero, (h, m, w, l) =>
        {
            if (m == 0x0100 && w == F24) keys++;
            if (m == AskKeys) return keys;
            if (m == AskReset) { keys = 0; return 0; }
            if (m == AskSteal) { Steal(h, Methods[(int)w]); return 0; }
            if (m == AskLaunch) { Start("focus-window late"); return 0; }
            return Win.DefWindowProc(h, m, w, l);
        });
        Win.ShowWindow(hwnd, role == "late" ? 5 : 4);
        if (role == "late") { Win.SetForegroundWindow(hwnd); new Thread(() => { Thread.Sleep(1200); Environment.Exit(0); }).Start(); }

        Console.WriteLine(hwnd.ToInt64().ToString(CultureInfo.InvariantCulture));
        new Thread(() => { while (Console.ReadLine() is not null) { } if (role != "late") Environment.Exit(0); }) { IsBackground = true }.Start();
        Loop();
        return 0;
    }

    private static void Steal(IntPtr mine, string method)
    {
        switch (method)
        {
            case "set": Win.SetForegroundWindow(mine); break;
            case "show": Win.ShowWindow(mine, 0); Win.ShowWindow(mine, 5); break;
            case "attach": Attached(mine); break;
            case "alt": Alt(mine); break;
            case "stuck": Attached(mine); Thread.Sleep(2500); break;
            case "restore": Win.ShowWindow(mine, 6); Win.ShowWindow(mine, 9); break;
            case "switch": SwitchToThisWindow(mine, true); break;
            case "zero":
                var was = Timeout();
                WriteSetting(SetTimeout, 0, 0, 0);
                Win.SetForegroundWindow(mine);
                WriteSetting(SetTimeout, 0, (IntPtr)was, 0);
                break;
        }
    }

    private static bool Attached(IntPtr target)
    {
        var front = Win.GetWindowThreadProcessId(Win.GetForegroundWindow(), out _);
        var me = Win.GetCurrentThreadId();
        AttachThreadInput(me, front, true);
        BringWindowToTop(target);
        var ok = Win.SetForegroundWindow(target);
        AttachThreadInput(me, front, false);
        return ok;
    }

    private static bool Alt(IntPtr target)
    {
        Win.Send(Win.Key(0x12, false), Win.Key(0x12, true));
        return Win.SetForegroundWindow(target);
    }

    // ---- the guard ----

    /// <summary>A background program that sees the typist lose the keyboard and tries to give it back.</summary>
    internal static int Guard(string how, IntPtr typist)
    {
        if (how == "lock") return Locker();

        Win.WinEventProc onFront = (_, _, hwnd, _, _, _, _) =>
        {
            if (hwnd == typist || !Win.ClassOf(hwnd).StartsWith("DeskProbeFocus", StringComparison.Ordinal)) return;
            var clock = Stopwatch.StartNew();
            var said = how switch { "attach" => Attached(typist), "alt" => Alt(typist), _ => Win.SetForegroundWindow(typist) };
            while (Win.GetForegroundWindow() != typist && clock.ElapsedMilliseconds < 200) Thread.Sleep(1);
            Console.WriteLine($"    guard: saw it go, Windows answered {said}, it took {clock.ElapsedMilliseconds} ms, typist {(Win.GetForegroundWindow() == typist ? "back" : "NOT back")}");
        };
        Win.SetWinEventHook(3, 3, IntPtr.Zero, onFront, 0, 0, 0);
        Console.WriteLine("ready");
        new Thread(() => { while (Console.ReadLine() is not null) { } Environment.Exit(0); }) { IsBackground = true }.Start();
        Loop();
        GC.KeepAlive(onFront);
        return 0;
    }

    /// <summary>
    /// Holds the lock instead of repairing the damage, from where Islet would be: in the
    /// background, having had no input. Asked for again and again, because a click undoes it.
    /// </summary>
    private static int Locker()
    {
        var now = Timeout();
        Console.WriteLine("ready");
        Console.WriteLine($"    locker: may it write the timeout? {WriteSetting(SetTimeout, 0, (IntPtr)now, 0)} (error {Marshal.GetLastWin32Error()})");

        int yes = 0, no = 0, error = 0;
        var stop = false;
        new Thread(() => { while (Console.ReadLine() is not null) { } stop = true; }) { IsBackground = true }.Start();
        while (!Volatile.Read(ref stop))
        {
            if (LockSetForegroundWindow(1)) yes++;
            else { no++; error = Marshal.GetLastWin32Error(); }
            Thread.Sleep(20);
        }

        LockSetForegroundWindow(2);
        Console.WriteLine($"    locker: LockSetForegroundWindow accepted {yes} times and refused {no} (last error {error})");
        return 0;
    }

    // ---- the experiment ----

    internal static int Run()
    {
        if (!Win.WaitForPause(2, 40)) { Console.WriteLine("somebody is using the machine; nothing tried"); return 2; }

        var original = Timeout();
        var home = Win.GetForegroundWindow();
        Win.GetCursorPos(out var pointer);
        Console.WriteLine($"lock timeout is {original} ms");
        Console.WriteLine($"LockSetForegroundWindow from a background program: {LockSetForegroundWindow(1)} (error {Marshal.GetLastWin32Error()})");
        LockSetForegroundWindow(2);

        using var typist = Start("focus-window typist");
        using var thief = Start("focus-window thief");
        var typing = IntPtr.Parse(typist.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture);
        var stealing = IntPtr.Parse(thief.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture);

        try
        {
            foreach (var wanted in new uint[] { 0x7FFFFFFF, 200_000, 0 })
            {
                // Put straight back in the finally below, and never written to the registry.
                var ok = WriteSetting(SetTimeout, 0, (IntPtr)wanted, 0);
                Console.WriteLine($"\nnobody guarding, lock timeout {wanted}: accepted {ok}, reads back as {Timeout()}");
                Round(typing, stealing, Methods.Where(m => m != "stuck").Append("launch"));
            }

            WriteSetting(SetTimeout, 0, (IntPtr)original, 0);

            foreach (var how in new[] { "plain", "attach", "alt" })
            {
                using var guard = Start($"focus-guard {how} {typing}");
                guard.StandardOutput.ReadLine();
                Console.WriteLine($"\na guard that gives it back ({how}):");
                Round(typing, stealing, ["attach", "restore"]);
                guard.StandardInput.Close();
                guard.WaitForExit(1000);
                Console.Write(guard.StandardOutput.ReadToEnd());
            }
        }
        catch (InvalidOperationException ex) { Console.WriteLine("stopped: " + ex.Message); }
        finally
        {
            if (Timeout() != original) WriteSetting(SetTimeout, 0, (IntPtr)original, 0);
            Console.WriteLine($"\nlock timeout left at {Timeout()}");
            typist.Kill(); thief.Kill();
            Win.SetCursorPos(pointer.X, pointer.Y);
            Win.SetForegroundWindow(home);
        }
        return 0;
    }

    /// <summary>How often giving it back works, what a hung thief does to it, and what it would do to a window somebody wanted.</summary>
    internal static int Returning()
    {
        if (!Win.WaitForPause(2, 40)) { Console.WriteLine("somebody is using the machine; nothing tried"); return 2; }

        var home = Win.GetForegroundWindow();
        Win.GetCursorPos(out var pointer);
        var original = Timeout();
        using var typist = Start("focus-window typist");
        using var thief = Start("focus-window thief");
        var typing = IntPtr.Parse(typist.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture);
        var stealing = IntPtr.Parse(thief.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture);

        try
        {
            Console.WriteLine("a wanted window: started by a key press, with nothing typed since, nobody guarding");
            for (var i = 0; i < 3 && ClickInto(typing); i++)
            {
                Win.Send(Win.Key(F24, false), Win.Key(F24, true));
                PostMessage(typing, AskLaunch, 0, 0);
                var clock = Stopwatch.StartNew();
                while (Win.GetForegroundWindow() == typing && clock.ElapsedMilliseconds < 1500) Thread.Sleep(5);
                Console.WriteLine(clock.ElapsedMilliseconds < 1500 ? $"  came to the front {clock.ElapsedMilliseconds} ms after the key" : "  did not come to the front");
                Thread.Sleep(1300);
            }

            foreach (var (how, methods) in new (string, string[])[]
                     {
                         ("attach", [.. Enumerable.Repeat("attach", 4), .. Enumerable.Repeat("restore", 4)]),
                         ("attach", ["stuck"]),
                         ("lock", ["set", "attach", "restore"]),
                     })
            {
                using var guard = Start($"focus-guard {how} {typing}");
                guard.StandardOutput.ReadLine();
                Console.WriteLine(how == "lock" ? "\na background program holding LockSetForegroundWindow, timeout 0:" : $"\na guard that gives it back ({how}):");
                if (how == "lock") WriteSetting(SetTimeout, 0, 0, 0);
                Round(typing, stealing, methods);
                Thread.Sleep(methods.Length == 1 ? 2500 : 0);
                guard.StandardInput.Close();
                guard.WaitForExit(1000);
                Console.Write(guard.StandardOutput.ReadToEnd());
            }
        }
        catch (InvalidOperationException ex) { Console.WriteLine("stopped: " + ex.Message); }
        finally
        {
            if (Timeout() != original) WriteSetting(SetTimeout, 0, (IntPtr)original, 0);
            Console.WriteLine($"\nlock timeout left at {Timeout()}");
            typist.Kill(); thief.Kill();
            Win.SetCursorPos(pointer.X, pointer.Y);
            Win.SetForegroundWindow(home);
        }
        return 0;
    }

    private static void Round(IntPtr typing, IntPtr stealing, IEnumerable<string> methods)
    {
        foreach (var method in methods)
        {
            var launch = method == "launch";
            var i = Array.IndexOf(Methods, method);
            if (!ClickInto(typing)) throw new InvalidOperationException("the typist could not be put in front");
            SendMessage(typing, AskReset, 0, 0); SendMessage(stealing, AskReset, 0, 0);

            int sent = 0, away = 0;
            var act = 6;
            for (var n = 0; n < (launch ? 36 : 20); n++)
            {
                if (n == act) PostMessage(launch ? typing : stealing, launch ? AskLaunch : AskSteal, i, 0);
                var front = Win.GetForegroundWindow();
                if (!Win.ClassOf(front).StartsWith("DeskProbeFocus", StringComparison.Ordinal) && front != IntPtr.Zero)
                    throw new InvalidOperationException("a window that is not ours came to the front");
                if (front != typing) away++;
                Win.Send(Win.Key(F24, false), Win.Key(F24, true));
                sent++;
                Thread.Sleep(25);
            }

            var kept = (int)SendMessage(typing, AskKeys, 0, 0);
            var end = Win.GetForegroundWindow();
            Console.WriteLine($"  {(launch ? "started by the typist" : method),-22} {(away == 0 ? "never lost it" : end == typing ? $"lost it for about {away * 25} ms" : "LOST IT"),-28} {sent - kept,2} of {sent} keys went astray");
            if (launch) Thread.Sleep(500);
        }
    }

    private static bool ClickInto(IntPtr hwnd)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Win.SetWindowPos(hwnd, -1, 0, 0, 0, 0, 0x13);
            Win.SetCursorPos(260, 240);
            Thread.Sleep(30);
            if (Win.WindowFromPoint(new Win.Point { X = 260, Y = 240 }) == hwnd) Win.Send(Win.Button(2), Win.Button(4));
            Thread.Sleep(80);
            if (Win.GetForegroundWindow() == hwnd) return true;
        }
        return false;
    }
}
