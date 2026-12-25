// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Storage;

/// <summary>One line of a folder's listing. Everything here comes with the listing: no file is opened for it.</summary>
/// <param name="Length">How long the file is.</param>
/// <param name="Taken">How much of the disk it takes up, which is less for a compressed one and may be nothing.</param>
/// <param name="Touched">The latest of made, changed and opened, as Windows writes a time.</param>
internal readonly ref struct Entry(ReadOnlySpan<char> name, uint attributes, uint tag, long length, long taken, long touched, ulong low, ulong high)
{
    internal ReadOnlySpan<char> Name { get; } = name;
    internal uint Attributes { get; } = attributes;
    internal uint Tag { get; } = tag;
    internal long Length { get; } = length;
    internal long Taken { get; } = taken;
    internal long Touched { get; } = touched;
    internal ulong Low { get; } = low;
    internal ulong High { get; } = high;

    internal bool IsFolder => (Attributes & 0x10) != 0;

    /// <summary>A symbolic link, a junction, or another drive mounted in a folder: a name for some other place.</summary>
    internal bool IsLink => (Attributes & Disk.Reparse) != 0 && Disk.IsLinkTag(Tag);

    /// <summary>
    /// The contents are somewhere else, and reading them would bring them here. For a folder it
    /// is the list of what is in it that is somewhere else.
    /// </summary>
    internal bool IsOnlineOnly => IsFolder ? (Attributes & Disk.RecallOnOpen) != 0 : Disk.IsOnlineOnly(Attributes);
}

/// <summary>Asking about files and folders by exactly the name they have, and without opening a file.</summary>
internal static class Disk
{
    internal const uint Reparse = 0x400;
    internal const uint RecallOnOpen = 0x00040000;
    private const uint RecallOnDataAccess = 0x00400000;
    private const uint Offline = 0x00001000;

    /// <summary>OneDrive and the others that work through Windows: 0x9000001A to 0x9000F01A.</summary>
    internal static bool IsCloudTag(uint tag) => (tag & 0xFFFF0FFF) == 0x9000001A;

    /// <summary>The bit that Windows sets on every tag that means "this name stands for another place".</summary>
    internal static bool IsLinkTag(uint tag) => (tag & 0x20000000) != 0;

    internal static bool IsOnlineOnly(uint attributes) => (attributes & (RecallOnOpen | RecallOnDataAccess | Offline)) != 0;

    /// <summary>
    /// .NET and Windows both tidy a path before using it, and stop at 260 letters. The prefix
    /// switches both off.
    /// </summary>
    internal static string Exact(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..]
        : @"\\?\" + path;

    /// <summary>
    /// Opens a folder to list it. A link is opened itself and not what it points to, so that one
    /// put there after the listing was read leads nowhere.
    /// </summary>
    internal static SafeFileHandle OpenFolder(string path) => NativeMethods.CreateFile(Exact(path),
        NativeMethods.FileListDirectory, NativeMethods.ShareAll, IntPtr.Zero, NativeMethods.OpenExisting,
        NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenReparsePoint | NativeMethods.FlagOpenNoRecall, IntPtr.Zero);

    internal delegate void EachEntry(in Entry entry);

    /// <summary>
    /// Reads the listing of an open folder. Returns zero, or Windows' error number when it ended
    /// before the end.
    /// </summary>
    internal static unsafe int List(SafeFileHandle folder, byte[] buffer, EachEntry each)
    {
        // The first carries each file's number. FAT and some network drives only know the second.
        var what = NativeMethods.FileIdExtdDirectoryInfo;
        fixed (byte* start = buffer)
        {
            var first = true;
            while (true)
            {
                if (!NativeMethods.GetFileInformationByHandleEx(folder, what, (IntPtr)start, buffer.Length))
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error == NativeMethods.ErrorNoMoreFiles) return 0;
                    if (!first || error is not (NativeMethods.ErrorInvalidParameter or NativeMethods.ErrorNotSupported)
                        || what == NativeMethods.FileFullDirectoryInfo) return error;

                    what = NativeMethods.FileFullDirectoryInfo;
                    continue;
                }

                first = false;
                var numbered = what == NativeMethods.FileIdExtdDirectoryInfo;
                for (var at = start; ;)
                {
                    var name = new ReadOnlySpan<char>(at + (numbered ? 88 : 68), *(int*)(at + 60) / 2);
                    if (name is not ("." or ".."))
                    {
                        each(new Entry(name, *(uint*)(at + 56), numbered ? *(uint*)(at + 68) : *(uint*)(at + 64),
                            *(long*)(at + 40), *(long*)(at + 48),
                            Math.Max(*(long*)(at + 8), Math.Max(*(long*)(at + 16), *(long*)(at + 24))),
                            numbered ? *(ulong*)(at + 72) : 0, numbered ? *(ulong*)(at + 80) : 0));
                    }

                    var next = *(uint*)at;
                    if (next == 0) break;
                    at += next;
                }
            }
        }
    }

    /// <summary>
    /// What a file really takes, for one whose listing says nothing. Windows' newer compression,
    /// which it uses on its own files, does not show there. Null when it will not say.
    /// </summary>
    internal static long? TakenBy(string path)
    {
        var low = NativeMethods.GetCompressedFileSize(Exact(path), out var high);
        return low == NativeMethods.InvalidSize && Marshal.GetLastPInvokeError() != 0 ? null : ((long)high << 32) | low;
    }

    internal static uint? AttributesOf(string path) =>
        NativeMethods.GetFileAttributes(Exact(path)) is var found && found == NativeMethods.InvalidAttributes ? null : found;

    internal static bool IsFolder(string path) => AttributesOf(path) is { } a && (a & 0x10) != 0;

    /// <summary>The kind of reparse point, or zero when it is none. A thing nobody may look at is taken for a link.</summary>
    internal static unsafe uint TagOf(string path)
    {
        using var handle = NativeMethods.CreateFile(Exact(path), NativeMethods.FileReadAttributes, NativeMethods.ShareAll, IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenReparsePoint | NativeMethods.FlagOpenNoRecall, IntPtr.Zero);
        var info = stackalloc uint[2];
        return handle.IsInvalid || !NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileAttributeTagInfo, (IntPtr)info, 8)
            ? 0xA0000003
            : (info[0] & Reparse) != 0 ? info[1] : 0;
    }

    /// <summary>Where something really is, with every link on the way followed, or null when Windows cannot say.</summary>
    internal static string? RealPath(string path)
    {
        using var handle = NativeMethods.CreateFile(Exact(path), NativeMethods.FileReadAttributes, NativeMethods.ShareAll, IntPtr.Zero,
            NativeMethods.OpenExisting, NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenNoRecall, IntPtr.Zero);
        if (handle.IsInvalid) return null;

        var buffer = new char[1024];
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var length = NativeMethods.GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
            if (length == 0) return null;
            if (length < buffer.Length)
            {
                var real = new string(buffer, 0, (int)length);
                return real.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + real[8..]
                    : real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..]
                    : real;
            }

            buffer = new char[length + 1];
        }

        return null;
    }

    /// <summary>The same place, or somewhere below it. "C:\Temp2" is not below "C:\Temp".</summary>
    internal static bool IsWithin(string path, string folder)
    {
        var root = folder.TrimEnd('\\');
        return root.Length > 0 && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            && (path.Length == root.Length || path[root.Length] == '\\');
    }

    internal static bool Same(string one, string other) =>
        one.TrimEnd('\\').Equals(other.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    internal static bool IsDrive(string path) => Same(Path.GetPathRoot(path) ?? "", path);

    /// <summary>Whether a file's number is its place in the table of files, which is how NTFS does it.</summary>
    internal static bool IsNtfs(string path)
    {
        // Not by the letter: a drive can be mounted in a folder of another, and need not be like it.
        var volume = new char[Math.Max(260, path.Length + 2)];
        var system = new char[32];
        return NativeMethods.GetVolumePathName(path, volume, (uint)volume.Length)
            && NativeMethods.GetVolumeInformation(new string(volume, 0, Array.IndexOf(volume, '\0')), null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, system, (uint)system.Length)
            && new string(system, 0, Array.IndexOf(system, '\0')).Equals("NTFS", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>How big NTFS' own table of files is, or zero. It takes space and is in no folder.</summary>
    internal static long TableOfFiles(string drive)
    {
        using var root = NativeMethods.CreateFile(drive, NativeMethods.FileReadAttributes, NativeMethods.ShareAll, IntPtr.Zero,
            NativeMethods.OpenExisting, NativeMethods.FlagBackupSemantics, IntPtr.Zero);
        var data = new byte[128];
        return !root.IsInvalid && NativeMethods.DeviceIoControl(root, NativeMethods.GetNtfsVolumeData, IntPtr.Zero, 0, data, data.Length, out var got, IntPtr.Zero) && got >= 64
            ? BitConverter.ToInt64(data, 56) : 0;
    }
}
