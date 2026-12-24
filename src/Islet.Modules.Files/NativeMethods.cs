// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Files;

internal static partial class NativeMethods
{
    // ---- files -------------------------------------------------------------

    internal const uint GenericRead = 0x80000000;
    internal const uint FileReadAttributes = 0x80;
    internal const uint Delete = 0x00010000;

    internal const uint ShareNone = 0;
    internal const uint ShareRead = 1;
    internal const uint ShareWrite = 2;
    internal const uint ShareDelete = 4;

    internal const uint OpenExisting = 3;

    internal const uint FlagBackupSemantics = 0x02000000;
    internal const uint FlagOpenReparsePoint = 0x00200000;
    internal const uint FlagOpenNoRecall = 0x00100000;
    internal const uint FlagSequentialScan = 0x08000000;

    internal const uint InvalidAttributes = 0xFFFFFFFF;

    internal const int ErrorFileNotFound = 2;
    internal const int ErrorPathNotFound = 3;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorSharingViolation = 32;
    internal const int ErrorLockViolation = 33;
    internal const int ErrorFileExists = 80;
    internal const int ErrorAlreadyExists = 183;
    internal const int ErrorMoreData = 234;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial SafeFileHandle CreateFile(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    /// <summary>
    /// Called with no flags at all. MOVEFILE_REPLACE_EXISTING is what would let a rename
    /// destroy a file, so it is not even declared here.
    /// </summary>
    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool MoveFileEx(string from, string to, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileAttributesW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetFileAttributes(string name);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    internal const int FileBasicInfo = 0;
    internal const int FileStandardInfo = 1;
    internal const int FileAttributeTagInfo = 9;
    internal const int FileIdInfo = 18;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int what, out BasicInfo info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int what, out StandardInfo info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int what, out AttributeTagInfo info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int what, out IdInfo info, uint size);

    [StructLayout(LayoutKind.Sequential)]
    internal struct BasicInfo
    {
        public long Creation;
        public long LastAccess;
        public long LastWrite;
        public long Change;
        public uint Attributes;
        private readonly uint _padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StandardInfo
    {
        public long Allocated;
        public long Length;
        public uint Links;
        public byte DeletePending;
        public byte Directory;
        private readonly ushort _padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AttributeTagInfo
    {
        public uint Attributes;
        public uint Tag;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IdInfo
    {
        public ulong Volume;
        public ulong Low;
        public ulong High;
    }

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int StrCmpLogicalW(string a, string b);

    // ---- the Recycle Bin ---------------------------------------------------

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

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetVolumeNameForVolumeMountPoint(string mount, [Out] char[] name, uint length);

    // ---- Restart Manager ---------------------------------------------------

    /// <summary>CCH_RM_SESSION_KEY, and room for the end of the string.</summary>
    internal const int SessionKeyLength = 32 + 1;

    [LibraryImport("rstrtmgr.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RmStartSession(out uint session, int flags, [Out] char[] key);

    [LibraryImport("rstrtmgr.dll")]
    internal static partial int RmEndSession(uint session);

    [LibraryImport("rstrtmgr.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RmRegisterResources(
        uint session, uint files, string[] names, uint processes, IntPtr process, uint services, IntPtr service);

    /// <summary>The array of RM_PROCESS_INFO comes back as bytes; see <see cref="RestartManager"/> for its layout.</summary>
    [LibraryImport("rstrtmgr.dll")]
    internal static partial int RmGetList(uint session, out uint needed, ref uint count, [Out] byte[]? info, out uint reasons);

    // ---- windows -----------------------------------------------------------

    internal delegate bool EnumWindowsProc(IntPtr window, IntPtr data);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumWindows(EnumWindowsProc callback, IntPtr data);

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

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(IntPtr window, uint message, IntPtr wide, IntPtr low);
}
