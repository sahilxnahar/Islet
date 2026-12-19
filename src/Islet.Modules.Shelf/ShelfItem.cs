// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Shelf;

/// <summary>
/// One thing sitting on the shelf: a path, and when it was put there.
///
/// A <em>reference</em>, never a copy. Dropping a 4 GB video onto the shelf writes
/// one line of JSON and reads nothing, which is the whole point — a shelf that
/// copied would be a staging folder with extra steps, and the staging folder is
/// what this exists to replace.
///
/// Nothing here touches the disk except <see cref="Exists"/>, and that swallows
/// every failure: a path on a network share that has gone away, a drive that has
/// been unplugged, or a name Windows will not even look at should all read as
/// "missing" rather than throw inside a list that is trying to draw itself.
/// </summary>
public sealed class ShelfItem
{
    public ShelfItem(string path, DateTime addedUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        Path = path;
        AddedUtc = addedUtc;
        Name = NameOf(path);
        Folder = FolderOf(path);
    }

    /// <summary>The full path, as <see cref="Normalise"/> left it.</summary>
    public string Path { get; }

    public DateTime AddedUtc { get; }

    /// <summary>The file or folder name, or the path itself for a drive root.</summary>
    public string Name { get; }

    /// <summary>
    /// Where it came from, which is half of what a shelf is for: three files all
    /// called "report.pdf" are only distinguishable by the folder they came out of.
    /// </summary>
    public string Folder { get; }

    /// <summary>True while the path still leads somewhere. Never throws.</summary>
    public bool Exists
    {
        get
        {
            try
            {
                return File.Exists(Path) || Directory.Exists(Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return false;
            }
        }
    }

    /// <summary>True when the path leads to a folder rather than a file.</summary>
    public bool IsDirectory
    {
        get
        {
            try
            {
                return Directory.Exists(Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return false;
            }
        }
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Puts a dropped path into the one form the shelf stores it in, or returns
    /// null when it is not a path at all.
    ///
    /// Drops arrive from everywhere — Explorer, a file dialog, a terminal that
    /// pasted a quoted path — so quotes and stray whitespace come off, the path is
    /// made absolute, and a trailing separator is dropped so that <c>C:\work</c>
    /// and <c>C:\work\</c> are one entry rather than two. A drive root keeps its
    /// separator, because <c>C:</c> without one means "the current directory on C"
    /// to Windows, which is a different place.
    /// </summary>
    public static string? Normalise(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var text = raw.Trim().Trim('"');
        if (text.Length == 0) return null;

        try
        {
            var full = System.IO.Path.GetFullPath(text);

            if (full.Length > 3 &&
                (full.EndsWith(System.IO.Path.DirectorySeparatorChar) ||
                 full.EndsWith(System.IO.Path.AltDirectorySeparatorChar)))
            {
                full = full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            }

            return full.Length == 0 ? null : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Not a path. A drop carrying rubbish should be ignored, not fatal.
            return null;
        }
    }

    private static string NameOf(string path)
    {
        var name = System.IO.Path.GetFileName(path);

        // A drive root has no file name. Showing an empty row would be worse than
        // showing "C:\".
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private static string FolderOf(string path)
    {
        try
        {
            return System.IO.Path.GetDirectoryName(path) ?? path;
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            return path;
        }
    }
}
