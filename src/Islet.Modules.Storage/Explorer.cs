// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace Islet.Modules.Storage;

/// <summary>Showing something in File Explorer, and copying where it is.</summary>
internal static class Explorer
{
    /// <summary>Opens the folder something is in, with it selected. Null when that worked.</summary>
    internal static Task<string?> Show(string path)
    {
        // Not on the UI thread: a drive that has gone to sleep takes seconds to answer.
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => done.SetResult(Selected(path))) { Name = "Storage: show", IsBackground = true }; // Not translated
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static string? Selected(string path)
    {
        if (Disk.AttributesOf(path) is null) return Tr("It is no longer there.");
        if (NativeMethods.SHParseDisplayName(path, IntPtr.Zero, out var item, 0, out _) != 0) return CouldNot();
        try { return NativeMethods.SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) == 0 ? null : CouldNot(); }
        finally { Marshal.FreeCoTaskMem(item); }
    }

    /// <summary>Opens a folder itself. Null when that worked.</summary>
    internal static string? Open(string folder)
    {
        if (!Disk.IsFolder(folder)) return Tr("It is no longer there.");
        try
        {
            // The slash at the end matters: without it, a folder called "Game" beside a "Game.exe"
            // would start the program.
            using var _ = Process.Start(new ProcessStartInfo(folder.TrimEnd('\\') + "\\") { UseShellExecute = true, Verb = "explore" });
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            return CouldNot();
        }
    }

    private static string CouldNot() => Tr("File Explorer could not open it. It may be too long a path for it.");

    /// <summary>False when another program had hold of the clipboard.</summary>
    internal static bool Copy(string path)
    {
        try
        {
            Clipboard.SetText(path);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }
}
