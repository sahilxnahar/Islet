// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text;
using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>
/// Reading and writing the one scratchpad file.
///
/// The write is the whole of this class's reason to exist. A scratchpad that saves
/// itself every second or two is writing while the machine is being shut down,
/// while the app is being killed, and while the battery is running out, and
/// <c>File.WriteAllText</c> over the real file truncates it first: lose power in
/// that window and the user's note is an empty file. So the text goes to a
/// temporary file beside it and is then moved into place, which on NTFS is a
/// directory-entry change and cannot leave a half-written note behind. The worst
/// case is a leftover <c>scratchpad.txt.tmp</c> and the previous note intact.
/// </summary>
public static class ScratchpadFile
{
    /// <summary>
    /// UTF-8, no byte-order mark. A BOM would show up as a stray character in
    /// anything that reads the file as plain bytes, and this file is meant to be
    /// readable by everything.
    /// </summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Reads the note, or returns empty for a file that is not there. A file that
    /// cannot be read is reported as empty and logged: the alternative is a module
    /// that refuses to open.
    /// </summary>
    public static string Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"scratchpad: could not read {path}: {ex.Message}");
            return "";
        }
    }

    /// <summary>
    /// Writes the note atomically. Returns false if it could not be written, having
    /// logged why — the caller keeps the text in memory and will try again on the
    /// next tick.
    /// </summary>
    public static bool Write(string path, string text) => Write(path, text, null);

    /// <summary>
    /// The same write, with a seam between the two halves.
    ///
    /// <paramref name="betweenWriteAndMove"/> runs after the temporary file is on
    /// disk and before it is moved into place. Nothing in the app passes anything
    /// here; the checks pass a callback that kills the process, which is the only
    /// honest way to prove that a write interrupted at its worst moment leaves the
    /// previous note whole.
    /// </summary>
    internal static bool Write(string path, string text, Action? betweenWriteAndMove)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);

        var temp = path + ".tmp";

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            // Flushed all the way to the device before the move. Without this the
            // move can be ordered ahead of the data on some file systems, which
            // would turn a crash into exactly the empty file this exists to avoid.
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(text);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            betweenWriteAndMove?.Invoke();

            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"scratchpad: could not save {path}: {ex.Message}");
            return false;
        }
    }
}
