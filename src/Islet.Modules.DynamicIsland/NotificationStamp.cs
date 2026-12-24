// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// When Windows last wrote to its notification database: the cheap question that
/// saves asking the dear one.
///
/// Reading the notification centre costs about 90 ms of processor time. This costs a
/// tenth of one, and tells whether there can be anything new to read. The file is
/// opened for its attributes only, a handle that cannot read a byte of what is inside.
///
/// It has to be asked for. A FileSystemWatcher on the same folder hears nothing,
/// because Windows holds the file open and does not write its directory entry back.
/// </summary>
internal static partial class NotificationStamp
{
    private static readonly string Database = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Microsoft\Windows\Notifications\wpndatabase.db-wal");

    /// <summary>
    /// Null where the file is not to be found, which is a Windows that has moved it.
    /// The watcher then looks for itself, less often.
    /// </summary>
    internal static DateTime? Read()
    {
        const uint attributesOnly = 0x80;
        const uint shareAll = 7;
        const uint existing = 3;

        using var file = CreateFile(Database, attributesOnly, shareAll, IntPtr.Zero, existing, 0, IntPtr.Zero);
        if (file.IsInvalid) return null;

        try
        {
            return File.GetLastWriteTimeUtc(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}
