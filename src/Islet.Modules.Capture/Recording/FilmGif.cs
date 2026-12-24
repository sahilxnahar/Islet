// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Capture.Recording;

/// <summary>Saves a short part of a recording as an animated GIF.</summary>
internal static class FilmGif
{
    /// <summary>A GIF is ten times the size of the film it came from, and more.</summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    /// <summary>Twelve and a half pictures a second. A GIF counts in hundredths, so thirty is not to be had.</summary>
    internal const int Step = 8;

    internal static readonly int[] Widths = [480, 720, 1080];

    /// <summary>False if it could not be done. Nothing is left behind then.</summary>
    internal static bool Save(string from, string to, TimeSpan start, TimeSpan end, int width, Action<double>? progress, CancellationToken cancel)
    {
        var done = false;
        try
        {
            using var film = FilmReader.Open(from, width);
            film.SeekTo(start);
            using (var file = new BufferedStream(new FileStream(to, FileMode.CreateNew, FileAccess.Write), 1 << 16))
            using (var gif = new GifWriter(file, film.Width, film.Height))
            {
                Write(film, gif, start, end, progress, cancel);
                done = gif.Frames > 0 && !cancel.IsCancellationRequested;
            }
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
        {
            done = false;
            Log.Write($"capture: a GIF could not be made (0x{ex.HResult:X8})");
        }

        if (!done) RecordingFile.Discard(to);
        return done;
    }

    private static void Write(FilmReader film, GifWriter gif, TimeSpan start, TimeSpan end, Action<double>? progress, CancellationToken cancel)
    {
        var step = TimeSpan.FromMilliseconds(Step * 10);
        var at = start;
        Pixels? showing = null;

        while (!cancel.IsCancellationRequested && at < end)
        {
            var next = film.Next();
            while (showing is not null && at < end && (next is null || next.Value.Time > at))
            {
                gif.Add(showing, Step);
                at += step;
                if (next is null) return;
            }

            if (next is null) return;
            showing = next.Value.Picture;
            progress?.Invoke(Math.Clamp((at - start) / (end - start), 0, 1));
        }
    }
}
