// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Upkeep;

/// <summary>
/// The three shell calls this module needs. All three are ancient, all three work
/// without administrator rights, and all three are the ones Explorer itself uses.
/// </summary>
internal static partial class NativeMethods
{
    // ---- the Recycle Bin ----

    [StructLayout(LayoutKind.Sequential)]
    internal struct SHQUERYRBINFO
    {
        internal uint cbSize;
        internal long i64Size;
        internal long i64NumItems;
    }

    /// <summary>
    /// Asks what is in the Recycle Bin without opening it. A null root means every
    /// drive, which is what the page shows.
    /// </summary>
    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    internal const uint SHERB_NOCONFIRMATION = 0x00000001;
    internal const uint SHERB_NOPROGRESSUI = 0x00000002;
    internal const uint SHERB_NOSOUND = 0x00000004;

    [LibraryImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHEmptyRecycleBin(nint hwnd, string? pszRootPath, uint dwFlags);

    // ---- sending things to it ----

    internal const uint FO_DELETE = 0x0003;

    internal const ushort FOF_SILENT = 0x0004;
    internal const ushort FOF_NOCONFIRMATION = 0x0010;
    internal const ushort FOF_ALLOWUNDO = 0x0040;
    internal const ushort FOF_NOCONFIRMMKDIR = 0x0200;
    internal const ushort FOF_NOERRORUI = 0x0400;

    /// <summary>
    /// Only what was listed. Without it the shell treats <c>page.htm</c> and a folder called
    /// <c>page_files</c> as one thing and takes both, when only the page was ticked.
    /// Measured on build 26300: the folder goes without this and stays with it.
    /// </summary>
    internal const ushort FOF_NO_CONNECTED_ELEMENTS = 0x2000;

    /// <summary>
    /// Ask before destroying something that will not fit in the Recycle Bin.
    ///
    /// This one is not optional. Without it, a file too large for the bin is deleted
    /// outright and silently, while <see cref="FOF_NOCONFIRMATION"/> keeps the shell
    /// quiet about it — so a person who ticked a box expecting "I can get this back"
    /// gets the opposite and no warning. With it, the shell asks, and a refusal
    /// leaves the file where it was.
    /// </summary>
    internal const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    internal struct SHFILEOPSTRUCT
    {
        internal nint hwnd;
        internal uint wFunc;
        internal nint pFrom;
        internal nint pTo;
        internal ushort fFlags;
        internal int fAnyOperationsAborted;
        internal nint hNameMappings;
        internal nint lpszProgressTitle;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    internal static partial int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
}
