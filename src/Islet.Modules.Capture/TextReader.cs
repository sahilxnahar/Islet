// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Islet.Modules.Capture;

/// <summary>A language text can be recognised in.</summary>
internal sealed record ReadingLanguage(string Tag, string Name)
{
    /// <summary>What a list shows for a choice, and what a screen reader says.</summary>
    public override string ToString() => Name;
}

/// <summary>What was recognised.</summary>
/// <param name="Tag">The language it was read in.</param>
internal sealed record Reading(IReadOnlyList<ReadLine> Lines, string Tag, bool RightToLeft)
{
    internal string ToText(bool keepBreaks) => TextFlow.Join(Lines, keepBreaks, RightToLeft);
}

/// <summary>
/// Windows' own text recognition, which works on this computer and sends nothing anywhere.
///
/// <see cref="Installed"/> does not touch WinRT, so opening the settings page costs nothing.
/// Everything else here does, and nothing calls it until somebody asks for text.
/// </summary>
internal static class TextReader
{
    /// <summary>How much larger a picture is made before it is read.</summary>
    internal const double Enlarge = 3;

    /// <summary>
    /// The languages Windows has recognition for, by looking at the files it keeps for each.
    /// The engine would say the same, at the cost of loading it.
    /// </summary>
    internal static IReadOnlyList<ReadingLanguage> Installed()
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "OCR");
            return Directory.Exists(folder)
                ? [.. Directory.EnumerateDirectories(folder).Select(f => Describe(Path.GetFileName(f))).OfType<ReadingLanguage>().OrderBy(l => l.Name, StringComparer.CurrentCulture)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"capture: the recognition languages could not be listed ({ex.GetType().Name})");
            return [];
        }
    }

    internal static ReadingLanguage? Describe(string tag)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(tag, predefinedOnly: true);
            return new ReadingLanguage(culture.Name, culture.DisplayName);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a picture. Null when Windows has no recognition for the language, or for any
    /// language at all when <paramref name="language"/> is empty. Runs off the UI thread.
    /// </summary>
    internal static Task<Reading?> ReadAsync(Pixels picture, string language, double enlarge = Enlarge) =>
        Task.Run(() => Read(picture, language, enlarge));

    // Kept out of line, so that the WinRT types are loaded when this runs and not when
    // something that mentions it is compiled.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<Reading?> Read(Pixels picture, string language, double enlarge)
    {
        var engine = string.IsNullOrEmpty(language)
            ? OcrEngine.TryCreateFromUserProfileLanguages()
            : Language.IsWellFormed(language) ? OcrEngine.TryCreateFromLanguage(new Language(language)) : null;

        if (engine is null) return null;

        var prepared = Prepare(picture, (int)OcrEngine.MaxImageDimension, enlarge);

        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
            prepared.Data.AsBuffer(), BitmapPixelFormat.Bgra8, prepared.Width, prepared.Height, BitmapAlphaMode.Premultiplied);

        var result = await engine.RecognizeAsync(bitmap).AsTask().ConfigureAwait(false);

        var lines = new List<ReadLine>();
        foreach (var line in result.Lines)
        {
            var words = new List<ReadWord>();
            foreach (var word in line.Words)
            {
                var box = word.BoundingRect;
                words.Add(new ReadWord(word.Text, box.X, box.Y, box.Width, box.Height));
            }

            if (words.Count > 0) lines.Add(new ReadLine(words));
        }

        var used = engine.RecognizerLanguage;
        return new Reading(lines, used.LanguageTag, used.LayoutDirection == LanguageLayoutDirection.Rtl);
    }

    /// <summary>
    /// Enlarges the picture and gives it an edge. The recogniser was made for photographs of
    /// print, where letters are bigger than on a screen, and it misses text that touches the
    /// side of the picture, which is where somebody dragging closely puts it.
    /// </summary>
    internal static Pixels Prepare(Pixels picture, int limit, double enlarge = Enlarge)
    {
        const int Edge = 24;

        var room = Math.Min(
            (limit - (2.0 * Edge)) / picture.Width,
            (limit - (2.0 * Edge)) / picture.Height);
        var scale = Math.Min(enlarge, room);

        // A whole screen at three times the size is a hundred megabytes, for text that is
        // mostly large enough already.
        var most = 12_000_000.0 / ((double)picture.Width * picture.Height);
        scale = Math.Min(scale, Math.Max(1, Math.Sqrt(most)));

        var enlarged = Pixels.From(new TransformedBitmap(picture.ToBitmap(), new ScaleTransform(scale, scale)));

        var framed = Pixels.Blank(enlarged.Width + (2 * Edge), enlarged.Height + (2 * Edge));
        framed.Fill(new ScreenRect(0, 0, framed.Width, framed.Height), EdgeColour(picture));
        for (var y = 0; y < enlarged.Height; y++)
            Array.Copy(enlarged.Data, y * enlarged.Stride, framed.Data, ((y + Edge) * framed.Stride) + (Edge * 4), enlarged.Stride);

        return framed;
    }

    /// <summary>The commonest colour round the outside, which is nearly always the background.</summary>
    private static Rgb EdgeColour(Pixels picture)
    {
        var counts = new Dictionary<Rgb, int>();

        for (var x = 0; x < picture.Width; x++)
        {
            Count(picture.At(x, 0));
            Count(picture.At(x, picture.Height - 1));
        }

        for (var y = 0; y < picture.Height; y++)
        {
            Count(picture.At(0, y));
            Count(picture.At(picture.Width - 1, y));
        }

        return counts.MaxBy(c => c.Value).Key;

        void Count(Rgb colour) => counts[colour] = counts.GetValueOrDefault(colour) + 1;
    }
}
