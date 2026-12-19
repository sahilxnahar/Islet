// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text;

namespace Islet.Core;

/// <summary>
/// Writes a file in a way that cannot leave half of one behind.
///
/// <c>File.WriteAllText</c> opens the real file and truncates it before writing a
/// byte, so the window between those two things is a window in which the machine
/// losing power leaves an empty file where the user's settings were. The window is
/// small and the loss is total, which is the worst combination to gamble on: the
/// failure never shows up in testing and is unrecoverable when it does.
///
/// Instead: write a temporary file alongside, then ask the filesystem to swap it in.
/// On NTFS that swap is a single metadata operation — it either happened or it did
/// not, and the old file survives until it did.
///
/// This lives in Core because it was not here before. An equivalent was written
/// inside the text replacement module, five other places open-coded their own
/// temp-and-move, and five more did not bother at all — including the game mode
/// restore point, whose entire purpose is to survive a crash.
/// </summary>
public static class AtomicFile
{
    /// <summary>
    /// Writes <paramref name="contents"/> to <paramref name="path"/>, creating the
    /// directory if it is missing.
    /// </summary>
    /// <param name="encoding">
    /// Defaults to UTF-8 with no byte order mark. Pass one with a mark for a file a
    /// spreadsheet will open: Excel guesses the encoding of a CSV without one, and
    /// guesses wrong as soon as the text leaves ASCII.
    /// </param>
    public static void WriteAllText(string path, string contents, Encoding? encoding = null)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var temporary = path + ".tmp";

        // Flushed all the way to the device before the rename. File.WriteAllText does
        // not do this, and without it the rename can be ordered ahead of the data on
        // some file systems — which turns a crash into exactly the empty file this
        // whole dance exists to avoid. Found in the shelf module, which had worked it
        // out independently and written its own; this is the stronger version, so it
        // is the one that belongs here.
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, encoding ?? new UTF8Encoding(false)))
        {
            writer.Write(contents);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        if (!File.Exists(path))
        {
            File.Move(temporary, path);
            return;
        }

        var backup = path + ".bak";

        try
        {
            // The one call that is genuinely atomic, and it keeps the previous
            // version as the backup rather than discarding it.
            File.Replace(temporary, path, backup, ignoreMetadataErrors: true);
            return;
        }
        catch (IOException)
        {
            // Replace refuses across volumes and on some network filesystems.
        }
        catch (PlatformNotSupportedException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        // The fallback is not atomic, so take a copy first: if the move fails after
        // the delete, the backup is the only remaining copy of the file.
        try { File.Copy(path, backup, overwrite: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        File.Delete(path);
        File.Move(temporary, path);
    }
}
