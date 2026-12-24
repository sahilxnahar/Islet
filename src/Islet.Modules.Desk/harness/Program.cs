// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;

namespace Islet.Modules.Desk.Harness;

/// <summary>
/// corners        push a real pointer into real corners, with the actions recorded
/// corner-cost    what the corners cost while nobody is near one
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
            case "actions": return CornerTrial.Actions();
            default:
                Console.WriteLine("corners | corner-cost | actions");
                return 1;
        }
    }
}
