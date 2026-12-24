// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.FolderRules;

/// <summary>
/// There is no way in here to replace a file, copy one or delete one. That is on purpose, and
/// the checks look for it.
/// </summary>
internal static partial class NativeMethods
{
    internal const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, FileReadAttributes = 0x80, Delete = 0x00010000;
    internal const uint ShareNone = 0, ShareAll = 7;
    internal const uint OpenExisting = 3;
    internal const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000, OpenNoRecall = 0x00100000;

    internal const int FileNotFound = 2, PathNotFound = 3, AccessDenied = 5, SharingViolation = 32, LockViolation = 33, FileExists = 80, AlreadyExists = 183, UserMappedFile = 1224;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileAttributesW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetFileAttributes(string name);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    internal const int FileBasicInfo = 0, FileStandardInfo = 1, FileRenameInfo = 3, FileAttributeTagInfo = 9, FileIdInfo = 18;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int what, void* info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool SetFileInformationByHandle(SafeFileHandle file, int what, void* info, uint size);

    [StructLayout(LayoutKind.Sequential)]
    internal struct BasicInfo
    {
        public long Creation, LastAccess, LastWrite, Change;
        public uint Attributes;
        private readonly uint _padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StandardInfo
    {
        public long Allocated, Length;
        public uint Links;
        public byte DeletePending, Directory;
        private readonly ushort _padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AttributeTagInfo
    {
        public uint Attributes, Tag;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IdInfo
    {
        public ulong Volume, Low, High;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RecycleBinInfo
    {
        public uint Size;
        private readonly uint _padding;
        public long Bytes, Items;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHQueryRecycleBin(string root, ref RecycleBinInfo info);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetVolumePathName(string path, [Out] char[] volume, uint length);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetVolumeNameForVolumeMountPoint(string mount, [Out] char[] name, uint length);

    [LibraryImport("shell32.dll")]
    internal static partial int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Where Downloads is, which .NET does not know. Only its name: nothing looks into it. Empty when Windows does not say.</summary>
    internal static string DownloadsFolder()
    {
        _ = SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var path);
        var text = Marshal.PtrToStringUni(path) ?? "";
        Marshal.FreeCoTaskMem(path);
        return text;
    }
}
