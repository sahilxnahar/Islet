// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Files;

/// <summary>Which file this is, whatever it is called. Two hard links to one file have one of these.</summary>
internal readonly record struct FileId(ulong Volume, ulong Low, ulong High)
{
    internal bool IsKnown => Low != 0 || High != 0;

    public override string ToString() => IsKnown ? $"{Volume:x}-{High:x}-{Low:x}" : string.Empty;
}

/// <summary>What an open file says about itself, all read through one handle.</summary>
internal readonly record struct FileFacts(
    FileId Id, long Length, long Allocated, long LastWrite, long Change, uint Links, FileAttributes Attributes);

/// <summary>
/// Asking about files by exactly the name they have.
///
/// .NET tidies a path before using it: "notes.txt." becomes "notes.txt", which can be a
/// different file sitting beside it. Every path here goes to Windows with the \\?\
/// prefix, which switches that off.
/// </summary>
internal static class Disk
{
    /// <summary>Set on a file whose contents are somewhere else and would be fetched by reading it.</summary>
    private const uint RecallOnOpen = 0x00040000;
    private const uint RecallOnDataAccess = 0x00400000;
    private const uint Offline = 0x00001000;

    /// <summary>The bit of a reparse tag that means "this name stands for another place".</summary>
    private const uint NameSurrogate = 0x20000000;

    internal static string Exact(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..]
        : @"\\?\" + path;

    internal static bool IsCloudOnly(FileAttributes attributes) =>
        ((uint)attributes & (RecallOnOpen | RecallOnDataAccess | Offline)) != 0;

    /// <summary>
    /// Whether opening the folder would make another program fill it in first. A folder
    /// with only the other bits set can be listed without fetching anything.
    /// </summary>
    internal static bool IsCloudOnlyFolder(FileAttributes attributes) => ((uint)attributes & RecallOnOpen) != 0;

    /// <summary>
    /// Whether anything has this name. Anything but a plain "no such file" counts as yes:
    /// a name Windows will not talk about is not a free one.
    /// </summary>
    internal static bool Exists(string path)
    {
        if (NativeMethods.GetFileAttributes(Exact(path)) != NativeMethods.InvalidAttributes) return true;
        return Marshal.GetLastPInvokeError() is not (NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound);
    }

    internal static bool IsFile(string path)
    {
        var attributes = NativeMethods.GetFileAttributes(Exact(path));
        return attributes != NativeMethods.InvalidAttributes && ((FileAttributes)attributes & FileAttributes.Directory) == 0;
    }

    /// <summary>The name exactly as the disk has it, capitals and all, or null when there is no such file.</summary>
    internal static string? Spelling(string folder, string name)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles(name)
                .FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Changes a name, never over the top of another file. Zero, or Windows' error number.</summary>
    internal static int Move(string from, string to) =>
        NativeMethods.MoveFileEx(Exact(from), Exact(to), 0) ? 0 : Marshal.GetLastPInvokeError();

    /// <summary>
    /// True for a symbolic link, a junction or a mount point, and for a reparse point
    /// nobody could read. A file kept by OneDrive is a reparse point too, and is not one
    /// of these.
    /// </summary>
    internal static bool IsLink(string path, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) == 0) return false;

        using var handle = NativeMethods.CreateFile(Exact(path), NativeMethods.FileReadAttributes,
            NativeMethods.ShareRead | NativeMethods.ShareWrite | NativeMethods.ShareDelete, IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenReparsePoint | NativeMethods.FlagOpenNoRecall, IntPtr.Zero);

        if (handle.IsInvalid) return true;
        if (!NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileAttributeTagInfo,
            out NativeMethods.AttributeTagInfo info, (uint)Marshal.SizeOf<NativeMethods.AttributeTagInfo>())) return true;

        return (info.Tag & NameSurrogate) != 0;
    }

    /// <summary>
    /// Opens a file to read it, without fetching it from the cloud and letting everybody
    /// else carry on using it unless <paramref name="share"/> says otherwise.
    /// </summary>
    internal static SafeFileHandle OpenToRead(string path,
        uint share = NativeMethods.ShareRead | NativeMethods.ShareWrite | NativeMethods.ShareDelete) =>
        NativeMethods.CreateFile(Exact(path), NativeMethods.GenericRead, share, IntPtr.Zero, NativeMethods.OpenExisting,
            NativeMethods.FlagOpenNoRecall | NativeMethods.FlagSequentialScan, IntPtr.Zero);

    /// <summary>The file's own id, without reading it or following it if it is a link.</summary>
    internal static FileId IdOf(string path)
    {
        using var handle = NativeMethods.CreateFile(Exact(path), NativeMethods.FileReadAttributes,
            NativeMethods.ShareRead | NativeMethods.ShareWrite | NativeMethods.ShareDelete, IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenReparsePoint | NativeMethods.FlagOpenNoRecall, IntPtr.Zero);

        return handle.IsInvalid ? default : IdOf(handle);
    }

    private static FileId IdOf(SafeFileHandle handle) =>
        NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileIdInfo,
            out NativeMethods.IdInfo id, (uint)Marshal.SizeOf<NativeMethods.IdInfo>())
            ? new FileId(id.Volume, id.Low, id.High)
            : default;

    internal static FileFacts? FactsOf(SafeFileHandle handle)
    {
        if (!NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileBasicInfo,
                out NativeMethods.BasicInfo basic, (uint)Marshal.SizeOf<NativeMethods.BasicInfo>())
            || !NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileStandardInfo,
                out NativeMethods.StandardInfo standard, (uint)Marshal.SizeOf<NativeMethods.StandardInfo>()))
        {
            return null;
        }

        return new FileFacts(IdOf(handle), standard.Length, standard.Allocated, basic.LastWrite, basic.Change,
            standard.Links, (FileAttributes)basic.Attributes);
    }

    /// <summary>
    /// Where an open file or folder really is, every link on the way followed, or null
    /// when Windows cannot say.
    /// </summary>
    internal static string? RealPathOf(SafeFileHandle handle)
    {
        var buffer = new char[1024];
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var length = NativeMethods.GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
            if (length == 0) return null;
            if (length < buffer.Length)
            {
                var path = new string(buffer, 0, (int)length);
                return path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
                    : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
                    : path;
            }

            buffer = new char[length + 1];
        }

        return null;
    }

    internal static string? RealFolder(string path)
    {
        using var handle = NativeMethods.CreateFile(Exact(path), NativeMethods.FileReadAttributes,
            NativeMethods.ShareRead | NativeMethods.ShareWrite | NativeMethods.ShareDelete, IntPtr.Zero,
            NativeMethods.OpenExisting, NativeMethods.FlagBackupSemantics, IntPtr.Zero);

        return handle.IsInvalid ? null : RealPathOf(handle);
    }

    /// <summary>The same place, or somewhere below it. "C:\Temp2" is not below "C:\Temp".</summary>
    internal static bool IsWithin(string path, string folder)
    {
        var root = folder.TrimEnd('\\');
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            && (path.Length == root.Length || path[root.Length] == '\\');
    }

    /// <summary>Windows' reason, in words somebody can act on.</summary>
    internal static string Explain(int error) => error switch
    {
        NativeMethods.ErrorSharingViolation or NativeMethods.ErrorLockViolation => "another program has it open",
        NativeMethods.ErrorAccessDenied => "Windows did not allow it",
        NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound => "it is no longer there",
        NativeMethods.ErrorFileExists or NativeMethods.ErrorAlreadyExists => "something with that name is already there",
        _ => new System.ComponentModel.Win32Exception(error).Message.TrimEnd('.', ' '),
    };
}
