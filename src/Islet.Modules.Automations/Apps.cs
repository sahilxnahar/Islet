// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Automations;

/// <summary>
/// Which programs have a window, and which is in front. From the window to its program's file
/// name, and never to what is written in its title.
/// </summary>
internal sealed partial class Apps
{
    private const string FrameHost = "applicationframehost.exe";

    /// <summary>Parts of Windows that come and go over everything without being something anybody opened.</summary>
    private static readonly HashSet<string> PartsOfWindows = new(StringComparer.Ordinal)
    {
        FrameHost, "lockapp.exe", "logonui.exe", "searchapp.exe", "searchhost.exe", "shellexperiencehost.exe",
        "shellhost.exe", "startmenuexperiencehost.exe", "textinputhost.exe",
    };

    /// <summary>
    /// Whose window each Store app's frame is. The app's own window is taken out of the frame
    /// while it is minimised, and then only this still knows.
    /// </summary>
    private readonly Dictionary<IntPtr, string> _frames = [];

    /// <summary>The file name alone, in small letters, from a path or a name. Null when it is neither.</summary>
    internal static string? KeyOf(string? text)
    {
        var name = (text ?? "").Trim().Trim('"');
        name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..].Trim();
        return name.Length is 0 or > 200 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? null : name.ToLowerInvariant();
    }

    /// <summary>What the program calls itself, or its file name. Reads the program's file.</summary>
    internal static string NameOf(string path)
    {
        var key = KeyOf(path) ?? "";
        string? name = null;
        try
        {
            // Another computer may take seconds to answer, and somebody is waiting for a list.
            if (!path.StartsWith(@"\\", StringComparison.Ordinal)) name = DescribedName.FromDescription(FileVersionInfo.GetVersionInfo(path).FileDescription);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Its file name will do.
        }

        name = Rule.Line(name, Rule.LongestName);
        if (name.Length > 0) return name;
        name = Path.GetFileNameWithoutExtension(key);
        return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : key;
    }

    /// <summary>One window for each program that would have a button on the taskbar, the front one first.</summary>
    internal List<OpenApp> Open() => [.. Windows().Select(w => new OpenApp(w.Key, w.Window)).DistinctBy(a => a.Key)];

    /// <summary>The same, with where each program is and what it calls itself. Slower, for a list somebody opens.</summary>
    internal List<(string Key, string Name)> OpenByName() =>
        [.. Windows().DistinctBy(w => w.Key).Select(w => (w.Key, NameOf(w.Path))).OrderBy(a => a.Item2, StringComparer.CurrentCultureIgnoreCase)];

    private List<(IntPtr Window, string Key, string Path)> Windows()
    {
        // In a field of the callback's own, because nothing may be thrown through Windows.
        var windows = new List<IntPtr>();
        EnumWindows((window, _) =>
        {
            windows.Add(window);
            return true;
        }, IntPtr.Zero);

        var found = new List<(IntPtr, string, string)>();
        foreach (var window in windows)
        {
            if (!IsOnTheTaskbar(window)) continue;
            var path = ProgramOf(window);
            if (KeyOf(path) is { } key && !PartsOfWindows.Contains(key)) found.Add((window, key, path));
        }

        foreach (var frame in _frames.Keys.Where(f => !IsWindow(f)).ToArray()) _frames.Remove(frame);
        return found;
    }

    internal OpenApp? Front()
    {
        var window = GetForegroundWindow();

        // Nothing at all, for a moment, while one window gives way to the next.
        if (window == IntPtr.Zero) return null;
        if (IsDesktop(window)) return new OpenApp("", window);

        var key = KeyOf(ProgramOf(window));
        return key is null || PartsOfWindows.Contains(key) || ClassOf(window) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            ? null
            : new OpenApp(key, window);
    }

    internal bool Belongs(IntPtr window, string key) => IsWindow(window) && KeyOf(ProgramOf(window)) == key;

    /// <summary>The window somebody is working in. See <see cref="IPc.WindowInFront"/>.</summary>
    internal IntPtr InFront(bool beneathIslet)
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return window;

        _ = GetWindowThreadProcessId(window, out var owner);
        if (owner != Environment.ProcessId) return IsDesktop(window) || !IsOnTheTaskbar(window) ? IntPtr.Zero : window;
        if (!beneathIslet) return IntPtr.Zero;

        const uint next = 2;
        while ((window = GetWindow(window, next)) != IntPtr.Zero)
        {
            _ = GetWindowThreadProcessId(window, out owner);
            if (owner != Environment.ProcessId && IsOnTheTaskbar(window) && !IsIconic(window) &&
                KeyOf(ProgramOf(window)) is { } key && !PartsOfWindows.Contains(key)) return window;
        }

        return IntPtr.Zero;
    }

    /// <summary>Whether a program is running, with a window or without.</summary>
    internal static bool IsRunning(string key)
    {
        if (!key.EndsWith(".exe", StringComparison.Ordinal)) return false;
        var found = Process.GetProcessesByName(key[..^4]);
        foreach (var process in found) process.Dispose();
        return found.Length > 0;
    }

    /// <summary>
    /// The rule the taskbar goes by. A window on another desktop is cloaked and still open, and so
    /// is a Store app that was closed and kept ready, which has a frame with nothing in it.
    /// </summary>
    private static bool IsOnTheTaskbar(IntPtr window)
    {
        const int exStyle = -20, toolWindow = 0x80, appWindow = 0x40000, noActivate = 0x08000000;
        const uint owner = 4;

        if (!IsWindowVisible(window) || IsDesktop(window)) return false;
        var style = GetWindowLong(window, exStyle);
        if ((style & appWindow) != 0) return true;
        return (style & (toolWindow | noActivate)) == 0 && GetWindow(window, owner) == IntPtr.Zero;
    }

    private static bool IsDesktop(IntPtr window) => ClassOf(window) is "Progman" or "WorkerW";

    /// <summary>The whole path of the program a window belongs to, or nothing.</summary>
    private string ProgramOf(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out var process);
        var path = PathOf(process);
        if (KeyOf(path) != FrameHost) return path;

        // One program of Windows' own holds the windows of the older Store apps. The app is the
        // window inside.
        for (var inside = FindWindowEx(window, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
             inside != IntPtr.Zero;
             inside = FindWindowEx(window, inside, "Windows.UI.Core.CoreWindow", null))
        {
            _ = GetWindowThreadProcessId(inside, out var app);
            if (app != process) return _frames[window] = PathOf(app);
        }

        return IsIconic(window) && _frames.TryGetValue(window, out var known) ? known : path;
    }

    private static string PathOf(uint process)
    {
        const uint queryLimitedInformation = 0x1000;
        var handle = OpenProcess(queryLimitedInformation, false, process);
        if (handle == IntPtr.Zero) return "";

        try
        {
            var path = new char[1024];
            var length = path.Length;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? new string(path, 0, length) : "";
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>The kind of window, a fixed word chosen by the programmer. Its title is never read.</summary>
    private static string ClassOf(IntPtr window)
    {
        var name = new char[128];
        return new string(name, 0, GetClassName(window, name, name.Length));
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr context);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows([MarshalAs(UnmanagedType.FunctionPtr)] EnumWindowsProc callback, IntPtr context);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindow(IntPtr window, uint which);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int length);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowEx(IntPtr parent, IntPtr after, string windowClass, string? title);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] path, ref int length);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
