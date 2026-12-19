// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Islet.Modules.Shelf.Tests;

/// <summary>
/// Hands the shelf's real drag-out payload to Explorer's own drop handler for a
/// folder, and watches what it does with it.
///
/// This is not a simulation of Explorer. <c>SHBindToObject</c> asking a folder for
/// <c>IID_IDropTarget</c> returns the very object Explorer uses when you drop
/// files into one of its windows, and the data object is the one
/// <see cref="ShelfWindow.BuildDropData"/> builds for a real drag. So a move here
/// is the same move, performed by the same code in the shell, as a move made with
/// the mouse.
///
/// It is kept out of the ordinary run and behind <c>--shell-drop</c>, because
/// unlike everything else in these checks it reaches into the live shell, really
/// moves files about, and can put a progress window on screen. The folders it
/// works in are still throwaway ones under %TEMP%.
/// </summary>
internal static partial class ShellDrop
{
    private const int DropEffectNone = 0;
    private const int DropEffectCopy = 1;
    private const int DropEffectMove = 2;
    private const int MkLeftButton = 0x0001;

    /// <summary>What a drop did, as far as the file system is concerned.</summary>
    internal sealed record Outcome(int Effect, bool Arrived, bool SourceGone, string Note);

    /// <summary>
    /// Drops <paramref name="paths"/> into <paramref name="destination"/> through
    /// the shell, asking for <paramref name="wanted"/> — move or copy.
    /// </summary>
    internal static Outcome Drop(string[] paths, string destination, int wanted)
    {
        var data = ShelfWindow.BuildDropData(paths);

        if (data is not IDataObject com)
        {
            return new Outcome(DropEffectNone, false, false, "the payload is not a COM data object");
        }

        var pidl = nint.Zero;
        var desktopPtr = nint.Zero;
        var folderPtr = nint.Zero;
        var targetPtr = nint.Zero;

        try
        {
            var parsed = SHParseDisplayName(destination, nint.Zero, out pidl, 0, out _);
            if (parsed != 0) return new Outcome(DropEffectNone, false, false, $"SHParseDisplayName: 0x{parsed:X8}");

            // The route the shell itself takes: bind the folder's id list to an
            // IShellFolder, then ask that folder for its view object. Asking
            // SHBindToObject for IID_IDropTarget straight off answers E_NOINTERFACE
            // — a folder's drop target comes from CreateViewObject, not from the
            // bind.
            var gotDesktop = SHGetDesktopFolder(out desktopPtr);
            if (gotDesktop != 0 || Marshal.GetObjectForIUnknown(desktopPtr) is not IShellFolder desktop)
            {
                return new Outcome(DropEffectNone, false, false, $"SHGetDesktopFolder: 0x{gotDesktop:X8}");
            }

            var folderIid = new Guid("000214E6-0000-0000-C000-000000000046"); // IID_IShellFolder
            var bound = desktop.BindToObject(pidl, nint.Zero, ref folderIid, out folderPtr);
            if (bound != 0 || folderPtr == nint.Zero ||
                Marshal.GetObjectForIUnknown(folderPtr) is not IShellFolder folder)
            {
                return new Outcome(DropEffectNone, false, false, $"BindToObject: 0x{bound:X8}");
            }

            var dropIid = new Guid("00000122-0000-0000-C000-000000000046"); // IID_IDropTarget
            var made = folder.CreateViewObject(nint.Zero, ref dropIid, out targetPtr);
            if (made != 0 || targetPtr == nint.Zero ||
                Marshal.GetObjectForIUnknown(targetPtr) is not IDropTarget target)
            {
                return new Outcome(DropEffectNone, false, false, $"CreateViewObject: 0x{made:X8}");
            }

            var where = new PointL { X = 0, Y = 0 };
            var effect = wanted;

            // The same three calls the shell makes while a drag is over a folder
            // window, in the same order, with the left button down.
            var entered = target.DragEnter(com, MkLeftButton, where, ref effect);
            if (entered != 0) return new Outcome(DropEffectNone, false, false, $"DragEnter: 0x{entered:X8}");

            effect = wanted;
            target.DragOver(MkLeftButton, where, ref effect);

            effect = wanted;
            var dropped = target.Drop(com, MkLeftButton, where, ref effect);
            if (dropped != 0) return new Outcome(DropEffectNone, false, false, $"Drop: 0x{dropped:X8}");

            // The shell may finish the operation on another thread, so the answer
            // is the file system rather than the return value — which is the right
            // thing to look at anyway.
            var arrived = WaitFor(() => paths.All(p => File.Exists(Path.Combine(destination, Path.GetFileName(p)))));
            var sourceGone = WaitFor(() => paths.All(p => !File.Exists(p)), onlyIf: wanted == DropEffectMove);

            return new Outcome(effect, arrived, sourceGone, "");
        }
        finally
        {
            if (targetPtr != nint.Zero) Marshal.Release(targetPtr);
            if (folderPtr != nint.Zero) Marshal.Release(folderPtr);
            if (desktopPtr != nint.Zero) Marshal.Release(desktopPtr);
            if (pidl != nint.Zero) CoTaskMemFree(pidl);
        }
    }

    private static bool WaitFor(Func<bool> condition, bool onlyIf = true)
    {
        if (!onlyIf) return condition();

        for (var i = 0; i < 100; i++)
        {
            if (condition()) return true;
            Thread.Sleep(100);
        }

        return condition();
    }

    // ------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct PointL
    {
        public int X;
        public int Y;
    }

    [ComImport]
    [Guid("00000122-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        [PreserveSig]
        int DragEnter([MarshalAs(UnmanagedType.Interface)] IDataObject data, int keyState, PointL point, ref int effect);

        [PreserveSig]
        int DragOver(int keyState, PointL point, ref int effect);

        [PreserveSig]
        int DragLeave();

        [PreserveSig]
        int Drop([MarshalAs(UnmanagedType.Interface)] IDataObject data, int keyState, PointL point, ref int effect);
    }

    /// <summary>
    /// As much of IShellFolder as is needed to reach a folder's drop target. The
    /// methods before <c>CreateViewObject</c> are declared only to put it at the
    /// right place in the vtable; nothing calls them, so their arguments are
    /// pointer-sized placeholders.
    /// </summary>
    [ComImport]
    [Guid("000214E6-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig]
        int ParseDisplayName(nint owner, nint context, nint name, out uint eaten, out nint pidl, ref uint attributes);

        [PreserveSig]
        int EnumObjects(nint owner, int flags, out nint enumerator);

        [PreserveSig]
        int BindToObject(nint pidl, nint context, ref Guid iid, out nint result);

        [PreserveSig]
        int BindToStorage(nint pidl, nint context, ref Guid iid, out nint result);

        [PreserveSig]
        int CompareIDs(nint parameter, nint first, nint second);

        [PreserveSig]
        int CreateViewObject(nint owner, ref Guid iid, out nint result);
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(
        string name, nint bindContext, out nint pidl, uint attributesIn, out uint attributesOut);

    [LibraryImport("shell32.dll")]
    private static partial int SHGetDesktopFolder(out nint folder);

    [LibraryImport("ole32.dll")]
    private static partial void CoTaskMemFree(nint memory);
}
