// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Islet.Core;

/// <summary>
/// The handful of settings people dig through Windows to reach, in one place.
///
/// Everything here is per-user and needs no administrator. Nothing writes to
/// HKLM, and nothing touches a policy key — a utility that edits policy is a
/// utility that leaves a mess behind when it is uninstalled.
/// </summary>
public static partial class QuickActions
{
    private const string PersonalizeKey =
        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private const string AdvancedKey =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    // ---- light and dark ----

    /// <summary>True when apps are set to the dark theme.</summary>
    public static bool IsDarkMode()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    /// <summary>
    /// Switches apps and the shell between light and dark.
    ///
    /// Explorer picks the change up on its own through its registry watch, so
    /// there is no need to restart it — which some tools do, and which closes
    /// every open File Explorer window.
    ///
    /// Then tells every window, which writing the setting does not do. Most programs
    /// change when they are told and never look for themselves, so without it the ones
    /// already open would stay as they were. Off this thread, because each window gets
    /// to answer.
    /// </summary>
    public static bool SetDarkMode(bool dark)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(PersonalizeKey, writable: true);
            if (key is null) return false;

            key.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            Log.Write($"Appearance set to {(dark ? "dark" : "light")}");

            Task.Run(static () => SendMessageTimeout(
                Everybody, WmSettingChange, IntPtr.Zero, "ImmersiveColorSet", SmtoAbortIfHung, 200, out _));
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write("Appearance change refused: " + ex.Message);
            return false;
        }
    }

    // ---- desktop icons ----

    /// <summary>
    /// Shows or hides the desktop icons by sending the same command the desktop's
    /// own right-click menu sends. The registry value Explorer keeps for this is
    /// only read at startup, so writing it does nothing until the next sign-in.
    /// </summary>
    public static bool ToggleDesktopIcons()
    {
        var desktop = FindDesktopListView();
        if (desktop == IntPtr.Zero)
        {
            Log.Write("Desktop icons: could not find the desktop window");
            return false;
        }

        const int WmCommand = 0x0111;
        const int ToggleDesktopIconsCommand = 0x7402;

        _ = SendMessage(desktop, WmCommand, ToggleDesktopIconsCommand, IntPtr.Zero);
        return true;
    }

    public static bool DesktopIconsVisible()
    {
        var view = FindDesktopIconsWindow();
        return view != IntPtr.Zero && IsWindowVisible(view);
    }

    /// <summary>
    /// The desktop lives under Progman, except when a wallpaper slideshow or a
    /// second monitor has pushed it into a WorkerW window instead. Both have to
    /// be checked, which is why this is longer than it looks like it should be.
    /// </summary>
    private static IntPtr FindDesktopListView()
    {
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            return progman;

        var worker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
        {
            if (FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return worker;
        }

        return progman;
    }

    private static IntPtr FindDesktopIconsWindow()
    {
        var parent = FindDesktopListView();
        if (parent == IntPtr.Zero) return IntPtr.Zero;

        var view = FindWindowEx(parent, IntPtr.Zero, "SHELLDLL_DefView", null);
        return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }

    // ---- hidden files and file extensions ----

    public static bool HiddenFilesShown() => AdvancedFlag("Hidden") == 1;

    public static bool FileExtensionsShown() => AdvancedFlag("HideFileExt") == 0;

    public static bool SetHiddenFilesShown(bool shown) =>
        SetAdvancedFlag("Hidden", shown ? 1 : 2);

    public static bool SetFileExtensionsShown(bool shown) =>
        SetAdvancedFlag("HideFileExt", shown ? 0 : 1);

    private static int AdvancedFlag(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(AdvancedKey);
        return key?.GetValue(name) is int value ? value : -1;
    }

    private static bool SetAdvancedFlag(string name, int value)
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(AdvancedKey, writable: true))
            {
                if (key is null) return false;
                key.SetValue(name, value, RegistryValueKind.DWord);
            }

            // Explorer does not watch these, so it has to be told. This is the
            // documented nudge and does not restart anything.
            const int ShcneAssocchanged = 0x08000000;
            const int ShcnfIdlist = 0x0;
            SHChangeNotify(ShcneAssocchanged, ShcnfIdlist, IntPtr.Zero, IntPtr.Zero);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write($"Explorer setting '{name}' refused: " + ex.Message);
            return false;
        }
    }

    // ---- recycle bin ----

    /// <summary>Bytes currently in the Recycle Bin, across every drive.</summary>
    public static ulong RecycleBinSize()
    {
        var info = new ShQueryRbInfo { cbSize = Marshal.SizeOf<ShQueryRbInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (ulong)info.i64Size : 0;
    }

    /// <summary>
    /// Empties the Recycle Bin. Deliberately WITHOUT the no-confirmation flag:
    /// this permanently destroys files, so Windows' own "are you sure" dialog is
    /// the right gate, and it is the one people already recognise.
    /// </summary>
    public static bool EmptyRecycleBin()
    {
        const int SherbNoprogressui = 0x00000002;
        var result = SHEmptyRecycleBin(IntPtr.Zero, null, SherbNoprogressui);

        // 0 is done; -2147418113 (E_UNEXPECTED) is what an already-empty bin
        // returns on some builds, which is not a failure worth reporting.
        return result is 0 or unchecked((int)0x8000FFFF);
    }

    // ---- the taskbar ----

    public static bool TaskbarAutoHides()
    {
        var data = new AppBarData { cbSize = Marshal.SizeOf<AppBarData>() };
        const uint AbmGetstate = 0x00000004;
        const int AbsAutohide = 0x01;

        return (SHAppBarMessage(AbmGetstate, ref data).ToInt32() & AbsAutohide) != 0;
    }

    public static void SetTaskbarAutoHide(bool autoHide)
    {
        const uint AbmSetstate = 0x0000000A;
        const int AbsAutohide = 0x01;
        const int AbsAlwaysontop = 0x02;

        var data = new AppBarData
        {
            cbSize = Marshal.SizeOf<AppBarData>(),
            lParam = autoHide ? AbsAutohide : AbsAlwaysontop,
        };

        _ = SHAppBarMessage(AbmSetstate, ref data);
        Log.Write($"Taskbar auto-hide {(autoHide ? "on" : "off")}");
    }

    // ---- one-shot actions ----

    public static void LockScreen() => LockWorkStation();

    /// <summary>
    /// Asks Windows to sleep. Not hibernate: on a laptop with fast startup the
    /// difference is mostly invisible, and hibernate strands anything that was
    /// holding a network connection.
    /// </summary>
    public static void Sleep() => SetSuspendState(hibernate: false, force: false, wakeupEventsDisabled: false);

    public static void OpenSettingsPage(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Write($"Could not open {uri}: {ex.Message}");
        }
    }

    // ---- interop ----

    private static readonly IntPtr Everybody = 0xFFFF;
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr SendMessageTimeout(
        IntPtr window, uint message, IntPtr wParam, string lParam, uint flags, uint timeoutMs, out IntPtr result);

    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public int uEdge;
        public int left;
        public int top;
        public int right;
        public int bottom;
        public int lParam;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, int dwFlags);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref AppBarData pData);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? windowName);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockWorkStation();

    [LibraryImport("powrprof.dll", EntryPoint = "SetSuspendState")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetSuspendState(
        [MarshalAs(UnmanagedType.Bool)] bool hibernate,
        [MarshalAs(UnmanagedType.Bool)] bool force,
        [MarshalAs(UnmanagedType.Bool)] bool wakeupEventsDisabled);
}
