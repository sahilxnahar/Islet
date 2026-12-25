// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

// Not translated: this is what a PDF is written in.

using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Islet.Modules.Convert;

/// <summary>A picture as a PDF keeps it.</summary>
/// <param name="IsJpeg">A whole JPEG. Otherwise rows of dots, squeezed.</param>
/// <param name="IsGrey">One number a dot, not three.</param>
internal sealed record PdfPicture(int Width, int Height, bool IsJpeg, bool IsGrey, byte[]? Profile, Orientation Orientation, Action<Stream> Write);

/// <summary>
/// Writes a PDF with a picture on every page, straight into the file.
///
/// A PDF is a row of numbered objects and, at the end, a list of where each one begins. Each page
/// is finished before the next begins, so a thousand photos take no more memory than one.
/// Names, dates and the name of the computer, which PDF programs like to write in, are left out.
/// </summary>
internal sealed class PdfWriter
{
    private const int Catalogue = 1, Pages = 2;

    private readonly Stream _to;
    private readonly List<long> _places = [0, 0, 0];
    private readonly List<int> _pages = [];

    /// <summary>The same phone puts the same profile in every photo. It is written once.</summary>
    private readonly Dictionary<string, int> _profiles = [];

    internal PdfWriter(Stream to)
    {
        _to = to;
        Say("%PDF-1.7\n");

        // Four odd letters, so that programs that carry files know this is not text.
        _to.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
    }

    internal int PageCount => _pages.Count;

    internal void Add(PdfPicture picture, PdfPage page)
    {
        var profile = picture.Profile is { } bytes ? ProfileOf(bytes, picture.IsGrey) : 0;
        var colours = profile > 0 ? $"[/ICCBased {profile} 0 R]" : picture.IsGrey ? "/DeviceGray" : "/DeviceRGB";

        var image = NewObject();
        var length = image + 1;
        Say($"<</Type/XObject/Subtype/Image/Width {picture.Width}/Height {picture.Height}/BitsPerComponent 8/ColorSpace{colours}");
        Say(picture.IsJpeg
            ? "/Filter/DCTDecode"
            : $"/Filter/FlateDecode/DecodeParms<</Predictor 15/Colors {(picture.IsGrey ? 1 : 3)}/Columns {picture.Width}>>");
        var written = Body($"/Length {length} 0 R>>", picture.Write);

        // How long it is, is known only now, so it has an object of its own.
        _ = NewObject();
        Say($"{written}\nendobj\n");

        var drawing = Encoding.ASCII.GetBytes($"q {page.Matrix(picture)} cm /P Do Q");
        var content = NewObject();
        _ = Body($"<</Length {drawing.Length}>>", to => to.Write(drawing));

        _pages.Add(NewObject());
        Say($"<</Type/Page/Parent {Pages} 0 R/MediaBox[0 0 {Number(page.Width)} {Number(page.Height)}]/Resources<</XObject<</P {image} 0 R>>>>/Contents {content} 0 R>>\nendobj\n");
    }

    /// <summary>The list at the end. Without it this is not a PDF.</summary>
    internal void Finish()
    {
        _places[Catalogue] = _to.Position;
        Say($"{Catalogue} 0 obj\n<</Type/Catalog/Pages {Pages} 0 R>>\nendobj\n");
        _places[Pages] = _to.Position;
        Say($"{Pages} 0 obj\n<</Type/Pages/Count {_pages.Count}/Kids[{string.Join(' ', _pages.Select(static p => $"{p} 0 R"))}]>>\nendobj\n");

        var list = _to.Position;
        Say($"xref\n0 {_places.Count}\n0000000000 65535 f \n");
        foreach (var place in _places.Skip(1)) Say($"{place:0000000000} 00000 n \n");
        Say($"trailer\n<</Size {_places.Count}/Root {Catalogue} 0 R>>\nstartxref\n{list}\n%%EOF\n");
    }

    private int ProfileOf(byte[] profile, bool isGrey)
    {
        var name = System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(profile));
        if (_profiles.TryGetValue(name, out var known)) return known;

        using var squeezed = new MemoryStream();
        using (var squeeze = new ZLibStream(squeezed, CompressionLevel.Optimal, leaveOpen: true)) squeeze.Write(profile);

        var number = NewObject();
        _ = Body($"<</N {(isGrey ? 1 : 3)}/Filter/FlateDecode/Length {squeezed.Length}>>", squeezed.WriteTo);
        return _profiles[name] = number;
    }

    private int NewObject()
    {
        _places.Add(_to.Position);
        Say($"{_places.Count - 1} 0 obj\n");
        return _places.Count - 1;
    }

    private long Body(string about, Action<Stream> write)
    {
        Say(about + "\nstream\n");
        var start = _to.Position;
        write(_to);
        var length = _to.Position - start;
        Say("\nendstream\nendobj\n");
        return length;
    }

    /// <summary>Not translated: this is the file, and its numbers have a point in every country.</summary>
    private void Say(FormattableString text) => _to.Write(Encoding.ASCII.GetBytes(text.ToString(CultureInfo.InvariantCulture)));

    private void Say(string text) => _to.Write(Encoding.ASCII.GetBytes(text));

    internal static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}

internal enum PaperSize { A4, Letter, LikeThePicture }

/// <summary>A page and where the picture goes on it. In points, 72 to an inch.</summary>
internal sealed record PdfPage(double Width, double Height, double Margin)
{
    private const double LongA4 = 841.89;

    /// <param name="width">Of the picture as it is seen.</param>
    /// <param name="height">The same.</param>
    /// <param name="paper">Turned to lie the way the picture does.</param>
    /// <param name="margin">In points.</param>
    internal static PdfPage For(int width, int height, PaperSize paper, double margin)
    {
        if (paper == PaperSize.LikeThePicture)
        {
            // No longer than a sheet of A4, whatever the number of dots: a photo from a phone would
            // otherwise be a poster of a metre and a half.
            var scale = Math.Min(1, (LongA4 - (2 * margin)) / Math.Max(width, height));
            return new PdfPage(Math.Max(3, width * scale) + (2 * margin), Math.Max(3, height * scale) + (2 * margin), margin);
        }

        var (shorter, longer) = paper == PaperSize.A4 ? (595.28, LongA4) : (612, 792);
        return width > height ? new PdfPage(longer, shorter, margin) : new PdfPage(shorter, longer, margin);
    }

    /// <summary>
    /// How the picture is laid on the page: as large as the margins allow, in the middle, and the
    /// right way up. A picture of few dots is not blown up past one of them to a point.
    /// </summary>
    internal string Matrix(PdfPicture picture)
    {
        var how = picture.Orientation;
        var (seenWidth, seenHeight) = how.Swap ? (picture.Height, picture.Width) : (picture.Width, picture.Height);
        var scale = Math.Min(1, Math.Min((Width - (2 * Margin)) / seenWidth, (Height - (2 * Margin)) / seenHeight));
        var (wide, high) = (seenWidth * scale, seenHeight * scale);
        var (left, bottom) = ((Width - wide) / 2, (Height - high) / 2);

        // A PDF draws a picture into the square from 0,0 to 1,1, with its first row at the top.
        // Where that square's corner, right side and upper side go is all that has to be said.
        (double X, double Y) Place(double u, double v)
        {
            var (across, down) = how.Swap ? (1 - v, u) : (u, 1 - v);
            if (how.FlipX) across = 1 - across;
            if (how.FlipY) down = 1 - down;
            return (left + (across * wide), bottom + ((1 - down) * high));
        }

        var (corner, right, top) = (Place(0, 0), Place(1, 0), Place(0, 1));
        return string.Join(' ', new[] { right.X - corner.X, right.Y - corner.Y, top.X - corner.X, top.Y - corner.Y, corner.X, corner.Y }.Select(PdfWriter.Number));
    }
}
