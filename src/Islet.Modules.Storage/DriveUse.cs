// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Storage;

/// <summary>What Windows says about a drive, beside what was found on it.</summary>
/// <param name="Table">NTFS' own table of files, which takes space and is in no folder.</param>
internal readonly record struct DriveUse(long Size, long Used, long Table)
{
    internal static DriveUse? Of(string drive)
    {
        try
        {
            var info = new DriveInfo(drive);
            return new DriveUse(info.TotalSize, info.TotalSize - info.TotalFreeSpace, Disk.TableOfFiles(drive));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>What nobody has accounted for. Less than nothing when more was found than Windows says is used.</summary>
    internal long Missing(long found) => Used - Table - found;
}
