// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Storage;

internal static partial class NativeMethods
{
    // ---- files -------------------------------------------------------------

    internal const uint FileListDirectory = 0x1;
    internal const uint FileReadAttributes = 0x80;
    internal const uint ShareAll = 7;
    internal const uint OpenExisting = 3;

    internal const uint FlagBackupSemantics = 0x02000000;
    internal const uint FlagOpenReparsePoint = 0x00200000;
    internal const uint FlagOpenNoRecall = 0x00100000;

    internal const uint InvalidAttributes = 0xFFFFFFFF;
    internal const uint InvalidSize = 0xFFFFFFFF;

    internal const int ErrorFileNotFound = 2;
    internal const int ErrorPathNotFound = 3;
    internal const int ErrorNoMoreFiles = 18;
    internal const int ErrorNotSupported = 50;
    internal const int ErrorInvalidParameter = 87;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial SafeFileHandle CreateFile(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    internal const int FileAttributeTagInfo = 9;
    internal const int FileFullDirectoryInfo = 14;
    internal const int FileIdExtdDirectoryInfo = 19;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int what, IntPtr info, int size);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileAttributesW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetFileAttributes(string name);

    [LibraryImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetCompressedFileSize(string name, out uint high);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    /// <summary>
    /// For this thread only. Without it Windows hides from most programs that a file belongs to
    /// OneDrive; two is PHCM_EXPOSE_PLACEHOLDERS.
    /// </summary>
    [LibraryImport("ntdll.dll")]
    internal static partial sbyte RtlSetThreadPlaceholderCompatibilityMode(sbyte mode);

    internal const uint GetNtfsVolumeData = 0x00090064;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize,
        [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);

    // ---- the Recycle Bin and File Explorer ---------------------------------

    [StructLayout(LayoutKind.Sequential)]
    internal struct RecycleBinInfo
    {
        public uint Size;
        private readonly uint _padding;
        public long Bytes;
        public long Items;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHQueryRecycleBin(string root, ref RecycleBinInfo info);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetVolumePathName(string path, [Out] char[] volume, uint length);

    /// <summary>Whether a path is in a folder some cloud program keeps, OneDrive or any other.</summary>
    [LibraryImport("cldapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int CfGetSyncRootInfoByPath(string path, int what, out long root, uint size, out uint got);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetVolumeInformation(string root, [Out] char[]? label, uint labelLength, IntPtr serial, IntPtr longest, IntPtr flags, [Out] char[] system, uint systemLength);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetVolumeNameForVolumeMountPoint(string mount, [Out] char[] name, uint length);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint wanted, out uint attributes);

    [LibraryImport("shell32.dll")]
    internal static partial int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr children, uint flags);

    // ---- memory ------------------------------------------------------------

    internal const int SystemProcessInformation = 5;
    internal const int SystemMemoryListInformation = 80;
    internal const int SystemProcessIdInformation = 88;
    internal const int LengthMismatch = unchecked((int)0xC0000004);

    [LibraryImport("ntdll.dll")]
    internal static partial int NtQuerySystemInformation(int kind, IntPtr buffer, int length, out int needed);

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessIdInformation
    {
        public nint ProcessId;
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [LibraryImport("ntdll.dll", EntryPoint = "NtQuerySystemInformation")]
    internal static partial int NtQueryProcessImage(int kind, ref ProcessIdInformation buffer, int length, out int needed);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryDosDeviceW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial int QueryDosDevice(string device, [Out] char[] target, int length);

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GlobalMemoryStatusEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalMemoryStatus(ref MemoryStatus status);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPhysicallyInstalledSystemMemory(out long kilobytes);

    // ---- windows -----------------------------------------------------------

    internal delegate bool EnumWindowsProc(IntPtr window, IntPtr data);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumWindows(EnumWindowsProc callback, IntPtr data);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string? title);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowEnabled(IntPtr window);

    internal const uint GwOwner = 4;

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetWindow(IntPtr window, uint what);

    internal const uint WmClose = 0x0010;
    internal const int ErrorAccessDenied = 5;

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(IntPtr window, uint message, IntPtr wide, IntPtr low);
}
