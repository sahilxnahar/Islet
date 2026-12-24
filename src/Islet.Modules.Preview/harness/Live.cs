// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Islet.Core;

namespace Islet.Modules.Preview.Harness;

/// <summary>
/// Real keys, in a File Explorer window opened here on a folder made here. Before every single
/// key it looks whether that window, or the preview, is the one in front, and stops for good if it is
/// not. The keys come from a thread of their own: sent from the one with the hook they could lock up.
/// </summary>
internal static partial class Program
{
    private const ushort Space = 0x20, Escape = 0x1B, Enter = 0x0D, Home = 0x24, End = 0x23, Down = 0x28, F2 = 0x71, Ctrl = 0x11;

    private static IntPtr _explorer;
    private static Window? _other;
    private static dynamic _view = null!;
    private static PreviewModule _module = null!;
    private static int _drawn;
    private static long _sent, _shown;

    /// <summary>Marks the keys that were sent here, so that nobody else's are ever touched.</summary>
    private const nint Ours = 0x151E7;

    private static volatile bool _keepSpace = true;

    private static void Live()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "islet-preview-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        foreach (var name in new[] { "alpha one", "beta two", "my holiday photo", "my notes", "mz", "red apple", "zeta" }) File.WriteAllText(Path.Combine(folder, name + ".txt"), "This is " + name);

        // Before the module's own: the last one in is the first to hear.
        using var shield = new Shield();
        using var module = new PreviewModule();
        _module = module;
        module.Start();
        Check("Windows let it hear the keys", module.Keys is not null);

        var over = false;
        var hands = new Thread(() =>
        {
            try
            {
                if (OpenExplorer(folder)) Script(folder);
            }
            catch (Exception ex)
            {
                Check("it ran to the end", false, ex.Message);
            }
            finally
            {
                if (_explorer != IntPtr.Zero) PostMessage(_explorer, 0x10, 0, 0);
                over = true;
            }
        });
        hands.SetApartmentState(ApartmentState.STA);
        hands.Start();
        while (!over) Wait(0.05);
        Console.WriteLine($"        {module.Keys!.Keys} keys heard, the slowest held up for {module.Keys.Slowest.TotalMilliseconds:0.00} ms");
        module.Stop();
        Wait(0.8);
        Directory.Delete(folder, recursive: true);
    }

    private static void Script(string folder)
    {
        On(() => _module.Previewer!.Drawn += () =>
        {
            Volatile.Write(ref _shown, Stopwatch.GetTimestamp());
            Interlocked.Increment(ref _drawn);
        });
        Check("the desktop's list can be found, without looking what is in it", ExplorerSelection.FindsTheDesktop());

        Select("alpha one");
        Thread.Sleep(2100);
        var list = Where.Now();
        Check("the list of files is known for one", list.IsKnown, Focus());
        Check("and says what is selected in it", new ExplorerSelection().Read(list) is { Path: not null, Count: 1 }, $"{new ExplorerSelection().Read(list).Count}");
        _sent = Stopwatch.GetTimestamp();
        Key(Space);
        Check("Space shows the file that is selected", Until(() => Showing() == "alpha one.txt"), $"{Showing()}, {Stopwatch.GetElapsedTime(_sent, _shown).TotalMilliseconds:0} ms after the key");
        if (Showing() is null) throw new InvalidOperationException("there is no use in going on");
        Check("File Explorer keeps the keyboard", GetForegroundWindow() == _explorer);
        Check("and the file is still selected", Selection() == "alpha one.txt", Selection());

        foreach (var (key, name) in new[] { (End, "End"), (Home, "Home"), (Down, "Down"), ((ushort)0x27, "Right") })
        {
            Key(key);
            Thread.Sleep(350);
            Check($"{name}: the preview is on the file that is selected", Showing() == Selection() && Showing() is not null, $"{Showing()}, {Selection()}");
        }

        Select("red apple");
        Check("a selection made without a key is followed as well", Until(() => Showing() == "red apple.txt"), Showing());

        Key(Space);
        Check("Space closes it", Until(() => Showing() is null));
        var times = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            Thread.Sleep(500);
            var before = _drawn;
            _sent = Stopwatch.GetTimestamp();
            Key(Space);
            Until(() => _drawn > before);
            Thread.Sleep(20);
            times.Add(Stopwatch.GetElapsedTime(_sent, Volatile.Read(ref _shown)).TotalMilliseconds);
            if (i == 5) break;
            Key(Space);
            Until(() => Showing() is null);
        }

        Console.WriteLine($"        from the key to the file being drawn: {string.Join(", ", times.Select(static t => $"{t:0}"))} ms");
        Until(() => Showing() == "red apple.txt");
        Key(Escape);
        Check("and so does Escape", Until(() => Showing() is null) && Selection() == "red apple.txt", Selection());

        // With the keyboard in the preview: the same keys do the same.
        Thread.Sleep(300);
        Key(Space);
        Until(() => Showing() is not null);
        On(() => _module.Previewer!.TakeKeyboardOrClose());
        Thread.Sleep(300);
        if (GetForegroundWindow() == _explorer)
        {
            Console.WriteLine("        not tried: Windows did not let the preview take the keyboard");
            Key(Space);
        }
        else
        {
            Key(Down);
            Key(0x26);
            Key(0x26);
            Thread.Sleep(500);
            Check("arrows in the preview move the selection in File Explorer", Showing() == Selection() && Selection() != "red apple.txt", $"{Showing()}, {Selection()}");
            _keepSpace = false;
            Key(Space);
            _keepSpace = true;
            Until(() => Showing() is null);
            Thread.Sleep(200);
            Check("Space closes it there too, and the keyboard goes back to the files", Showing() is null && GetForegroundWindow() == _explorer, ClassOf(GetForegroundWindow()));
        }

        Until(() => Showing() is null);
        Thread.Sleep(300);
        Key(Space);
        Until(() => Showing() is not null);
        On(static () =>
        {
            var other = new Window { Title = "Islet check", Width = 200, Height = 80, ShowInTaskbar = false, Left = 100, Top = 100, WindowStartupLocation = WindowStartupLocation.Manual };
            other.Show();
            other.Activate();
            _other = other;
        });
        Thread.Sleep(500);
        var went = GetForegroundWindow() != _explorer;
        Console.WriteLine(went ? "" : "        not tried: Windows did not let another window come to the front");
        if (went) Check("another program coming to the front closes a preview nobody has touched", Until(() => Showing() is null), Showing());
        On(static () => _other!.Close());
        Thread.Sleep(300);
        if (GetForegroundWindow() != _explorer) SetForegroundWindow(_explorer);
        Thread.Sleep(300);
        if (Showing() is not null) Key(Space);

        // From here on no preview may appear, until it is asked for again.
        _drawn = 0;
        _keepSpace = false;
        Select("zeta");
        Thread.Sleep(2100);
        Key(F2);
        Thread.Sleep(400);
        Type("zeta of the garden");
        Key(Enter);
        Thread.Sleep(600);
        Check("a file is renamed, with every space", File.Exists(Path.Combine(folder, "zeta of the garden.txt")), string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName)));
        Check("and no preview came up", _drawn == 0 && Showing() is null);

        // The slow way: longer between two letters than typing to find allows for.
        Thread.Sleep(2100);
        Select("mz");
        Key(F2);
        Thread.Sleep(2500);
        Key('M');
        Thread.Sleep(2300);
        Key(Space);
        Thread.Sleep(300);
        Key('Z');
        Key(Enter);
        Thread.Sleep(600);
        Check("typed slowly as well", File.Exists(Path.Combine(folder, "m z.txt")) && _drawn == 0);

        Thread.Sleep(2100);
        _keepSpace = true;
        Select("alpha one");
        Type("my");
        Key(Space);

        // Kept from the other programs, so handed to File Explorer by hand.
        var list2 = GetFocus();
        PostMessage(list2, 0x100, Space, 0x390001);
        PostMessage(list2, 0x101, Space, unchecked((nint)0xC0390001));
        Thread.Sleep(60);
        Key('N');
        Thread.Sleep(300);
        Check("letters with a space among them find the file they begin", Selection() == "my notes.txt" && _drawn == 0, $"{Selection()}, {_drawn} previews");
        Thread.Sleep(2100);
        Key(Space);
        Check("and two seconds later Space shows it", Until(() => Showing() == "my notes.txt"), Showing());
        Key(Space);
        Until(() => Showing() is null);

        _drawn = 0;
        _keepSpace = false;
        Key('L', Ctrl);
        Thread.Sleep(900);
        Type("a b c");
        Thread.Sleep(2200);
        Key(Space);
        Thread.Sleep(300);
        Check("in the address bar Space is a space", _drawn == 0 && Showing() is null);
        Key(Escape);
        Key(Escape);
        Thread.Sleep(500);

        Key('E', Ctrl);
        Thread.Sleep(900);
        Type("my notes");
        Thread.Sleep(2500);
        Key(Space);
        Thread.Sleep(300);
        Check("and in the search box", _drawn == 0 && Showing() is null);
        string found = "";
        try { found = string.Join(", ", Names()); }
        catch (Exception ex) { found = ex.GetType().Name; }

        Check("which was given the whole of it", found == "my notes.txt", found);
    }

    // ---- hands and eyes ----

    private static bool OpenExplorer(string folder)
    {
        for (var tries = 0; SinceAnyKey().TotalSeconds < 4; tries++)
        {
            if (tries == 40)
            {
                Console.WriteLine("  not tried: somebody is using this PC");
                return false;
            }

            Thread.Sleep(1000);
        }

        dynamic shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")!)!;
        var before = new HashSet<long>();
        foreach (dynamic window in shell.Windows()) before.Add((long)window.HWND);
        using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false })) { }

        for (var i = 0; i < 60 && _explorer == IntPtr.Zero; i++)
        {
            Thread.Sleep(250);
            foreach (dynamic window in shell.Windows())
            {
                try
                {
                    if (!((string)window.LocationURL).Contains(Path.GetFileName(folder), StringComparison.Ordinal)) continue;
                    if (before.Contains((long)window.HWND))
                    {
                        Console.WriteLine("  not tried: it opened in a window that was there already");
                        return false;
                    }

                    _view = window;
                    _explorer = new IntPtr((long)window.HWND);
                }
                catch (COMException)
                {
                    // Still opening.
                }
            }
        }

        Thread.Sleep(1500);
        if (_explorer == IntPtr.Zero) return false;
        if (GetForegroundWindow() != _explorer) SetForegroundWindow(_explorer);
        Thread.Sleep(500);
        return true;
    }

    private static void On(Action what) => Application.Current.Dispatcher.Invoke(what);

    private static string? Showing() => Application.Current.Dispatcher.Invoke(() => _module.Previewer?.Window is { Shown: not null } window ? window.Words.Name : null);

    private static bool Until(Func<bool> so)
    {
        for (var i = 0; i < 150; i++)
        {
            if (so()) return true;
            Thread.Sleep(10);
        }

        return false;
    }

    private static string Selection()
    {
        var names = new List<string>();
        foreach (dynamic item in _view.Document.SelectedItems()) names.Add(Path.GetFileName((string)item.Path));
        return string.Join("; ", names);
    }

    private static List<string> Names()
    {
        var names = new List<string>();
        foreach (dynamic item in _view.Document.Folder.Items()) names.Add(Path.GetFileName((string)item.Path));
        return names;
    }

    private static void Select(string name)
    {
        foreach (dynamic item in _view.Document.Folder.Items())
            if (Path.GetFileNameWithoutExtension((string)item.Path) == name) _view.Document.SelectItem(item, 1 | 4 | 8 | 16);
        Thread.Sleep(300);
    }

    private static void Type(string text)
    {
        foreach (var c in text) Key(char.ToUpperInvariant(c));
    }

    private static void Key(int key, ushort with = 0)
    {
        var front = GetForegroundWindow();
        if (front != _explorer && !Application.Current.Dispatcher.Invoke(() => _module.Previewer?.Window is { } window && new WindowInteropHelper(window).Handle == front)) throw new InvalidOperationException($"the window in front is not ours any more, but a {ClassOf(front)} of {Owner(front)}");

        var keys = new List<Input>();
        if (with != 0) Add(with, 0);
        Add((ushort)key, 0);
        Add((ushort)key, 2);
        if (with != 0) Add(with, 2);
        SendInput((uint)keys.Count, [.. keys], Marshal.SizeOf<Input>());
        Thread.Sleep(60);

        void Add(ushort code, uint flags) => keys.Add(new Input { Type = 1, Extra = Ours, Key = code, Flags = flags | (code is >= 0x21 and <= 0x28 ? 1u : 0) });
    }

    private static IntPtr GetFocus()
    {
        var info = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() };
        GetGUIThreadInfo(GetWindowThreadProcessId(_explorer, out _), ref info);
        return info.Focus;
    }

    /// <summary>
    /// Other programs show files on Space as well, and one that takes the front ends the run. This one
    /// hears a key after the module and before them, and keeps back Space when it was sent here.
    /// Somebody's own keys always go on.
    /// </summary>
    private sealed partial class Shield : IDisposable
    {
        private readonly HookProc _callback;
        private readonly Thread _thread;
        private uint _id;

        internal Shield()
        {
            _callback = Callback;
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                _id = GetCurrentThreadId();
                var hook = SetWindowsHookEx(13, _callback, GetModuleHandle(IntPtr.Zero), 0);
                ready.Set();
                while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
                {
                }

                UnhookWindowsHookEx(hook);
            });
            _thread.Start();
            ready.Wait();
        }

        private static IntPtr Callback(int code, IntPtr message, IntPtr data) =>
            code == 0 && _keepSpace && Marshal.ReadInt32(data) == Space && Marshal.ReadIntPtr(data, 16) == Ours ? 1 : CallNextHookEx(IntPtr.Zero, code, message, data);

        public void Dispose()
        {
            PostThreadMessage(_id, 0x12, 0, 0);
            _thread.Join(2000);
        }

        private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct Msg
        {
            public IntPtr Window;
            public uint Message;
            public nint W, L;
            public uint Time;
            public int X, Y;
        }

        [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
        private static partial IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint thread);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool UnhookWindowsHookEx(IntPtr hook);

        [LibraryImport("user32.dll")]
        private static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
        private static partial int GetMessage(out Msg message, IntPtr window, uint first, uint last);

        [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool PostThreadMessage(uint thread, uint message, nint w, nint l);

        [LibraryImport("kernel32.dll")]
        private static partial uint GetCurrentThreadId();

        [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
        private static partial IntPtr GetModuleHandle(IntPtr name);
    }

    /// <summary>What has the keyboard in our own window, and what that is in. Classes, no titles.</summary>
    private static string Focus()
    {
        var info = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() };
        GetGUIThreadInfo(GetWindowThreadProcessId(_explorer, out _), ref info);
        var classes = new List<string>();
        for (var at = info.Focus; at != IntPtr.Zero && classes.Count < 5; at = GetParent(at)) classes.Add(ClassOf(at));
        return $"{string.Join(" in ", classes)}, flags {info.Flags}, front {ClassOf(GetForegroundWindow())}";
    }

    private static string Owner(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out var id);
        using var process = Process.GetProcessById((int)id);
        return process.ProcessName;
    }

    private static string ClassOf(IntPtr window)
    {
        var name = new char[128];
        return new string(name, 0, GetClassName(window, name, name.Length));
    }

    private struct GuiInfo
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, Menu, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetGUIThreadInfo(uint thread, ref GuiInfo info);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetParent(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int length);

    private static TimeSpan SinceAnyKey()
    {
        var last = new LastInput { Size = 8 };
        GetLastInputInfo(ref last);
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - last.Time));
    }

    private struct LastInput
    {
        public uint Size, Time;
    }

    /// <summary>A keyboard's, filled up to the size of a mouse's.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(24)] public nint Extra;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput last);

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, [In] Input[] keys, int size);
}
