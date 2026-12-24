// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;

namespace Islet.Modules.Desk.Harness;

/// <summary>
/// corners        push a real pointer into real corners, with the actions recorded
/// corner-cost    what the corners cost while nobody is near one
/// tray           hide and bring back a window in another process, every ordinary way
/// tray-busy      the same with a program that has stopped answering
/// tray-killed    kill the process that hid a window, and get the window back
/// tray-cost      what one hidden window costs while it is hidden
/// tray-verdicts  what would be said about each window open now. Hides nothing
/// tray-store     hide and bring back a Store app, which this opens and closes itself
/// top            keep windows in other processes on top, and let them go
/// actions        show the desktop, task view and the notification centre, for real
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        switch (args.Length > 0 ? args[0] : "")
        {
            case "corners": return CornerTrial.Run();
            case "corner-cost": return CornerTrial.Cost();
            case "tray": return TrayTrial.Run();
            case "tray-busy": return TrayTrial.Busy();
            case "tray-killed": return TrayTrial.Killed();
            case "tray-cost": return TrayTrial.Cost();
            case "tray-verdicts": return TrayTrial.Verdicts();
            case "tray-store": return TrayTrial.Store();
            case "victim": return Victim.Run(args[1]);
            case "hide-and-wait": return TrayTrial.HideAndWait(args[1], args[2]);
            case "top": return TopTrial.Run();
            case "keep-and-wait": return TopTrial.KeepAndWait(args[1], args[2]);
            case "actions": return CornerTrial.Actions();
            default:
                Console.WriteLine("corners | corner-cost | actions | tray | tray-busy | tray-killed | tray-cost | tray-verdicts | tray-store | top");
                return 1;
        }
    }
}
