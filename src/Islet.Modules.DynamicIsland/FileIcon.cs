// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// The icon Explorer would show for a file.
///
/// A downloaded file announced with a generic glyph is a line of text; announced
/// with its own icon it is recognisable before it has been read, which is the whole
/// point of something that is on screen for eight seconds. An installer, a PDF and a
/// zip look different at a glance and identical as words.
///
/// SHGetFileInfo against the real path rather than
/// <c>SHGFI_USEFILEATTRIBUTES</c>: the flag means "work it out from the extension
/// alone and do not touch the disk", which is faster and gets an executable's own
/// icon wrong. The file has finished arriving by the time anything here runs, so
/// there is nothing to be gained by not looking at it.
/// </summary>
internal static partial class FileIcon
{
    /// <summary>
    /// The icon, frozen so it can be handed between threads, or null if Windows has
    /// nothing to offer. Never throws: a missing icon is a glyph, not a failure.
    /// </summary>
    internal static ImageSource? For(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;

        var info = default(ShFileInfo);
        var handle = IntPtr.Zero;

        try
        {
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon) == IntPtr.Zero)
                return null;

            handle = info.Icon;
            if (handle == IntPtr.Zero) return null;

            var source = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or IOException or
                                         DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            // CreateBitmapSourceFromHIcon copies the pixels, so the icon handle is
            // ours to destroy — and it has to be. An HICON leaked once per download
            // is a GDI handle leak with a counter on it, and the process has 10,000.
            if (handle != IntPtr.Zero) DestroyIcon(handle);
        }
    }

    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    // DllImport rather than LibraryImport: SHFILEINFO carries two inline fixed-length
    // character buffers, which the source generator will not marshal.
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr icon);
}
