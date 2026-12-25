// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Convert;

/// <summary>
/// A name for a file that another program is going to write, which is ffmpeg. Files written here
/// go through <see cref="OutputFile"/>, which does not show them until they are complete.
/// </summary>
internal static class ImageConversion
{
    /// <summary>
    /// Open the output for writing without ever destroying a file that is already
    /// there. CreateNew is what makes that a promise rather than a hope: File.Exists
    /// followed by a write has a gap in the middle, and the gap is exactly where a
    /// batch converting many files into one folder loses someone's work.
    /// </summary>
    public static FileStream CreateNew(string preferred, out string actual)
    {
        var directory = Path.GetDirectoryName(preferred);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var stem = Path.Combine(
            directory ?? ".", Path.GetFileNameWithoutExtension(preferred));
        var extension = Path.GetExtension(preferred);

        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var candidate = attempt == 0
                ? preferred
                : string.Create(CultureInfo.InvariantCulture, $"{stem} ({attempt}){extension}");

            try
            {
                var stream = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                actual = candidate;
                return stream;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                // Taken. Try the next number.
            }
        }

        throw new NotDoneException(Tr($"a thousand files are already named like {Path.GetFileName(preferred)}"));
    }
}
