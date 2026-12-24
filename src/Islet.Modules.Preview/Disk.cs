// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Preview;

/// <summary>The contents are somewhere on the internet, and reading the file would bring them here.</summary>
internal sealed class OnlineOnlyException() : IOException("The file is only online."); // Not translated: nobody is shown it

/// <summary>What can be known about a file or folder without reading what is in it.</summary>
internal sealed record Facts(string Path)
{
    public string Name { get; init; } = "";

    public bool IsFolder { get; init; }

    /// <summary>The whole of a drive, which is not counted file by file.</summary>
    public bool IsDrive { get; init; }

    public bool OnlineOnly { get; init; }

    public long Length { get; init; }

    public DateTime Modified { get; init; }

    public DateTime Created { get; init; }

    /// <summary>What File Explorer calls this kind of file.</summary>
    public string TypeName { get; init; } = "";

    /// <summary>".pdf", in small letters. What Windows would go by: it drops dots and spaces from the end.</summary>
    internal string Ending => IsFolder ? "" : System.IO.Path.GetExtension(Name.TrimEnd(' ', '.')).ToLowerInvariant();
}

internal static partial class Disk
{
    private const uint RecallOnOpen = 0x00040000, RecallOnDataAccess = 0x00400000, Offline = 0x00001000;

    /// <summary>
    /// .NET tidies a path first, and "notes.txt." becomes "notes.txt", which can be another
    /// file beside it. The prefix switches that off, and allows long paths.
    /// </summary>
    internal static string Exact(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..]
        : @"\\?\" + path;

    internal static bool IsOnlineOnly(FileAttributes attributes) => ((uint)attributes & (RecallOnOpen | RecallOnDataAccess | Offline)) != 0;

    /// <summary>Listing a folder with only the other marks on it fetches nothing. One with this does.</summary>
    internal static bool FillsWhenOpened(FileAttributes attributes) => ((uint)attributes & RecallOnOpen) != 0;

    /// <summary>
    /// Lets everybody else carry on using the file, and asks Windows not to fetch it. Then looks
    /// again at what was opened, because it can have gone online since, or be a link to one that is.
    /// </summary>
    internal static SafeFileHandle OpenToRead(string path)
    {
        const uint GenericRead = 0x80000000, ShareAll = 7, OpenExisting = 3, NoRecall = 0x00100000;

        var handle = CreateFile(Exact(path), GenericRead, ShareAll, IntPtr.Zero, OpenExisting, NoRecall, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw error switch
            {
                2 or 3 => new FileNotFoundException(),
                5 => new UnauthorizedAccessException(),
                _ => new IOException("Windows would not open it.", unchecked((int)0x80070000) | error),
            };
        }

        if (!IsOnlineOnly(File.GetAttributes(handle))) return handle;
        handle.Dispose();
        throw new OnlineOnlyException();
    }

    /// <summary>Throws when the file is not there. It is not opened.</summary>
    internal static Facts FactsOf(string path)
    {
        var info = new FileInfo(Exact(path));
        var attributes = info.Attributes;
        if ((int)attributes == -1) throw new FileNotFoundException();

        var isFolder = (attributes & FileAttributes.Directory) != 0;
        var isDrive = isFolder && System.IO.Path.GetPathRoot(path) is { } root && root.TrimEnd('\\') == path.TrimEnd('\\');
        var name = System.IO.Path.GetFileName(path.TrimEnd('\\'));

        var facts = new Facts(path)
        {
            Name = name.Length > 0 ? name : path,
            IsFolder = isFolder,
            IsDrive = isDrive,
            OnlineOnly = isFolder ? FillsWhenOpened(attributes) : IsOnlineOnly(attributes),
            Length = isFolder ? 0 : info.Length > 0 || (attributes & FileAttributes.ReparsePoint) == 0 || IsOnlineOnly(attributes) ? info.Length : LengthBehind(path),
            Modified = info.LastWriteTime,
            Created = info.CreationTime,
        };

        var type = new ShellFileInfo();
        return Ask(facts, TypeNameToo, ref type) ? facts with { TypeName = type.TypeName ?? "" } : facts;
    }

    /// <summary>A link to a file has no length of its own.</summary>
    private static long LengthBehind(string path)
    {
        try
        {
            using var file = OpenToRead(path);
            return RandomAccess.GetLength(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Its picture, going by the name alone. Only for what is drawn with one: it is the slowest thing in here. Asked about the file itself, Explorer would load
    /// whatever program puts pictures on that kind of file into this process.
    /// </summary>
    internal static BitmapSource? IconOf(Facts facts)
    {
        const uint SystemIndex = 0x4000;
        const int Jumbo = 4, Transparent = 1;

        var info = new ShellFileInfo();
        if (!Ask(facts, SystemIndex, ref info)) return null;

        BitmapSource? picture = null;
        if (SHGetImageList(Jumbo, ImageList, out var list) == 0 && IconIn(list, info.IconIndex, Transparent) is var icon and not 0)
        {
            try
            {
                picture = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                picture.Freeze();
            }
            finally
            {
                _ = DestroyIcon(icon);
            }
        }

        return picture;
    }

    private const uint TypeNameToo = 0x400;

    private static bool Ask(Facts facts, uint what, ref ShellFileInfo info)
    {
        const uint ByAttributes = 0x10, File = 0x80, Folder = 0x10;
        return SHGetFileInfo(facts.Name, facts.IsFolder ? Folder : File, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), what | ByAttributes) != IntPtr.Zero;
    }

    private static readonly Guid ImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");

    /// <summary>
    /// Called by its place in the table, and not through .NET. Windows has one of these for the whole
    /// process, .NET ties it to the first thread that asks, and every other thread is then refused.
    /// </summary>
    private static unsafe IntPtr IconIn(IntPtr list, int index, uint flags)
    {
        const int Release = 2, GetIcon = 10;
        var methods = *(void***)list;
        IntPtr icon;
        var result = ((delegate* unmanaged[Stdcall]<IntPtr, int, uint, IntPtr*, int>)methods[GetIcon])(list, index, flags, &icon);
        _ = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)methods[Release])(list);
        return result == 0 ? icon : IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string name, uint attributes, ref ShellFileInfo info, uint size, uint flags);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int size, in Guid kind, out IntPtr list);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}
