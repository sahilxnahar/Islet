// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using WpfClipboard = System.Windows.Clipboard;

namespace Islet.Modules.Clipboard.Tests;

/// <summary>
/// The module as it is, hearing of copies that are really made: in a program of its own, in a
/// window station of its own, which is what a clipboard belongs to. Nobody sees that one, and
/// it cannot see yours. Nothing is pasted, since nothing there has the keyboard.
/// </summary>
internal static partial class OwnClipboard
{
    internal const string Outside = "--own-clipboard";
    internal const string Inside = "--own-clipboard-inside";

    private const string Secret = "Quillfeather";

    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    internal static void Start(Action<string, bool> check)
    {
        using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [Outside])
        {
            RedirectStandardOutput = true, CreateNoWindow = true, UseShellExecute = false, Environment = { ["ISLET_CHECKS_VERBOSE"] = "1" },
        })!;
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        foreach (var line in said.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Contains("  ok  ", StringComparison.Ordinal)) check(line.Trim(), true);
            else if (line.Contains("FAIL", StringComparison.Ordinal)) check(line.Trim(), false);
        }

        check("and it ran to its end", said.Contains("that was all", StringComparison.Ordinal) && process.ExitCode == 0);
    }

    /// <summary>
    /// Makes the place, and starts the program that does the checking in it. It has to begin
    /// there: a thread that copies has a window from its first moment, and one with a window
    /// cannot be moved to another desktop.
    /// </summary>
    internal static unsafe int Run(Action<string, bool> check)
    {
        const string Desktop = "clipboard checks";
        var station = CreateWindowStation(null, 0, 0x037F, IntPtr.Zero);
        if (station == IntPtr.Zero || SetProcessWindowStation(station) == 0 || CreateDesktop(Desktop, null, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero) == IntPtr.Zero)
        {
            check("there is a clipboard to try on", false);
            return 1;
        }

        fixed (char* there = $"{NameOf(station)}\\{Desktop}")
        fixed (char* line = $"\"{Environment.ProcessPath}\" {Inside}\0")
        {
            // Its output goes where this one's does.
            var about = new Startup { Size = sizeof(Startup), Desktop = there, Flags = 0x0100, Output = GetStdHandle(-11), Error = GetStdHandle(-12) };
            if (CreateProcess(null, line, IntPtr.Zero, IntPtr.Zero, 1, 0x08000000, IntPtr.Zero, null, &about, out var made) == 0)
            {
                check("a program can be started there", false);
                return 1;
            }

            _ = WaitForSingleObject(made.Process, 90_000);
            _ = GetExitCodeProcess(made.Process, out var code);
            _ = CloseHandle(made.Thread);
            _ = CloseHandle(made.Process);
            return code;
        }
    }

    internal static int RunInside(Action<string, bool> check, Func<int> result)
    {
        // One at a time: every program that this person starts out of sight shares it.
        using var alone = new Mutex(false, "Islet.TextTools.ClipboardChecks");
        try
        {
            _ = alone.WaitOne(TimeSpan.FromSeconds(60));
        }
        catch (AbandonedMutexException)
        {
            // Somebody stopped the last one halfway. It is ours now.
        }

        var good = NameOf(GetProcessWindowStation()) is { Length: > 0 } name && !name.Equals("WinSta0", StringComparison.OrdinalIgnoreCase);
        check($"this is not the clipboard that you use ({NameOf(GetProcessWindowStation())})", good);
        try
        {
            if (good) Copies(check);
            Console.WriteLine("that was all");
        }
        catch (Exception ex)
        {
            // It is a checks program: what went wrong is the result.
            check($"{ex.GetType().Name}: {ex.Message} {ex.StackTrace}".ReplaceLineEndings(" "), false);
        }

        return result();
    }

    private static void Copies(Action<string, bool> check)
    {
        var pasted = new List<string>();
        var target = (IntPtr)77;
        var next = Paster.Next;
        Paster.Next = (_, done) =>
        {
            pasted.Add(WpfClipboard.ContainsText() ? WpfClipboard.GetText() : $"[{WpfClipboard.GetImage()?.PixelWidth}]");
            done(true);
        };

        new ClipboardOptions { PasteInOrder = false, AutoClearAfterSeconds = 3600 }.Save();
        using var module = new ClipboardModule();
        module.Start();
        check("off, there is no order, no shortcut and no command", module.Order is null && !Mine().Any() && !module.Commands().Any(static c => c.Id == "clipboard.next"));

        // What saving the page does.
        var options = (ClipboardOptions)Get(module, "_options")!;
        void Save(bool on)
        {
            options.PasteInOrder = on;
            typeof(ClipboardModule).GetMethod("RefreshOrder", Hidden)!.Invoke(module, null);
        }

        Save(true);
        var order = module.Order!;
        check("switched on, it has three shortcuts and as many commands", Mine().Count() == 3 && module.Commands().Count(static c => c.Id is "clipboard.collect" or "clipboard.next" or "clipboard.all") == 3);
        check("two of them with keys that are free", Mine().Count(static b => !b.Current.IsEmpty) == 2);

        Copy("before it began");
        check("a copy is not collected until somebody says so", order.Count == 0);
        order.Toggle();
        Copy("one");
        Copy("two");
        check("two copies are collected", order.Count == 2);
        CopyWith("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream([0]));
        check("one a password manager marked is not, and it is said", order.Count == 2 && order.Message.Contains("private", StringComparison.Ordinal));
        Copy("three");
        CopyWith("CanIncludeInClipboardHistory", new MemoryStream([0, 0, 0, 0]));
        check("nor one marked to stay out of histories", order.Count == 3 && order.Message.Contains("private", StringComparison.Ordinal));
        options.IgnoredApps = [Process.GetCurrentProcess().ProcessName];
        Copy(Secret);
        check("nor one from an ignored app", order.Count == 3 && order.Message.Contains("private", StringComparison.Ordinal));
        options.IgnoredApps = [];

        var files = new DataObject();
        files.SetData(DataFormats.FileDrop, new[] { Environment.ProcessPath! });
        WpfClipboard.SetDataObject(files, copy: true);
        Settle();
        check("nor files, and it is said", order.Count == 3 && order.Message.Contains("Only text and pictures", StringComparison.Ordinal));
        Copy("four");
        check("the words are gone with the next one", order is { Count: 4, Message: "" });
        WpfClipboard.Clear();
        Settle();
        check("an emptied clipboard is not a copy, and nothing is said", order is { Count: 4, Message: "" });

        WpfClipboard.SetImage(new WriteableBitmap(40, 30, 96, 96, PixelFormats.Bgr32, null));
        Settle();
        check("a picture is", order.Count == 5);
        options.CleanLinks = true;
        options.AnnounceCleanedLinks = false;
        Copy("https://example.com/a?utm_source=x&b=1");
        options.CleanLinks = false;
        check("a link that Islet cleans is one copy", order.Count == 6);

        // Another part of Islet reads a selection through the clipboard, and puts back what was there.
        var clear = Get(module, "_autoClear")!;
        var before = GetClipboardSequenceNumber();
        check("what was copied last is what auto-clear counts for", Armed(clear) == before);
        AppContext.SetData("Islet.Clipboard.PassingThrough", new[] { before, 0u, 0u });
        WpfClipboard.SetText(Secret);
        WpfClipboard.SetText("what was there");
        var after = GetClipboardSequenceNumber();
        AppContext.SetData("Islet.Clipboard.PassingThrough", new[] { before, after, 1u });
        Settle();
        check("what only passes through is neither collected nor in the history", order is { Count: 6, Message: "" } && module.Find("what was there", 9).Count == 0);
        check("and auto-clear goes on counting for what was put back", Armed(clear) == after && before != after);
        Copy("seven");
        check("the next copy counts again", order.Count == 7 && module.Find("seven", 9).Count == 1);

        var kept = module.Kept;
        for (var i = 0; i < 7; i++)
        {
            order.Next(target);
            Settle(0.4);
        }

        check("they come out in the order they went in", string.Join('|', pasted) == "one|two|three|four|[40]|https://example.com/a?b=1|seven");
        check("pasting them is not copying them", order.Ended && module.Kept == kept);
        check("the last one is what auto-clear counts for", Armed(clear) == GetClipboardSequenceNumber());

        order.Cancel();
        order.Toggle();
        Copy("x");
        typeof(ClipboardModule).GetMethod("ClearHistory", Hidden)!.Invoke(module, null);
        check("forgetting the history forgets what was collected", !order.IsOn);
        order.Toggle();
        Copy("y");
        typeof(ClipboardAutoClear).GetMethod("GoAway", Hidden)!.Invoke(clear, ["lock"]);
        check("so does a lock that empties the clipboard", !order.IsOn);
        order.Toggle();
        Copy("z");
        Save(false);
        check("so does switching it off, and its shortcuts go", !order.IsOn && module.Order is null && !Mine().Any());
        Copy("after");
        check("and copies are only copies again", module.Find("after", 9).Count == 1);
        Save(true);
        module.Order!.Toggle();
        module.Stop();
        check("so does stopping the module", module.Order is null && !Mine().Any());

        var files2 = Directory.GetFiles(Log.Directory, "*", SearchOption.AllDirectories);
        check("what was collected is in no file", files2.Length > 0 && !files2.Any(static f => File.ReadAllText(f).Contains(Secret, StringComparison.Ordinal)));
        WpfClipboard.Clear();
        AppContext.SetData("Islet.Clipboard.PassingThrough", null);
        Paster.Next = next;
    }

    private static IEnumerable<ShortcutBinding> Mine() => ShortcutRegistry.Shared.Bindings.Where(static b => b.Action.Id is "clipboard.collect" or "clipboard.next" or "clipboard.all");

    private static object? Get(object from, string field) => from.GetType().GetField(field, Hidden)!.GetValue(from);

    private static uint Armed(object autoClear) => (bool)Get(autoClear, "_armed")! ? (uint)Get(autoClear, "_armedSequence")! : 0;

    private static void Copy(string text)
    {
        // Longer apart than a program that puts one copy there in two goes.
        Settle(0.1);
        WpfClipboard.SetText(text);
        Settle();
    }

    private static void CopyWith(string mark, object value)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, Secret);
        data.SetData(mark, value);
        WpfClipboard.SetDataObject(data, copy: true);
        Settle();
    }

    /// <summary>Until Windows has told everybody.</summary>
    private static void Settle(double seconds = 0.15)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static unsafe string NameOf(IntPtr station)
    {
        var letters = stackalloc char[200];
        _ = GetUserObjectInformation(station, 2, letters, 400, out _);
        return new string(letters);
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Startup
    {
        public int Size;
        public char* Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public IntPtr ReservedToo, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Started
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true)]
    private static unsafe partial int CreateProcess(char* program, char* line, IntPtr security, IntPtr threadSecurity, int inherit, uint flags, IntPtr environment, char* folder, Startup* about, out Started made);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetStdHandle(int which);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    private static partial int GetExitCodeProcess(IntPtr process, out int code);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(IntPtr handle);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowStationW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateWindowStation(string? name, uint flags, uint access, IntPtr security);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetProcessWindowStation(IntPtr station);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetProcessWindowStation();

    [LibraryImport("user32.dll", EntryPoint = "CreateDesktopW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateDesktop(string name, string? device, IntPtr mode, uint flags, uint access, IntPtr security);

    [LibraryImport("user32.dll", EntryPoint = "GetUserObjectInformationW")]
    private static unsafe partial int GetUserObjectInformation(IntPtr what, int index, char* into, uint size, out uint needed);

    [LibraryImport("user32.dll")]
    private static partial uint GetClipboardSequenceNumber();
}
