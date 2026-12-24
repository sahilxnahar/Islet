// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Capture;

/// <summary>What a screenshot is saved as. The names go in the settings file.</summary>
internal enum PictureFormat
{
    Png = 0,
    Jpeg = 1,
}

internal static class PictureFile
{
    /// <summary>High enough that small text keeps its edges.</summary>
    private const int JpegQuality = 92;

    /// <summary>
    /// Writes a new file and never replaces one. Returns its path. Only the picture goes in:
    /// no thumbnail, no name of the program or the window, no account.
    /// </summary>
    internal static string Save(BitmapSource picture, string folder, PictureFormat format, DateTime when)
    {
        Directory.CreateDirectory(folder);

        BitmapEncoder encoder = format == PictureFormat.Jpeg
            ? new JpegBitmapEncoder { QualityLevel = JpegQuality }
            : new PngBitmapEncoder();

        // Whole copies of the pixels, so that no metadata or thumbnail can come along.
        encoder.Frames.Add(BitmapFrame.Create(picture, null, null, null));

        var name = when.ToString("'Screenshot' yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
        var ending = format == PictureFormat.Jpeg ? ".jpg" : ".png";

        for (var copy = 1; ; copy++)
        {
            var path = Path.Combine(
                folder, copy == 1 ? name + ending : string.Create(CultureInfo.InvariantCulture, $"{name} ({copy}){ending}"));

            if (File.Exists(path)) continue;

            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                encoder.Save(stream);
                return path;
            }
            catch (IOException) when (File.Exists(path) && new FileInfo(path).Length > 0 && copy < 100)
            {
                // Something else took the name in between.
            }
        }
    }

}
