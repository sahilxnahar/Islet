// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Convert;

/// <summary>A new file, which is there whole or not at all, and never in place of another one.</summary>
internal static class OutputFile
{
    /// <summary>The longest name Windows allows, with room left for " (999)".</summary>
    private const int LongestName = 255 - 6;

    /// <summary>
    /// Writes under a name nobody would take for a finished file, and gives it the real one when
    /// it is complete. Stopping, a full disk or a picture that breaks off halfway leaves nothing.
    /// </summary>
    internal static string Save(string folder, string stem, string extension, Action<FileStream> write, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);

        var unfinished = Path.Combine(folder, "~islet-" + Guid.NewGuid().ToString("N")[..12] + ".tmp");
        try
        {
            using (var to = new FileStream(unfinished, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            {
                write(to);
            }

            stop.ThrowIfCancellationRequested();

            stem = Shorten(stem, LongestName - extension.Length);
            for (var attempt = 0; attempt < 1000; attempt++)
            {
                var name = attempt == 0 ? stem : string.Create(CultureInfo.InvariantCulture, $"{stem} ({attempt})");
                var wanted = Path.Combine(folder, name + extension);
                try
                {
                    // Refuses when the name is taken, in the same moment as it would take it.
                    File.Move(unfinished, wanted, overwrite: false);
                    return wanted;
                }
                catch (IOException) when (File.Exists(wanted) || Directory.Exists(wanted))
                {
                    // Taken. The next number.
                }
            }

            throw new NotDoneException(Tr($"a thousand files are already named like {stem}"));
        }
        catch
        {
            Remove(unfinished);
            throw;
        }
    }

    /// <summary>Not in the middle of a character that takes two places, such as an emoji.</summary>
    private static string Shorten(string stem, int longest)
    {
        if (stem.Length <= longest) return stem;
        if (char.IsHighSurrogate(stem[longest - 1])) longest--;
        return stem[..longest].TrimEnd(' ', '.');
    }

    private static void Remove(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Write($"convert: an unfinished file could not be removed ({ex.GetType().Name})");
        }
    }
}
