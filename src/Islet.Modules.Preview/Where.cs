// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Preview;

/// <summary>Where the keyboard is, when it is in a list of files.</summary>
/// <param name="Top">The File Explorer window, or the desktop.</param>
/// <param name="View">The part of it that holds the files. Each tab has its own.</param>
internal readonly record struct FileList(IntPtr Top, IntPtr View)
{
    internal bool IsKnown => View != IntPtr.Zero;
}

/// <summary>
/// Tells the list of files from every other place in File Explorer that takes keys.
///
/// It is told by what has the keyboard, not by what does not. While a file is being renamed that
/// is an "Edit", and in the address and search boxes it is a "InputSiteWindowClass": tried on
/// Windows 11. Anything unknown is therefore not a list, and gets its space.
/// </summary>
internal static partial class Where
{
    /// <summary>Quick: four questions Windows answers from memory, with no message to any window.</summary>
    internal static FileList Now()
    {
        var top = GetForegroundWindow();
        return top != IntPtr.Zero && IsExplorer(top) ? In(top) : default;
    }

    /// <summary>The list that has the keyboard in this window, or none.</summary>
    internal static FileList In(IntPtr top)
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(GetWindowThreadProcessId(top, out _), ref info)) return default;

        // A blinking cursor, an open menu or a drag: something else is going on.
        const int CaretBlinking = 1, InMoveSize = 2, InMenu = 4, SystemMenu = 8, Popup = 16;
        if ((info.Flags & (CaretBlinking | InMoveSize | InMenu | SystemMenu | Popup)) != 0 || info.Caret != IntPtr.Zero) return default;

        // The desktop, and folders on an older Windows, use the second.
        if (info.Focus == IntPtr.Zero || !(Is(info.Focus, "DirectUIHWND") || Is(info.Focus, "SysListView32"))) return default;

        var view = GetParent(info.Focus);
        return view != IntPtr.Zero && Is(view, "SHELLDLL_DefView") ? new FileList(top, view) : default;
    }

    /// <summary>
    /// A folder window or the desktop. Not the boxes programs open and save files with: they
    /// hold the same list, and Space there belongs to whatever program it is.
    /// </summary>
    internal static bool IsExplorer(IntPtr window) => Is(window, "CabinetWClass") || IsDesktop(window);

    // Not translated: what Windows calls its own windows.
    internal static bool IsDesktop(IntPtr window) => Is(window, "Progman") || Is(window, "WorkerW");

    /// <summary>On the stack, because this runs for a key somebody is waiting on.</summary>
    private static bool Is(IntPtr window, ReadOnlySpan<char> wanted)
    {
        Span<char> name = stackalloc char[64];
        var length = GetClassName(window, ref MemoryMarshal.GetReference(name), name.Length);
        return length == wanted.Length && name[..length].SequenceEqual(wanted);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetParent(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, ref char name, int length);
}
