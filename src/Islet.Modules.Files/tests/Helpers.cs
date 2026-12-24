// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;

namespace Islet.Modules.Files.Tests;

/// <summary>This program started again as somebody else: a program with a file open, or one renaming files.</summary>
internal static partial class Helpers
{
    internal static Process Start(params string[] args)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true,
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start)!;
    }

    internal static int Run(string[] args)
    {
        switch (args[0])
        {
            case "--rename-slowly":
            {
                var items = RenameList.Collect([args[1]], false, []).Items;
                var plan = RenamePlan.Build(items, new RenameRules { Find = "f", Replace = "g" });
                Console.WriteLine("ready");
                new RenameRunner(new RenameJournal(args[2]), (from, to) => { Thread.Sleep(10); return Disk.Move(from, to); }).Run(plan);
                return 0;
            }

            // Holds a file open until its input closes, which happens by itself if the checks die.
            case "--hold":
            {
                using var file = new FileStream(args[1], FileMode.Open, FileAccess.Read, FileShare.Read);
                Console.WriteLine("ready");
                Console.In.ReadLine();
                return 0;
            }

            case "--sit-in":
                Directory.SetCurrentDirectory(args[1]);
                Console.WriteLine("ready");
                Console.In.ReadLine();
                return 0;

            // The same with a window, far off every screen, that closes when asked, or with
            // "stubborn" says no the way a program with unsaved work does.
            case "--window":
            {
                using var file = new FileStream(args[1], FileMode.Open, FileAccess.Read, FileShare.Read);
                var window = new Window
                {
                    Title = "Islet checks", Left = -20000, Top = 0, Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false,
                };
                if (args.Contains("stubborn")) window.Closing += (_, e) => { e.Cancel = true; Console.WriteLine("asked"); };
                if (args.Contains("busy")) window.SourceInitialized += (_, _) => window.Loaded += (_, _) => Native.EnableWindow(new WindowInteropHelper(window).Handle, false);
                window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(() => Console.WriteLine("ready"));
                ThreadPool.QueueUserWorkItem(_ => { Console.In.ReadLine(); Environment.Exit(0); });
                new Application().Run(window);
                return 0;
            }

            default: return 2;
        }
    }

    private static partial class Native
    {
        [System.Runtime.InteropServices.LibraryImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        internal static partial bool EnableWindow(IntPtr window, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool enable);
    }
}
