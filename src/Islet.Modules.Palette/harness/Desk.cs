// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette;

namespace Islet.Modules.Palette.Harness;

/// <summary>
/// Opening the real palette on a desktop somebody may be using.
///
/// The palette runs whatever is selected when Enter arrives, so a person typing in
/// another window while a harness flashes it up is a person about to run a command
/// they never saw. Every real key and mouse message is dropped before WPF sees it,
/// and nothing opens until the machine has been quiet for a moment. The harness
/// itself never synthesises input: it posts the message Windows posts for a hot key
/// and raises WPF's own key events inside this process.
/// </summary>
internal static partial class Desk
{
    private const int KeyFirst = 0x0100, KeyLast = 0x0109;
    private const int MouseFirst = 0x0200, MouseLast = 0x020E;
    private const int HotKeyMessage = 0x0312;

    public static void IgnoreRealInput() =>
        ComponentDispatcher.ThreadFilterMessage += (ref MSG message, ref bool handled) =>
        {
            if (message.message is >= KeyFirst and <= KeyLast or >= MouseFirst and <= MouseLast)
                handled = true;
        };

    /// <summary>Waits until nobody has touched the machine for a second and a half.</summary>
    public static async Task WaitForQuiet()
    {
        for (var i = 0; i < 240; i++)
        {
            var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            if (!GetLastInputInfo(ref info) || unchecked((uint)Environment.TickCount - info.Time) > 1500) return;
            await Task.Delay(250);
        }
    }

    /// <summary>
    /// Delivers WM_HOTKEY to the service's own window, which is what Windows does
    /// when the combination is pressed. Everything after the keyboard driver is real.
    /// </summary>
    public static void PressShortcut()
    {
        var target = IntPtr.Zero;
        while ((target = FindWindowExW(new IntPtr(-3), target, "STATIC", "Islet hot keys")) != IntPtr.Zero)
        {
            GetWindowThreadProcessId(target, out var process);
            if (process != Environment.ProcessId) continue;

            for (var id = 1; id <= 8; id++) PostMessageW(target, HotKeyMessage, id, IntPtr.Zero);
            return;
        }

        throw new InvalidOperationException("The hot key service has no window.");
    }

    public static PaletteWindow? Window =>
        Application.Current.Windows.OfType<PaletteWindow>().FirstOrDefault();

    /// <summary>Returns once the window is up, opaque and has been through a render pass.</summary>
    public static async Task<PaletteWindow> UntilOpen()
    {
        for (var began = Environment.TickCount64; Environment.TickCount64 - began < 15000;)
        {
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            if (Window is { IsVisible: true, Opacity: 1 } window) return window;
        }

        throw new TimeoutException("The palette never opened. " + Log.FilePath);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size;
        public uint Time;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string title);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out int process);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
