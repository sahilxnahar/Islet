// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.FolderRules;

/// <summary>The Recycle Bin, or a pretend one for the checks.</summary>
internal interface IRecycler
{
    /// <summary>Why files next to this one would not really land in the Recycle Bin, or null.</summary>
    string? Refusal(string path, long bytes);

    /// <summary>For each file its place in the bin, or null when it did not go.</summary>
    IReadOnlyList<string?> Send(IReadOnlyList<string> paths);

    /// <summary>A file has just been taken out of here again.</summary>
    void PutBack(string place);
}

/// <summary>
/// The only way this module gets rid of a file, and the same as in the Files module: before each
/// one Windows says whether it is about to recycle it or delete it, and the answer to the second
/// is no.
/// </summary>
internal sealed class Recycler : IRecycler
{
    private const string Bitbucket = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\";
    private const string Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    /// <summary>
    /// Windows has three ways of turning "recycle" into "delete" without asking: a drive with no
    /// bin, a bin set to delete at once, and a file bigger than the bin. A fourth throws away
    /// something else: when the bin is full, whatever has been in it longest goes to make room.
    /// </summary>
    public string? Refusal(string path, long bytes)
    {
        var volume = new char[Math.Max(260, path.Length + 1)];
        if (!NativeMethods.GetVolumePathName(path, volume, (uint)volume.Length)) return None();
        var root = Text(volume);
        var info = new NativeMethods.RecycleBinInfo { Size = (uint)Marshal.SizeOf<NativeMethods.RecycleBinInfo>() };
        var name = new char[64];
        if (new DriveInfo(root).DriveType != DriveType.Fixed || NativeMethods.SHQueryRecycleBin(root, ref info) != 0 || !NativeMethods.GetVolumeNameForVolumeMountPoint(root, name, (uint)name.Length)) return None();

        var id = Text(name).Replace(@"\\?\Volume", string.Empty, StringComparison.OrdinalIgnoreCase).Trim('\\');
        using var key = Registry.CurrentUser.OpenSubKey(Bitbucket + id);
        if (key?.GetValue("NukeOnDelete") is int and not 0 || IsSwitchedOffByPolicy())
            return Tr("Windows is set to delete files on this drive at once instead of keeping them in the Recycle Bin, so this rule does nothing.");

        var capacity = key?.GetValue("MaxCapacity") is int megabytes and > 0 ? megabytes * 1024L * 1024 : UsualCapacity(root);
        return bytes > capacity - info.Bytes ? Tr("There is not enough room in the Recycle Bin. Windows would delete the oldest things in it for good, so this rule does nothing until you empty it.") : null;

        static string None() => Tr("This drive has no Recycle Bin, so the files would be deleted for good.");
    }

    private static bool IsSwitchedOffByPolicy()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = root.OpenSubKey(Policies);
            if (key?.GetValue("NoRecycleFiles") is int and not 0) return true;
        }

        return false;
    }

    /// <summary>What Windows starts a drive with: a tenth of the first 40 GB and a twentieth of the rest.</summary>
    private static long UsualCapacity(string volume)
    {
        const long Forty = 40L * 1024 * 1024 * 1024;
        var size = new DriveInfo(volume).TotalSize;
        return (Math.Min(size, Forty) / 10) + (Math.Max(0, size - Forty) / 20);
    }

    private static string Text(char[] buffer)
    {
        var end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }

    /// <summary>
    /// The bin keeps a small file beside each one, "$I…" to its "$R…", with where it came from. The
    /// file itself is back, so that note is about nothing. File Explorer removes it as well.
    /// </summary>
    public void PutBack(string place)
    {
        var name = Path.GetFileName(place);
        if (!name.StartsWith("$R", StringComparison.Ordinal) || !place.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(Path.Combine(Path.GetDirectoryName(place)!, "$I" + name[2..])); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>On a thread of its own, because the shell needs one that is single-threaded.</summary>
    public IReadOnlyList<string?> Send(IReadOnlyList<string> paths)
    {
        var sinks = paths.Select(static _ => new DeleteSink()).ToList();
        var thread = new Thread(() =>
        {
            try { Perform(paths, sinks); }
            catch (Exception ex) when (ex is COMException or InvalidCastException or FileNotFoundException or ArgumentException)
            {
                Log.Write($"folder rules: the shell could not recycle ({ex.GetType().Name}, 0x{ex.HResult:X8})");
            }
        }) { Name = "Folder rules: recycle", IsBackground = false }; // Not translated
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return [.. sinks.Select(static s => s.WentTo)];
    }

    private static void Perform(IReadOnlyList<string> paths, List<DeleteSink> sinks)
    {
        var operation = (IFileOperation)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"), throwOnError: true)!)!;
        try
        {
            Marshal.ThrowExceptionForHR(operation.SetOperationFlags(Flags));

            for (var i = 0; i < paths.Count; i++)
            {
                Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(paths[i], IntPtr.Zero, typeof(IShellItem).GUID, out var item));
                Marshal.ThrowExceptionForHR(operation.DeleteItem(item, sinks[i]));
            }

            var result = operation.PerformOperations();
            if (result != 0) Log.Write($"folder rules: the shell stopped a batch of {paths.Count}, 0x{result:X8}");
        }
        finally
        {
            Marshal.FinalReleaseComObject(operation);
        }
    }

    /// <summary>
    /// FOF_NO_CONNECTED_ELEMENTS matters: without it, recycling "page.htm" takes the folder
    /// "page_files" along with everything in it. FOF_WANTNUKEWARNING has Windows ask if it
    /// ever comes to deleting, on top of <see cref="DeleteSink"/> refusing it.
    /// </summary>
    internal const uint Flags =
        0x0004        // FOF_SILENT
        | 0x0010      // FOF_NOCONFIRMATION
        | 0x0040      // FOF_ALLOWUNDO
        | 0x0400      // FOF_NOERRORUI
        | 0x2000      // FOF_NO_CONNECTED_ELEMENTS
        | 0x4000      // FOF_WANTNUKEWARNING
        | 0x00080000  // FOFX_RECYCLEONDELETE
        | 0x20000000; // FOFX_ADDUNDORECORD, so Ctrl+Z in File Explorer brings them back as well

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr context, in Guid kind, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
}

/// <summary>Hears about one file: asked before it goes, told afterwards where it went.</summary>
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
internal sealed class DeleteSink : IFileOperationProgressSink
{
    private const int Ok = 0;
    internal const int Abort = unchecked((int)0x80004004);

    /// <summary>TSF_DELETE_RECYCLE_IF_POSSIBLE. Not set means the file is about to be deleted for good.</summary>
    internal const uint WillRecycle = 0x80;

    private const uint FileSystemPath = 0x80058000;

    /// <summary>Its path inside the Recycle Bin, once it is there.</summary>
    internal string? WentTo { get; private set; }

    public int PreDeleteItem(uint flags, IShellItem item) => (flags & WillRecycle) != 0 ? Ok : Abort;

    public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? created)
    {
        if (result >= 0 && created is not null && created.GetDisplayName(FileSystemPath, out var name) == 0) WentTo = name;
        return Ok;
    }

    public int StartOperations() => Ok;
    public int FinishOperations(int result) => Ok;
    public int PreRenameItem(uint flags, IShellItem item, string? name) => Ok;
    public int PostRenameItem(uint flags, IShellItem item, string? name, int result, IShellItem? created) => Ok;
    public int PreMoveItem(uint flags, IShellItem item, IShellItem to, string? name) => Ok;
    public int PostMoveItem(uint flags, IShellItem item, IShellItem to, string? name, int result, IShellItem? created) => Ok;
    public int PreCopyItem(uint flags, IShellItem item, IShellItem to, string? name) => Ok;
    public int PostCopyItem(uint flags, IShellItem item, IShellItem to, string? name, int result, IShellItem? created) => Ok;
    public int PreNewItem(uint flags, IShellItem to, string? name) => Ok;
    public int PostNewItem(uint flags, IShellItem to, string? name, string? template, uint attributes, int result, IShellItem? created) => Ok;
    public int UpdateProgress(uint total, uint done) => Ok;
    public int ResetTimer() => Ok;
    public int PauseTimer() => Ok;
    public int ResumeTimer() => Ok;
}

[ComImport]
[Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    [PreserveSig] int BindToHandler(IntPtr context, in Guid handler, in Guid kind, out IntPtr result);
    [PreserveSig] int GetParent(out IShellItem parent);
    [PreserveSig] int GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int GetAttributes(uint mask, out uint attributes);
    [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
}

[ComImport]
[Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOperationProgressSink
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? name, int result, IShellItem? created);
    [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name, int result, IShellItem? created);
    [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name, int result, IShellItem? created);
    [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
    [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? created);
    [PreserveSig] int PreNewItem(uint flags, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    [PreserveSig] int PostNewItem(uint flags, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name,
        [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int result, IShellItem? created);
    [PreserveSig] int UpdateProgress(uint total, uint done);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}

[ComImport]
[Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOperation
{
    [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
    [PreserveSig] int Unadvise(uint cookie);
    [PreserveSig] int SetOperationFlags(uint flags);
    [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
    [PreserveSig] int SetProgressDialog(IntPtr dialog);
    [PreserveSig] int SetProperties(IntPtr properties);
    [PreserveSig] int SetOwnerWindow(IntPtr owner);
    [PreserveSig] int ApplyPropertiesToItem(IShellItem item);
    [PreserveSig] int ApplyPropertiesToItems(IntPtr items);
    [PreserveSig] int RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink? sink);
    [PreserveSig] int RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
    [PreserveSig] int MoveItem(IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
    [PreserveSig] int MoveItems(IntPtr items, IShellItem to);
    [PreserveSig] int CopyItem(IShellItem item, IShellItem to, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink? sink);
    [PreserveSig] int CopyItems(IntPtr items, IShellItem to);
    [PreserveSig] int DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
    [PreserveSig] int DeleteItems(IntPtr items);
    [PreserveSig] int NewItem(IShellItem to, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
        [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
    [PreserveSig] int PerformOperations();
    [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
}
