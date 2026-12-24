// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// The things a corner can do. Asked of the shell rather than typed at it: sending Win+D
/// while somebody is holding Ctrl for a corner that wants Ctrl makes a new virtual desktop.
/// </summary>
internal static class DeskActions
{
    private const uint ScMonitorPower = 0xF170;
    private const int MonitorOff = 2;

    internal static string Describe(CornerAction action) => action switch
    {
        CornerAction.ShowDesktop => "Show the desktop",
        CornerAction.TaskView => "Task view",
        CornerAction.Lock => "Lock",
        CornerAction.DisplayOff => "Turn the display off",
        CornerAction.NotificationCentre => "Open the notification centre",
        _ => "Nothing",
    };

    internal static void Run(CornerAction action)
    {
        switch (action)
        {
            case CornerAction.ShowDesktop: Shell("ToggleDesktop"); break;
            case CornerAction.TaskView: Shell("WindowSwitcher"); break;
            case CornerAction.Lock: QuickActions.LockScreen(); break;
            case CornerAction.DisplayOff: TurnDisplayOff(); break;
            case CornerAction.NotificationCentre: OffThread(() => Open("ms-actioncenter:")); break;
            default: break;
        }
    }

    /// <summary>
    /// The shell's own scripting object. It lives in Explorer, so a call can take as long
    /// as Explorer does, and that is not time to take from the thread every window shares.
    /// </summary>
    private static void Shell(string method) => OffThread(() =>
    {
        object? shell = null;
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return;
            shell = Activator.CreateInstance(type);
            type.InvokeMember(method, BindingFlags.InvokeMethod, null, shell, null, System.Globalization.CultureInfo.InvariantCulture);
        }
        finally
        {
            if (shell is not null) _ = Marshal.ReleaseComObject(shell);
        }
    });

    private static void Open(string uri) =>
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();

    private static void OffThread(Action work)
    {
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                Log.Write($"desk: the shell refused ({ex.GetType().Name}: {ex.Message})");
            }
        })
        {
            IsBackground = true,
            Name = "Islet desk action",
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>
    /// Sent to a window of our own, whose default handling of it is to switch the display
    /// off. The usual advice is to broadcast it to every window on the machine, which asks
    /// them all and waits for each.
    /// </summary>
    private static void TurnDisplayOff()
    {
        using var window = new BareWindow(0, NativeMethods.WsPopup, 0, 0, 0, 0, (_, _, _) => null);
        _ = NativeMethods.DefWindowProc(window.Handle, NativeMethods.WmSysCommand, (IntPtr)ScMonitorPower, MonitorOff);
    }
}
