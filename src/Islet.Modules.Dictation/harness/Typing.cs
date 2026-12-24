// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Forms = System.Windows.Forms;

namespace Islet.Modules.Dictation.Harness;

/// <summary>
/// A window in a process of its own, that says over a pipe what was typed into it. It is
/// the only thing that the harness ever types into.
/// </summary>
internal sealed class TestWindow : IDisposable
{
    private readonly Process _process;

    internal TestWindow(string kind)
    {
        _process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["window", kind])
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true,
        })!;
        Handle = nint.Parse(_process.StandardOutput.ReadLine()!, System.Globalization.CultureInfo.InvariantCulture);
    }

    internal IntPtr Handle { get; }

    internal string Text => Ask("read");

    internal void Front() => Ask("front");

    internal void Clear() => Ask("clear");

    private string Ask(string what)
    {
        _process.StandardInput.WriteLine(what);
        return _process.StandardOutput.ReadLine()!.Replace("\\n", "\n", StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (!_process.HasExited) _process.Kill();
        _process.WaitForExit();
        _process.Dispose();
    }

    internal static int Run(string kind)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Func<string> read;
        Action clear, front;
        IntPtr handle;
        var dispatcher = Dispatcher.CurrentDispatcher;

        if (kind.StartsWith("old", StringComparison.Ordinal))
        {
            var box = new Forms.TextBox { Multiline = kind == "old", Dock = Forms.DockStyle.Fill, UseSystemPasswordChar = kind == "old-password", MaxLength = 0 };
            var form = new Forms.Form { Text = "Islet dictation test window", Width = 500, Height = 220, TopMost = true, Controls = { box } };
            form.Show();
            (read, clear, handle) = (() => box.Text, box.Clear, form.Handle);
            front = () => (_, _) = (form.Focus(), box.Focus());
        }
        else
        {
            var box = new TextBox { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap };
            var secret = new PasswordBox();
            Control used = kind == "password" ? secret : box;
            var window = new Window { Title = "Islet dictation test window", Width = 500, Height = 220, Topmost = true, Content = used };
            window.Show();
            handle = new WindowInteropHelper(window).Handle;
            read = () => kind == "password" ? secret.Password : box.Text;
            clear = () =>
            {
                secret.Clear();
                box.Clear();
            };
            front = () => (_, _) = (window.Activate(), used.Focus());
        }

        Console.WriteLine(handle.ToString(System.Globalization.CultureInfo.InvariantCulture));
        new Thread(() =>
        {
            while (Console.ReadLine() is { } line)
            {
                var answer = dispatcher.Invoke(() =>
                {
                    if (line == "clear") clear();
                    if (line == "front")
                    {
                        Program.ToFront(handle);
                        front();
                    }

                    return line == "read" ? read().Replace("\r", "", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) : "";
                }, DispatcherPriority.ContextIdle);
                Console.WriteLine(answer);
            }

            dispatcher.InvokeShutdown();
        }) { IsBackground = true }.Start();
        Dispatcher.Run();
        return 0;
    }
}

internal static partial class Program
{
    private const string Words = "The quick brown fox jumps over the lazy dog, twice. दो सखियाँ लखनऊ में रहती थीं। It cost £12.50 — “not much” 🙂. ";

    /// <summary>Until nobody has touched the keyboard or the mouse for a while, because the test windows come to the front.</summary>
    private static void WaitForQuiet()
    {
        var info = new LastInput { Size = 8 };
        for (var tries = 0; tries < 600; tries++)
        {
            _ = GetLastInputInfo(ref info);
            if (unchecked((uint)Environment.TickCount - info.Time) > 4000) return;
            Thread.Sleep(100);
        }

        throw new TimeoutException("Somebody is using the computer. Nothing was typed.");
    }

    private static bool Ready(TestWindow window)
    {
        for (var tries = 0; tries < 20; tries++)
        {
            window.Front();
            Thread.Sleep(100);
            if (GetForegroundWindow() == window.Handle) return true;
        }

        Check("a test window could be brought to the front", false);
        return false;
    }

    private static void Typing()
    {
        var desk = new Desk();
        Delivery Type(Target target, string text, CancellationToken stop = default) => desk.TypeAsync(target, text, stop).GetAwaiter().GetResult();
        WaitForQuiet();

        foreach (var kind in new[] { "new", "old" })
        {
            using var window = new TestWindow(kind);
            if (!Ready(window)) return;
            var target = desk.InFront()!.Value;
            Check($"{kind}: the window in front is the test window", target.Window == window.Handle);
            Check($"{kind}: it is not a password box", !desk.IsPasswordAsync(target).GetAwaiter().GetResult());
            var text = string.Concat(Enumerable.Repeat(Words, 12));
            var began = Stopwatch.GetTimestamp();
            var result = Type(target, text);
            var took = Stopwatch.GetElapsedTime(began);
            Thread.Sleep(300);
            var there = window.Text;
            Check($"{kind}: {text.Length} characters arrive, every one and in order", result == Delivery.Typed && there == text, $"{result}, {took.TotalMilliseconds:0} ms, {there.Length} there");
        }

        foreach (var kind in new[] { "password", "old-password" })
        {
            using var window = new TestWindow(kind);
            if (!Ready(window)) return;
            var target = desk.InFront()!.Value;
            var began = Stopwatch.GetTimestamp();
            var known = desk.IsPasswordAsync(target).GetAwaiter().GetResult();
            var took = Stopwatch.GetElapsedTime(began);
            var result = Type(target, "SECRET");
            Thread.Sleep(200);
            Check($"{kind}: it is known to be one, and nothing is typed", known && result == Delivery.Password && window.Text.Length == 0, $"{result}, asked in {took.TotalMilliseconds:0} ms");
        }

        using (var first = new TestWindow("new"))
        using (var second = new TestWindow("new"))
        {
            if (!Ready(first)) return;
            var target = desk.InFront()!.Value;
            if (!Ready(second)) return;
            var result = Type(target, "back again");
            Thread.Sleep(200);
            Check("with another window in front, it goes back to the first or keeps the text, and never types in the other",
                second.Text.Length == 0 && (result == Delivery.Typed ? first.Text == "back again" : result == Delivery.NotInFront && first.Text.Length == 0), $"{result}");

            if (!Ready(first)) return;
            first.Clear();
            var text = string.Concat(Enumerable.Repeat(Words, 40));
            var typing = desk.TypeAsync(target, text, CancellationToken.None);
            Thread.Sleep(400);
            second.Front();
            result = typing.GetAwaiter().GetResult();
            Thread.Sleep(300);
            var (one, two) = (first.Text, second.Text);
            Check("another window comes to the front in the middle: it stops", result == Delivery.Interrupted && one.Length > 0 && one.Length < text.Length && text.StartsWith(one, StringComparison.Ordinal), $"{result}, {one.Length} of {text.Length} typed");
            Check($"and no more than one piece of {Desk.AtOnce} goes astray", two.Length <= Desk.AtOnce, $"{two.Length}");

            if (!Ready(first)) return;
            first.Clear();
            using var stop = new CancellationTokenSource(300);
            result = Type(target, text, stop.Token);
            Check("cancelled, it stops", result == Delivery.Cancelled && first.Text.Length < text.Length);
        }

        Target gone;
        using (var window = new TestWindow("new"))
        {
            if (!Ready(window)) return;
            gone = desk.InFront()!.Value;
        }

        Check("the window has closed: nothing is typed anywhere", Type(gone, "nowhere") == Delivery.Gone);

        // Read only. Nothing is typed at either.
        var system = Process.GetProcessesByName("winlogon").FirstOrDefault()?.Id ?? 0;
        Check("a program with more rights than Islet is known to be one", Desk.IsBeyondReach((uint)system) && !Desk.IsBeyondReach((uint)Environment.ProcessId));
    }

    // ---- everything but the microphone ----

    /// <summary>A recording, played to the module as if it were being said.</summary>
    private sealed class Recording(short[] sound) : IMicrophone
    {
        private Thread? _thread;
        private volatile bool _close;

        public void Open(Action<short[]> heard, Action<MicrophoneProblem> failed)
        {
            _close = false;
            _thread = new Thread(() =>
            {
                for (var at = 0; at < sound.Length && !_close; at += 640)
                {
                    heard(sound[at..Math.Min(sound.Length, at + 640)]);
                    Thread.Sleep(39);
                }
            }) { IsBackground = true };
            _thread.Start();
        }

        public void Close()
        {
            _close = true;
            _thread?.Join();
            _thread = null;
        }
    }

    /// <summary>The module, the notice, the engine and the typing, as they are in Islet.</summary>
    private static void Whole(string folder, string clip)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        WaitForQuiet();
        var sound = Clip(clip);
        var store = new EngineStore(folder);
        using var module = new DictationModule { Microphone = new Recording(sound), OpenStore = () => store };
        module.Start();
        using var window = new TestWindow("new");
        if (!Ready(window)) return;

        module.Press();
        Wait(1);
        var notice = app.Windows.OfType<DictationNotice>().SingleOrDefault();
        Check("the notice is there while it listens, and the test window still has the keyboard", notice is { IsVisible: true } && GetForegroundWindow() == window.Handle);
        var handle = new WindowInteropHelper(notice!).Handle;
        Check("it is never on the taskbar or in Alt+Tab, and a click does not give it the keyboard", (GetWindowLong(handle, -20) & 0x08000080) == 0x08000080);
        Wait((sound.Length / 16000.0) - 0.5);
        var began = Stopwatch.GetTimestamp();
        module.Press();
        while (module.Dictation!.Stage == Stage.Working && Stopwatch.GetElapsedTime(began).TotalSeconds < 90) Wait(0.02);
        var took = Stopwatch.GetElapsedTime(began);
        Wait(0.3);
        Check("what was said is in the test window", module.Dictation.Stage == Stage.Idle && window.Text.Length > 0, $"{took.TotalMilliseconds:0} ms after the last word");
        Console.WriteLine($"      {window.Text}|");
        Check("and the notice has gone", !app.Windows.OfType<DictationNotice>().Any());

        // Escape, as Islet hears it. The key goes to the shortcut, and not to the window in front.
        window.Clear();
        module.Press();
        Wait(1);
        if (GetForegroundWindow() != window.Handle) return;
        _ = SendEscape();
        Wait(0.5);
        Check("Escape ends it, and the window in front never hears of it", module.Dictation.Stage == Stage.Idle && window.Text.Length == 0);
        Check("the speech process went at once", Process.GetProcessesByName("Islet.Dictation").Length == 0);

        using (var closing = new TestWindow("new"))
        {
            if (!Ready(closing)) return;
            module.Press();
            Wait(3);
        }

        module.Press();
        while (module.Dictation.Stage == Stage.Working) Wait(0.05);
        Check("the window has closed since: the text is kept", module.Dictation is { Stage: Stage.Kept, Text.Length: > 0 }, module.Dictation.Message);
        module.Stop();
    }

    internal static void ToFront(IntPtr window)
    {
        if (GetForegroundWindow() == window || SetForegroundWindow(window) && GetForegroundWindow() == window) return;

        // Windows does not let a program in the background take the front. For a test window
        // the harness borrows the right from the one that has it, for this one call.
        var other = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        AttachThreadInput(GetCurrentThreadId(), other, true);
        SetForegroundWindow(window);
        AttachThreadInput(GetCurrentThreadId(), other, false);
    }

    private static unsafe uint SendEscape()
    {
        var keys = stackalloc byte[80];
        new Span<byte>(keys, 80).Clear();
        for (var i = 0; i < 2; i++)
        {
            *(uint*)(keys + (40 * i)) = 1;
            *(ushort*)(keys + (40 * i) + 8) = 0x1B;
            *(uint*)(keys + (40 * i) + 12) = i == 0 ? 0u : 2u;
        }

        return SendInput(2, keys, 40);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size, Time;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetLastInputInfo(ref LastInput info);

    [LibraryImport("user32.dll")]
    private static unsafe partial uint SendInput(uint count, byte* inputs, int size);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachThreadInput(uint from, uint to, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);
}
