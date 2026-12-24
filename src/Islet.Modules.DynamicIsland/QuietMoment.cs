// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Whether this is a moment to say nothing: Do Not Disturb is on, a program has the
/// whole screen, or the machine is locked.
///
/// Three questions, because no single one answers it. Measured on build 26300:
/// <c>SHQueryUserNotificationState</c> knows about full screen and the lock screen and
/// went on saying "accepts notifications" with Do Not Disturb switched on, while
/// <c>NotificationMode</c> knows about Do Not Disturb and nothing else.
///
/// Asked through the raw interfaces rather than the WinRT projection. The projection
/// is 24 MB, and a calendar file being counted down to has no other need of it.
/// </summary>
internal static partial class QuietMoment
{
    /// <summary>
    /// Shell windows that are the size of the screen and are not programs: the
    /// desktop itself, and Task View.
    /// </summary>
    private static readonly string[] Shell =
    [
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame",
        "ForegroundStaging",
        "Windows.UI.Core.CoreWindow",
    ];

    internal static bool IsNow() =>
        SaysBusy(ShellState()) || FullScreenInFront() || DoNotDisturbIsOn();

    /// <summary>
    /// Everything except "accepts notifications" and the two that are not about now:
    /// quiet time is the hour after Windows is first installed, and "app" is a Store
    /// app merely being open. Zero is Windows not answering, which is not a yes.
    /// </summary>
    internal static bool SaysBusy(int state) => state is
        1 or // Nobody is there: locked, or a screen saver.
        2 or // A full-screen program, or presentation settings.
        3 or // Direct3D exclusive full screen.
        4;   // Presentation mode.

    /// <summary>
    /// A maximised window with a title bar is not full screen, even where the taskbar
    /// hides itself and the window reaches every edge.
    /// </summary>
    internal static bool IsFullScreen(ScreenRect window, ScreenRect screen, uint style, string className)
    {
        const uint maximised = 0x01000000;
        const uint caption = 0x00C00000;

        if (Array.IndexOf(Shell, className) >= 0) return false;
        if ((style & maximised) != 0 && (style & caption) == caption) return false;

        return window.Left <= screen.Left && window.Top <= screen.Top &&
               window.Right >= screen.Right && window.Bottom >= screen.Bottom;
    }

    private static int ShellState() =>
        SHQueryUserNotificationState(out var state) == 0 ? state : 0;

    private static bool FullScreenInFront()
    {
        const uint nearest = 2;
        const int style = -16;

        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || !GetWindowRect(window, out var r)) return false;

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(window, nearest), ref info)) return false;

        var name = new char[256];
        var length = GetClassName(window, name, name.Length);

        return IsFullScreen(
            new ScreenRect(r.Left, r.Top, r.Right, r.Bottom),
            new ScreenRect(info.Screen.Left, info.Screen.Top, info.Screen.Right, info.Screen.Bottom),
            (uint)GetWindowLong(window, style),
            new string(name, 0, Math.Max(0, length)));
    }

    /// <summary>
    /// The documented answer where Windows has it, which is Windows 11 22H2 and on, and
    /// the shell's own setting before that. The documented one is preferred because it
    /// is what is in force, including when Windows switched it on by itself for a game
    /// or a schedule; the older one is only what the person last chose.
    /// </summary>
    internal static bool DoNotDisturbIsOn() => (ModeInForce() ?? ModeChosen()) is { } on && on;

    internal static bool? ModeInForce()
    {
        const string manager = "Windows.UI.Notifications.ToastNotificationManager";

        if (WindowsCreateString(manager, manager.Length, out var name) != 0) return null;

        IntPtr factory = IntPtr.Zero, user = IntPtr.Zero, modes = IntPtr.Zero;
        try
        {
            var statics = new Guid("d6f5f569-d40d-407c-8989-88cab42cfd14");
            if (RoGetActivationFactory(name, ref statics, out factory) != 0) return null;

            // Slot 6 is the first method after IInspectable's six, on both of these.
            if (Method<GetPointer>(factory, 6)(factory, out user) != 0 || user == IntPtr.Zero) return null;

            var forUser3 = new Guid("3efcb176-6cc1-56dc-973b-251f7aacb1c5");
            if (Marshal.QueryInterface(user, in forUser3, out modes) != 0) return null;

            return Method<GetInt>(modes, 6)(modes, out var mode) == 0 ? mode != 0 : null;
        }
        finally
        {
            if (modes != IntPtr.Zero) _ = Marshal.Release(modes);
            if (user != IntPtr.Zero) _ = Marshal.Release(user);
            if (factory != IntPtr.Zero) _ = Marshal.Release(factory);
            _ = WindowsDeleteString(name);
        }
    }

    internal static bool? ModeChosen()
    {
        object? settings = null;
        try
        {
            settings = new QuietHoursSettings();
            var profile = ((IQuietHoursSettings)settings).GetUserSelectedProfile();
            return string.IsNullOrEmpty(profile)
                ? null
                : profile != "Microsoft.QuietHoursProfile.Unrestricted";
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or
                                       UnauthorizedAccessException or NotImplementedException)
        {
            return null;
        }
        finally
        {
            if (settings is not null) _ = Marshal.ReleaseComObject(settings);
        }
    }

    private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(
            Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetPointer(IntPtr self, out IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt(IntPtr self, out int value);

    /// <summary>The same undocumented object Islet.Core's DoNotDisturb writes to. Read only, here.</summary>
    [ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IQuietHoursSettings
    {
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetUserSelectedProfile();
    }

    [ComImport, Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf")]
    private class QuietHoursSettings;

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Edges Screen;
        public Edges Work;
        public uint Flags;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Edges rect);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr window, [Out] char[] name, int length);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string text, int length, out IntPtr result);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(IntPtr text);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr factory);
}
