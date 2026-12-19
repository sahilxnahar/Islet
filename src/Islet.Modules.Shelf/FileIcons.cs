// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>
/// The icon Windows would show for a path, cached by file type.
///
/// Asked by <em>extension</em> rather than by path wherever it can be, with
/// SHGFI_USEFILEATTRIBUTES, which means the shell answers from its association
/// table without opening the file. That matters twice over: the shelf is meant to
/// cost nothing for a 4 GB video, and a path on a network share that has gone away
/// would otherwise block the list for as long as the share takes to time out.
///
/// The exceptions are the handful of types whose icon really is inside the file —
/// programs, shortcuts, icons themselves. Those are asked for by path, and a
/// failure there falls back to the generic answer.
/// </summary>
internal static partial class FileIcons
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint FileAttributeDirectory = 0x00000010;

    private static readonly Dictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock Gate = new();

    /// <summary>
    /// Types that carry their own icon, so asking by extension would show the
    /// wrong one — every program would get the same generic window.
    /// </summary>
    private static readonly HashSet<string> OwnIcon =
        new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".cur", ".ani", ".url", ".msc", ".scr" };

    /// <summary>
    /// The icon for a path, or null when the shell would not give one. Never
    /// throws, and never opens the file unless its type demands it.
    /// </summary>
    public static BitmapSource? For(string path, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        var extension = SafeExtension(path);
        var byPath = !isDirectory && OwnIcon.Contains(extension);
        var key = isDirectory ? "\\folder" : byPath ? path : extension.Length == 0 ? "\\file" : extension;

        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }

        var icon = Load(path, extension, isDirectory, byPath);

        lock (Gate)
        {
            // A per-path entry for every program ever shelved would grow without
            // bound over a long session; the type-keyed entries are a few dozen.
            if (byPath && Cache.Count > 200) Cache.Clear();
            Cache[key] = icon;
        }

        return icon;
    }

    private static BitmapSource? Load(string path, string extension, bool isDirectory, bool byPath)
    {
        var info = default(ShFileInfo);
        var flags = ShgfiIcon | ShgfiLargeIcon;
        string query;
        uint attributes;

        if (byPath)
        {
            query = path;
            attributes = FileAttributeNormal;
        }
        else
        {
            flags |= ShgfiUseFileAttributes;
            attributes = isDirectory ? FileAttributeDirectory : FileAttributeNormal;

            // A name that need not exist. The shell only looks at its extension.
            query = isDirectory ? "folder" : "file" + extension;
        }

        nint handle;
        try
        {
            handle = SHGetFileInfo(query, attributes, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), flags);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write($"shelf: the shell would not give an icon: {ex.Message}");
            return null;
        }

        if (handle == 0 || info.HIcon == 0) return null;

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                info.HIcon,
                System.Windows.Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());

            // Frozen so the list can draw it from any thread and WPF need not
            // keep a change notification alive for something that never changes.
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is ArgumentException or COMException)
        {
            return null;
        }
        finally
        {
            DestroyIcon(info.HIcon);
        }
    }

    private static string SafeExtension(string path)
    {
        try
        {
            return Path.GetExtension(path);
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// SHFILEINFOW. The two name buffers are not read here, but the structure has
    /// to be the size the shell expects or it refuses the call, so they are
    /// declared as inline arrays — which also keeps the whole thing blittable, as
    /// the LibraryImport generator requires.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ShFileInfo
    {
        public nint HIcon;
        public int IIcon;
        public uint DwAttributes;
        public fixed char SzDisplayName[260];
        public fixed char SzTypeName[80];
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHGetFileInfoW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SHGetFileInfo(
        string path, uint fileAttributes, ref ShFileInfo info, uint sizeOfInfo, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);
}
