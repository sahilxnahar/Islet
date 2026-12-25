// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Modules.EyeBreaks;
using Islet.Modules.Usage;
using Islet.Shared;

namespace Islet.Modules.FocusGuard;

/// <summary>
/// The real one. Titles of windows are never read, nothing is written down, and no program is ever
/// closed: the only things done to a window are what its own minimise button and the taskbar do.
/// </summary>
internal sealed partial class WindowsGuardWorld : IGuardWorld
{
    private const uint RootOwner = 3;

    private readonly WindowsDesk _desk = new();

    internal WindowsGuardWorld()
    {
        _desk.Fronted += OnFronted;
        _desk.Woke += OnWoke;

        // A timer stands still while the computer sleeps, and a block does not.
        _desk.Absent += OnAbsent;
    }

    /// <summary>
    /// Windows answers this only on the desktop that is on the screen. The harness has one of its
    /// own that nobody sees, and answers it itself.
    /// </summary>
    internal Func<IntPtr> WindowInFront { get; init; } = static () => GetForegroundWindow();

    /// <summary>The same goes for this: there Windows always says that somebody is busy.</summary>
    internal Func<int> ShellState { get; init; } = WindowsWorld.ShellState;

    public event Action? Fronted;

    public event Action? Woke;

    public Moment Now
    {
        get
        {
            // Windows counts from the last press. Somebody who is dragging pressed a while ago.
            var now = _desk.Now;
            return IsDown(1) || IsDown(2) ? now with { Idle = TimeSpan.Zero } : now;
        }
    }

    public InFront? Front()
    {
        var window = WindowInFront();
        if (window == IntPtr.Zero) return null;
        if (_desk.Of(window, out var early) is not { } program)
        {
            // A Store app whose frame came before it did. Asked this way, it is looked at again in a second.
            if (early) _ = _desk.Front();
            return null;
        }

        _ = GetWindowThreadProcessId(window, out var process);
        return new InFront(window, program, process == (uint)Environment.ProcessId || Surfaces.IsIslet(program.Key));
    }

    public Hold Busy(InFront front)
    {
        if (IsAsking(front.Window)) return Hold.Asking;

        // Two to four: a full-screen program or presentation settings, a game, presentation mode.
        if (ShellState() is 2 or 3 or 4 || WindowsWorld.FullScreenInFront()) return Hold.FullScreen;
        return Calls.IsOn(front.Program.Key, KeyOf) ? Hold.Call : Hold.None;
    }

    /// <summary>
    /// Windows' own kind of question, or a window that does not answer while a smaller one in front
    /// of it does. A question a program draws inside its own window looks like the rest of it.
    /// </summary>
    internal static bool IsAsking(IntPtr window)
    {
        var root = GetAncestor(window, RootOwner);
        return ClassOf(window) == "#32770" || (root != IntPtr.Zero && !IsWindowEnabled(root)) || !IsWindowEnabled(window) ||
               (GetLastActivePopup(root) is var popup && popup != root && IsWindowVisible(popup) && ClassOf(popup) == "#32770");
    }

    public bool PutAway(IntPtr window, string key)
    {
        const int minimise = 6;
        if (!IsWindow(window) || _desk.Of(window, out _)?.Key != key) return true;

        // Windows takes the ones that belong to it along.
        var root = GetAncestor(window, RootOwner);
        return CanBeSmall(root) && (IsIconic(root) || ShowWindowAsync(root, minimise));
    }

    /// <summary>
    /// Whether it has the button. One that has not would end up as a stub above the taskbar, with
    /// nothing on the taskbar to bring it back by.
    /// </summary>
    internal static bool CanBeSmall(IntPtr window)
    {
        const int style = -16;
        const int extended = -20;
        const int minimiseBox = 0x00020000;
        const int toolWindow = 0x00000080;
        return (GetWindowLong(window, style) & minimiseBox) != 0 && (GetWindowLong(window, extended) & toolWindow) == 0;
    }

    public bool IsAway(IntPtr window)
    {
        var root = GetAncestor(window, RootOwner);
        return root == IntPtr.Zero || IsIconic(root) || !IsWindowVisible(root);
    }

    public void BringBack(IntPtr window)
    {
        const int restore = 9;
        var root = GetAncestor(window, RootOwner);

        // Only one that is still away. Somebody may have been quicker, by the taskbar.
        if (root == IntPtr.Zero || !IsIconic(root)) return;
        ShowWindowAsync(root, restore);
        SetForegroundWindow(root);
    }

    public void WakeAfter(TimeSpan? time) => _desk.WakeAfter(time);

    public void Dispose()
    {
        _desk.Fronted -= OnFronted;
        _desk.Woke -= OnWoke;
        _desk.Absent -= OnAbsent;
        _desk.Dispose();
    }

    private void OnFronted() => Fronted?.Invoke();

    private void OnWoke() => Woke?.Invoke();

    private void OnAbsent(Absence what, bool began, Moment at)
    {
        if (!began) Fronted?.Invoke();
    }

    private static bool IsDown(int button) => GetAsyncKeyState(button) < 0;

    private static string ClassOf(IntPtr window)
    {
        var name = new char[128];
        return new string(name, 0, GetClassName(window, name, name.Length));
    }

    internal static string? KeyOf(uint process)
    {
        const uint queryLimitedInformation = 0x1000;
        var handle = OpenProcess(queryLimitedInformation, false, process);
        if (handle == IntPtr.Zero) return null;

        try
        {
            var path = new char[1024];
            var length = path.Length;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? ProgramNames.KeyOf(new string(path, 0, length)) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr window, uint which);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetLastActivePopup(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowEnabled(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindowAsync(IntPtr window, int how);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int length);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] path, ref int length);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
