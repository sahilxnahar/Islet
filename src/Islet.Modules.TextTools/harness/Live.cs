// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.TextTools.Harness;

/// <summary>With real windows, real keys and the real clipboard, which gets back what was on it.</summary>
internal static partial class Program
{
    private const string Words = "The quick brown fox jumps. दो सखियाँ लखनऊ में 🙂 here.";

    /// <summary>
    /// Puts something of its own on the clipboard for as long as it takes, and the person's own
    /// content back at the end, by the module's own way of doing it. It is never looked at.
    /// </summary>
    private static void Live(Action run)
    {
        WaitForQuiet();
        var pc = new Pc();
        if (pc.Keep(out var theirs) != KeepResult.Kept)
        {
            Check("what is on the clipboard could be put back", false, "nothing was tried");
            return;
        }

        // Whatever hangs, the content goes back, and before anybody who runs this loses patience.
        var over = new ManualResetEventSlim();
        var guard = new Thread(() =>
        {
            if (over.Wait(TimeSpan.FromSeconds(75))) return;
            Console.WriteLine(new Pc().Swap(theirs!, out _) ? "  FAIL  it took too long; the clipboard has what was on it before" : "  FAIL  it took too long, and the clipboard could not be put back");
            Environment.Exit(3);
        }) { IsBackground = true };
        guard.Start();

        try
        {
            _ = pc.Swap(Mine, out _);
            run();
        }
        catch (TimeoutException ex)
        {
            Check("the computer was free", false, ex.Message);
        }
        finally
        {
            over.Set();
            Check("the clipboard has what was on it before", pc.Swap(theirs!, out _), $"{theirs!.Formats.Count + theirs.Pictures.Count} kinds of content");
            pc.LetGo(theirs);
        }
    }

    private static readonly byte[] Own = [1, 2, 3, 4, 5, 6, 7];

    /// <summary>Two kinds of content. Registered numbers begin at 0xC000, and this one is of the system.</summary>
    private static Kept Mine => new([(13, Encoding.Unicode.GetBytes("harness\0")), (15, Own)], []);

    private static bool MineIsThere()
    {
        var pc = new Pc();
        if (pc.Keep(out var now) != KeepResult.Kept) return false;
        var good = now!.Formats.Any(f => f.Format == 13 && Pc.TextIn(f.Data) == "harness") && now.Formats.Any(f => f.Format == 15 && f.Data.AsSpan().StartsWith(Own));
        pc.LetGo(now);
        return good;
    }

    // ---- reading and replacing, one kind of field after another ----

    private static void ReadingLive()
    {
        var pc = new Pc();
        var grabber = new Grabber(pc);
        foreach (var kind in (Environment.GetEnvironmentVariable("ONLY")?.Split(',') ?? ["old", "new", "old-rich", "rich", "silent"]))
        {
            using var window = new TestWindow(kind);
            window.Text = Words;
            if (!Ready(window)) return;
            window.Select(4, 11);
            Thread.Sleep(100);

            var began = Stopwatch.GetTimestamp();
            var (picked, trouble) = grabber.ReadAsync(IntPtr.Zero, mayCopy: true).GetAwaiter().GetResult();
            var took = Stopwatch.GetElapsedTime(began);
            Check($"{kind}: the selected text is read", picked?.Text == "quick brown", $"{trouble}, {took.TotalMilliseconds:0} ms, {(picked?.ByCopy == true ? "copied" : "asked")}, editable {picked?.Editable?.ToString() ?? "unknown"}, {picked?.Where.Count} places");
            if (picked is null) continue;
            Check($"{kind}: the clipboard has what was on it", MineIsThere());
            if (GetForegroundWindow() != window.Handle) return;

            began = Stopwatch.GetTimestamp();
            var result = grabber.ReplaceAsync(picked, "QUICK लाल").GetAwaiter().GetResult();
            took = Stopwatch.GetElapsedTime(began);
            var text = window.Text;
            Check($"{kind}: the new text is in its place", result == Trouble.None && text == Words.Replace("quick brown", "QUICK लाल", StringComparison.Ordinal), $"{result}, {took.TotalMilliseconds:0} ms: {text}");
            Check($"{kind}: and the clipboard has what was on it", MineIsThere());
            Undo(window);
            Check($"{kind}: one Undo brings the old text back", window.Text == Words, window.Text);

            window.Select(4, 0);
            Is(kind, "nothing selected", Trouble.Nothing);
        }

        foreach (var kind in (string[])["password", "old-password"])
        {
            using var window = new TestWindow(kind);
            window.Text = "SECRET";
            if (!Ready(window)) return;
            window.Select(0, 6);
            Is(kind, "it is not read", Trouble.Password);
            Check($"{kind}: and nothing was copied", MineIsThere());
        }

        using (var window = new TestWindow("readonly"))
        {
            window.Text = Words;
            if (!Ready(window)) return;
            window.Select(4, 11);
            var picked = grabber.ReadAsync(IntPtr.Zero, mayCopy: true).GetAwaiter().GetResult().Picked;
            Check("readonly: it is read, and known to be one that cannot be changed", picked is { Text: "quick brown", Editable: false });
        }

        using (var window = new TestWindow("new"))
        using (var other = new TestWindow("new"))
        {
            window.Text = other.Text = Words;
            if (!Ready(window)) return;
            window.Select(4, 11);
            Thread.Sleep(100);
            var picked = grabber.ReadAsync(IntPtr.Zero, mayCopy: true).GetAwaiter().GetResult().Picked!;
            if (!Ready(other)) return;
            other.Select(4, 11);
            var result = grabber.ReplaceAsync(picked, "X").GetAwaiter().GetResult();
            Check("another window in front, with the same text selected: neither is changed", result == Trouble.Moved && window.Text == Words && other.Text == Words, $"{result}");
            picked = grabber.ReadAsync(window.Handle, mayCopy: true).GetAwaiter().GetResult().Picked;
            Check("asked for the first window, it is brought back and read", picked?.Text == "quick brown" && GetForegroundWindow() == window.Handle);

            var book = string.Concat(Enumerable.Repeat("Many words in a row. ", 9000));
            window.Text = book;
            window.Select(0, book.Length);
            Thread.Sleep(300);
            var began = Stopwatch.GetTimestamp();
            picked = grabber.ReadAsync(IntPtr.Zero, mayCopy: true).GetAwaiter().GetResult().Picked;
            Check($"{book.Length:n0} characters are read", picked?.Text.Length == book.Length, $"{Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        }

        void Is(string kind, string what, Trouble wanted)
        {
            var (_, trouble) = grabber.ReadAsync(IntPtr.Zero, mayCopy: true).GetAwaiter().GetResult();
            Check($"{kind}: {what}", trouble == wanted, $"{trouble}");
        }
    }

    // ---- the whole module, by its shortcut ----

    private static void WholeLive()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        LoadTheme(app, light: false);
        using var module = new TextToolsModule { OpenSpeaker = static () => new Sapi(volume: 0), Launch = static _ => { } };
        module.Start();
        using var window = new TestWindow("new");
        window.Text = Words;
        if (!Ready(window)) return;
        window.Select(4, 11);

        if (!Press(window, 0x11, 0x12, 0x4A)) return;
        Until(() => module.Bar!.Stage == BarStage.Choosing);
        Wait(0.3);
        var bar = app.Windows.OfType<BarWindow>().SingleOrDefault();
        Check("Ctrl+Alt+J shows the bar", bar is { IsVisible: true });
        if (bar is null) return;
        Check("the test window still has the keyboard", GetForegroundWindow() == window.Handle);
        var handle = new WindowInteropHelper(bar).Handle;
        Check("it is never on the taskbar, and a click does not give it the keyboard", (GetWindowLong(handle, -20) & 0x08000080) == 0x08000080);
        _ = GetWindowRect(handle, out var place);
        var line = module.Bar!.Picked!.Where[0];
        var screen = Screens.FromWindow(handle)!;
        Check("it is over the text and all on the screen", place.Bottom <= line.Top && line.Top - place.Bottom < 40 && new ScreenRect(place.Left, place.Top, place.Right, place.Bottom).FitsInside(screen.WorkArea),
            $"text {line}, bar {place.Left},{place.Top} to {place.Right},{place.Bottom}, screen at {screen.Scale:0.##}");
        Check("it knows where it is itself", bar.Covers == new ScreenRect(place.Left, place.Top, place.Right, place.Bottom), $"{bar.Covers}");

        var wanted = module.Bar.Items.ToList().FindIndex(i => i.Name == "UPPER CASE");
        for (var i = 0; i < wanted; i++) if (!Press(window, 0x27)) return;
        Wait(0.2);
        Check("the arrows move along it, and not in the text", module.Bar.At == wanted);
        if (!Press(window, 0x0D)) return;
        Until(() => module.Bar.Stage == BarStage.Hidden);
        Wait(0.2);
        Check("Enter does it, and no line break is typed", window.Text == Words.Replace("quick brown", "QUICK BROWN", StringComparison.Ordinal), window.Text);
        Check("the bar has gone, and the clipboard has what was on it", !app.Windows.OfType<BarWindow>().Any() && MineIsThere());
        Undo(window);
        Check("one Undo brings the old text back", window.Text == Words, window.Text);

        window.Select(4, 11);
        if (!Summon()) return;
        if (!Press(window, 0x1B)) return;
        Wait(0.2);
        Check("Escape closes it", module.Bar.Stage == BarStage.Hidden && window.Text == Words);
        if (!Summon()) return;
        if (!Press(window, 0x5A)) return;
        Wait(0.2);
        Check("a letter closes it and is typed", module.Bar.Stage == BarStage.Hidden && window.Text.StartsWith("The z fox", StringComparison.OrdinalIgnoreCase), window.Text);
        window.Text = Words;
        window.Select(4, 11);
        if (!Summon()) return;
        _ = GetCursorPos(out var mouse);

        // A click on the window's own text, away from the bar.
        var (x, y) = window.Spot(30);
        if (GetForegroundWindow() != window.Handle) return;
        Click(x, y);
        Wait(0.2);
        Check("a click elsewhere closes it", module.Bar.Stage == BarStage.Hidden);
        window.Select(4, 11);
        if (!Summon()) return;
        bar = app.Windows.OfType<BarWindow>().Single();
        var button = bar.Frames[module.Bar.Items.ToList().FindIndex(i => i.Name == "Count words and characters")];
        var middle = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
        Click((int)middle.X, (int)middle.Y);
        Wait(0.4);
        Check("a click on a button does it, and the test window still has the keyboard", module.Bar is { Stage: BarStage.Telling, Title: "2 words" } && GetForegroundWindow() == window.Handle, $"{module.Bar.Stage} {module.Bar.Title}, at {middle}, bar {bar.Covers}, front {GetForegroundWindow() == window.Handle}");
        _ = SetCursorPos(mouse.X, mouse.Y);
        if (!Press(window, 0x1B)) return;
        Wait(0.2);

        window.Select(4, 11);
        window.Text = string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 2));
        window.Select(0, 88);
        _ = module.Bar.RunAsync(TextActions.Find("read")!, IntPtr.Zero);
        Until(() => module.Reader!.State == Reading.Reading);
        Wait(0.2);
        var notice = app.Windows.OfType<ReadingNotice>().SingleOrDefault();
        Check("reading aloud has its control in the corner, and the test window still has the keyboard", notice is { IsVisible: true } && GetForegroundWindow() == window.Handle, $"{module.Reader!.State} {module.Reader.Message} {module.Bar.Stage} {module.Bar.Title}, front {GetForegroundWindow() == window.Handle}");
        var pause = notice is null ? null : Below(notice).OfType<System.Windows.Controls.Button>().First();
        if (pause is not null)
        {
            var at = pause.PointToScreen(new Point(pause.ActualWidth / 2, pause.ActualHeight / 2));
            Click((int)at.X, (int)at.Y);
            Wait(0.3);
            Check("a click on Pause pauses, and the test window still has the keyboard", module.Reader!.State == Reading.Paused && GetForegroundWindow() == window.Handle, $"{module.Reader.State}, front {GetForegroundWindow() == window.Handle}");
            _ = SetCursorPos(mouse.X, mouse.Y);
            module.Reader.Resume();
        }

        Until(() => module.Reader!.State == Reading.Nothing);
        Check("at the end it goes by itself", !app.Windows.OfType<ReadingNotice>().Any());

        module.Stop();
        Check("switched off, the shortcut does nothing", !ShortcutRegistry.Shared.Bindings.Any(b => b.Action.Id.StartsWith("text-tools.", StringComparison.Ordinal)));

        bool Summon()
        {
            Wait(0.2);
            if (!Press(window, 0x11, 0x12, 0x4A)) return false;
            Until(() => module.Bar!.Stage is BarStage.Choosing or BarStage.Telling);
            Wait(0.2);
            if (module.Bar!.Stage == BarStage.Choosing) return true;
            Check("the bar came", false, module.Bar.Title);
            return false;
        }
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject from) =>
        LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>().SelectMany(static child => Below(child).Prepend(child));

    // ---- by itself ----

    private static void MouseLive()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        LoadTheme(app, light: true);
        using var module = new TextToolsModule { Launch = static _ => { } };
        module.Start();
        module.ShowByItself(true);
        _ = GetCursorPos(out var mouse);
        foreach (var kind in (string[])["new", "old", "old-rich"])
        {
            using var window = new TestWindow(kind);
            window.Text = Words;
            if (!Ready(window)) return;
            Wait(0.3);
            var from = window.Spot(4);
            var to = window.Spot(15);
            var inside = window.Spot(6);
            if (GetForegroundWindow() != window.Handle) return;
            Button(from.X, from.Y, 0x0002);
            for (var step = 1; step <= 5; step++)
            {
                Move(from.X + ((to.X - from.X) * step / 5), from.Y + ((to.Y - from.Y) * step / 5));
                Wait(0.03);
            }

            Button(to.X, to.Y, 0x0004);
            Wait(1.2);
            Check($"{kind}: the bar comes after a drag over some text", module.Bar is { Stage: BarStage.Choosing, HasKeys: false } bar && bar.Picked?.Text.Trim() is "quick brown" or "quick brow" or "uick brown", $"{module.Bar!.Stage} {module.Bar.Picked?.Text}");
            Check($"{kind}: and does not take the keyboard", GetForegroundWindow() == window.Handle);
            module.Bar.Close();
            Wait(0.7);
            Click(inside.X, inside.Y);
            Click(inside.X, inside.Y);
            Wait(1.2);
            Check($"{kind}: and after a double click on a word", module.Bar is { Stage: BarStage.Choosing } again && again.Picked?.Text.Trim() == "quick", $"{module.Bar!.Stage} {module.Bar.Picked?.Text}");
            module.Bar.Close();
            Wait(0.7);
            Click(inside.X, inside.Y);
            Wait(1);
            Check($"{kind}: and not after a click", module.Bar.Stage == BarStage.Hidden);
        }

        _ = SetCursorPos(mouse.X, mouse.Y);
        module.Stop();
    }

    // ---- a page in a browser of its own ----

    /// <summary>Edge with an empty profile that is thrown away, showing one page that is written here. It loads nothing.</summary>
    private static void EdgeLive()
    {
        foreach (var editable in (bool[])[true, false])
        {
            // The title says what is in the field, so that nothing has to be asked of the page.
            InEdge(editable
                ? "<!doctype html><meta charset=utf-8><title>harness</title><textarea id=t style='width:90%;height:120px;font-size:18px'>The quick brown fox</textarea><script>t.oninput=()=>document.title='harness '+t.value;t.focus();t.setSelectionRange(4,15);document.title='harness '+t.value</script>"
                : "<!doctype html><meta charset=utf-8><title>harness page</title><p id=t style='font-size:18px'>The quick brown fox</p><script>getSelection().setBaseAndExtent(t.firstChild,4,t.firstChild,15)</script>", (edge, window) =>
            {
                var grabber = new Grabber(new Pc());
                var what = editable ? "a field in a page" : "a page";
                for (var time = 1; time <= 2; time++)
                {
                    var began = Stopwatch.GetTimestamp();
                    var (picked, trouble) = grabber.ReadAsync(window, mayCopy: true).GetAwaiter().GetResult();
                    Check($"{what}: the selected text is read, time {time}", picked?.Text == "quick brown", $"{trouble}, {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms, {(picked?.ByCopy == true ? "copied" : "asked")}, editable {picked?.Editable?.ToString() ?? "unknown"}, {picked?.Where.Count} places");
                    Check($"{what}: the clipboard has what was on it", MineIsThere());
                    if (time == 1 || picked is null) continue;
                    var result = grabber.ReplaceAsync(picked, "QUICK").GetAwaiter().GetResult();
                    if (!editable)
                    {
                        Check($"{what}: cannot be changed, and is not", result == Trouble.ReadOnly, $"{result}");
                        continue;
                    }

                    Thread.Sleep(300);
                    edge.Refresh();
                    Check($"{what}: the new text is in its place", result == Trouble.None && edge.MainWindowTitle == "harness The QUICK fox", $"{result} {edge.MainWindowTitle}");
                    if (GetForegroundWindow() != window) return;
                    Send((0x11, 0), (0x5A, 0), (0x5A, 2), (0x11, 2));
                    Thread.Sleep(400);
                    edge.Refresh();
                    Check($"{what}: one Undo brings the old text back", edge.MainWindowTitle == "harness The quick brown fox", edge.MainWindowTitle);
                }
            });
        }
    }

    private static void InEdge(string html, Action<Process, IntPtr> run)
    {
        var program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
        if (!File.Exists(program))
        {
            Console.WriteLine("  Edge is not here");
            return;
        }

        // A profile for each time: the last one may still be closing.
        var folder = Path.Combine(Log.Directory, "edge", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var page = Path.Combine(folder, "page.html");
        File.WriteAllText(page, html);
        using var edge = Process.Start(new ProcessStartInfo(program,
            [$"--user-data-dir={folder}\\profile", "--app=" + new Uri(page).AbsoluteUri, "--no-first-run", "--disable-background-networking", "--disable-sync", "--disable-extensions", "--window-size=700,400", "--window-position=300,200"]))!;
        try
        {
            IntPtr window = IntPtr.Zero;
            var began = Stopwatch.GetTimestamp();
            while (window == IntPtr.Zero && Stopwatch.GetElapsedTime(began).TotalSeconds < 15)
            {
                Thread.Sleep(200);
                edge.Refresh();
                if (edge.HasExited) break;
                if (edge.MainWindowTitle.StartsWith("harness", StringComparison.Ordinal)) window = edge.MainWindowHandle;
            }

            Check("Edge opened its own window", window != IntPtr.Zero);
            if (window == IntPtr.Zero) return;
            Thread.Sleep(1500);
            ToFront(window);
            Thread.Sleep(500);
            if (GetForegroundWindow() != window)
            {
                Check("it could be brought to the front", false);
                return;
            }

            run(edge, window);
        }
        finally
        {
            // The way a person closes it. Its helpers go with it.
            _ = edge.CloseMainWindow();
            _ = edge.WaitForExit(3000);
            if (!edge.HasExited) edge.Kill(entireProcessTree: true);
            _ = edge.WaitForExit(5000);
            Check("Edge has gone again", edge.HasExited);
            Thread.Sleep(500);
        }
    }

    // ---- keys, mouse and windows ----

    /// <summary>Until nobody has touched the keyboard or the mouse for a while, because the test windows come to the front.</summary>
    private static void WaitForQuiet()
    {
        var info = new LastInput { Size = 8 };
        for (var tries = 0; tries < 450; tries++)
        {
            _ = GetLastInputInfo(ref info);
            if (unchecked((uint)Environment.TickCount - info.Time) > 4000) return;
            Thread.Sleep(100);
        }

        throw new TimeoutException("Somebody is using the computer. Nothing was pressed.");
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

    private static void Undo(TestWindow window)
    {
        if (GetForegroundWindow() != window.Handle) return;
        Send((0x11, 0), (0x5A, 0), (0x5A, 2), (0x11, 2));
        Thread.Sleep(250);
    }

    /// <summary>All of them down and then up again, and only into the test window.</summary>
    private static bool Press(TestWindow window, params ushort[] keys)
    {
        if (GetForegroundWindow() != window.Handle)
        {
            Check("the test window is in front", false, "no key was pressed");
            return false;
        }

        Send([.. keys.Select(k => (k, 0u)), .. keys.Reverse().Select(k => (k, 2u))]);
        Wait(0.05);
        return true;
    }

    private static void Until(Func<bool> done)
    {
        var began = Stopwatch.GetTimestamp();
        while (!done() && Stopwatch.GetElapsedTime(began).TotalSeconds < 12) Wait(0.02);
    }

    private static unsafe void Send(params (ushort Key, uint Flags)[] keys)
    {
        var inputs = stackalloc byte[40 * keys.Length];
        new Span<byte>(inputs, 40 * keys.Length).Clear();
        for (var i = 0; i < keys.Length; i++)
        {
            *(uint*)(inputs + (40 * i)) = 1;
            *(ushort*)(inputs + (40 * i) + 8) = keys[i].Key;
            *(uint*)(inputs + (40 * i) + 12) = keys[i].Flags | (keys[i].Key is >= 0x21 and <= 0x2E ? 1u : 0u);
        }

        _ = SendInput((uint)keys.Length, inputs, 40);
    }

    private static void Click(int x, int y)
    {
        Button(x, y, 0x0002);
        Button(x, y, 0x0004);
    }

    private static unsafe void Button(int x, int y, uint what)
    {
        Move(x, y);
        var input = stackalloc byte[40];
        new Span<byte>(input, 40).Clear();
        *(uint*)(input + 20) = what;
        _ = SendInput(1, input, 40);
        Wait(0.04);
    }

    /// <summary>By the mouse's own message as well, so that a window that is dragged over hears of it.</summary>
    private static void Move(int x, int y)
    {
        _ = SetCursorPos(x, y);
        Wait(0.02);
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

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size, Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Spot
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetLastInputInfo(ref LastInput info);

    [LibraryImport("user32.dll")]
    private static unsafe partial uint SendInput(uint count, byte* inputs, int size);

    [LibraryImport("user32.dll")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out Spot spot);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(IntPtr window, out Box rect);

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
