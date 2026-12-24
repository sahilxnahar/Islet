// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static Islet.Modules.FolderRules.NativeMethods;

namespace Islet.Modules.FolderRules;

/// <summary>Which file this is, whatever it is called and whichever folder it is in.</summary>
internal readonly record struct FileId(ulong Volume, ulong Low, ulong High)
{
    internal bool IsKnown => Low != 0 || High != 0;

    public override string ToString() => IsKnown ? string.Create(CultureInfo.InvariantCulture, $"{Volume:x}-{High:x}-{Low:x}") : "";
}

/// <summary>
/// Files by exactly the name they have: the \\?\ prefix stops Windows and .NET from tidying a
/// name into a different one.
/// </summary>
internal static unsafe class Disk
{
    private const uint RecallOnOpen = 0x00040000, RecallOnDataAccess = 0x00400000, Offline = 0x00001000;

    /// <summary>The bit of a reparse tag that means "this name stands for another place".</summary>
    private const uint NameSurrogate = 0x20000000;

    internal static string Exact(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;

    internal static bool IsOnlineOnly(FileAttributes attributes) => ((uint)attributes & (RecallOnOpen | RecallOnDataAccess | Offline)) != 0;

    /// <summary>Looking into the folder would have another program fill it in first.</summary>
    internal static bool FillsWhenOpened(FileAttributes attributes) => ((uint)attributes & RecallOnOpen) != 0;

    /// <summary>Anything but a plain "no such file" counts as yes: a name Windows will not talk about is not a free one.</summary>
    internal static bool Exists(string path) =>
        GetFileAttributes(Exact(path)) != uint.MaxValue || Marshal.GetLastPInvokeError() is not (FileNotFound or PathNotFound);

    internal static bool IsFolder(string path) =>
        GetFileAttributes(Exact(path)) is var found && found != uint.MaxValue && ((FileAttributes)found & FileAttributes.Directory) != 0;

    internal static FileAttributes AttributesOf(string path) => GetFileAttributes(Exact(path)) is var found && found != uint.MaxValue ? (FileAttributes)found : default;

    private static SafeFileHandle OpenToAsk(string path, bool follow) =>
        CreateFile(Exact(path), FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenNoRecall | (follow ? 0 : OpenReparsePoint), IntPtr.Zero);

    /// <summary>
    /// A symbolic link, a junction or a mount point, or one of those that nobody could read. A
    /// file kept by OneDrive is a reparse point as well, and is not one of these.
    /// </summary>
    internal static bool IsLink(string path, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) == 0) return false;
        using var handle = OpenToAsk(path, follow: false);
        AttributeTagInfo info;
        return handle.IsInvalid || !GetFileInformationByHandleEx(handle, FileAttributeTagInfo, &info, (uint)sizeof(AttributeTagInfo)) || (info.Tag & NameSurrogate) != 0;
    }

    /// <summary>Where a folder really is, every link on the way followed. Null when it is not there.</summary>
    internal static string? RealFolder(string path)
    {
        using var handle = OpenToAsk(path, follow: true);
        if (handle.IsInvalid) return null;

        var buffer = new char[1024];
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        if (length >= buffer.Length)
        {
            buffer = new char[length + 1];
            length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        }

        if (length == 0) return null;
        var real = new string(buffer, 0, (int)length);
        return real.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + real[8..] : real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..] : real;
    }

    /// <summary>The same place, or somewhere below it. "C:\Temp2" is not below "C:\Temp".</summary>
    internal static bool IsWithin(string path, string folder)
    {
        var root = folder.TrimEnd('\\');
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && (path.Length == root.Length || path[root.Length] == '\\');
    }

    internal static bool Same(string a, string b) => a.TrimEnd('\\').Equals(b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    internal static FileId IdOf(string path)
    {
        using var handle = OpenToAsk(path, follow: false);
        return handle.IsInvalid ? default : IdOf(handle);
    }

    internal static FileId IdOf(SafeFileHandle handle)
    {
        IdInfo id;
        return GetFileInformationByHandleEx(handle, FileIdInfo, &id, (uint)sizeof(IdInfo)) ? new FileId(id.Volume, id.Low, id.High) : default;
    }

    /// <summary>
    /// Opens a file so that nobody else can have it meanwhile, which fails if anybody has. From
    /// then until it is closed it is this very file that is looked at and then moved.
    /// </summary>
    internal static SafeFileHandle Take(string path, FileAttributes attributes, out int error)
    {
        var access = GenericRead | NativeMethods.Delete;

        // A program that is running can be opened to read. Asking to write as well is how to tell.
        if (Runs(path) && (attributes & FileAttributes.ReadOnly) == 0) access |= GenericWrite;
        var handle = CreateFile(Exact(path), access, ShareNone, IntPtr.Zero, OpenExisting, OpenReparsePoint | OpenNoRecall, IntPtr.Zero);
        error = handle.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
        return handle;
    }

    // Not translated: endings of file names.
    private static bool Runs(string path) => Groups.EndingOf(path) is "exe" or "dll" or "scr" or "com" or "sys" or "ocx";

    internal static bool IsBusy(int error) => error is SharingViolation or LockViolation or UserMappedFile;

    internal readonly record struct Facts(FileId Id, long Length, DateTime Made, DateTime Written, DateTime Changed, FileAttributes Attributes);

    internal static Facts? FactsOf(SafeFileHandle handle)
    {
        BasicInfo basic;
        StandardInfo standard;
        if (!GetFileInformationByHandleEx(handle, FileBasicInfo, &basic, (uint)sizeof(BasicInfo)) ||
            !GetFileInformationByHandleEx(handle, FileStandardInfo, &standard, (uint)sizeof(StandardInfo)))
        {
            return null;
        }

        return new Facts(IdOf(handle), standard.Length, When(basic.Creation), When(basic.LastWrite), When(basic.Change), (FileAttributes)basic.Attributes);

        static DateTime When(long time) => time is > 0 and < 2_650_467_744_000_000_000 ? DateTime.FromFileTimeUtc(time) : DateTime.UnixEpoch;
    }

    /// <summary>
    /// Gives the open file another name, in this folder or in another on the same drive. The first
    /// field is "replace what is there", and it is always no. Zero, or Windows' error number.
    /// </summary>
    internal static int Rename(SafeFileHandle handle, string to)
    {
        var path = Exact(to);
        var size = 24 + ((path.Length + 1) * 2);
        var info = stackalloc byte[size];
        new Span<byte>(info, size).Clear();
        *(uint*)(info + 16) = (uint)(path.Length * 2);
        path.AsSpan().CopyTo(new Span<char>(info + 20, path.Length));
        return SetFileInformationByHandle(handle, FileRenameInfo, info, (uint)size) ? 0 : Marshal.GetLastPInvokeError();
    }

    /// <summary>The sites a file was downloaded from, as browsers write them beside it. Empty when none did.</summary>
    internal static IReadOnlyList<string> SitesOf(string path)
    {
        // Not translated: what Windows calls it and what is in it.
        using var handle = CreateFile(Exact(path) + ":Zone.Identifier", GenericRead, ShareAll, IntPtr.Zero, OpenExisting, OpenNoRecall, IntPtr.Zero);
        if (handle.IsInvalid) return [];
        try
        {
            using var stream = new FileStream(handle, FileAccess.Read, 1);
            var bytes = new byte[16 * 1024];
            var length = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            return [.. System.Text.Encoding.UTF8.GetString(bytes, 0, length).Split('\n').Select(static l => l.Trim().Split('=', 2))
                .Where(static p => p.Length == 2 && p[0].ToUpperInvariant() is "HOSTURL" or "REFERRERURL").Select(static p => FolderRule.SiteOf(p[1])).Where(static s => s.Length > 0).Distinct()];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
