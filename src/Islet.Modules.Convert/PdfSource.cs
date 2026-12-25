// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Modules.Preview;
using Windows.Data.Pdf;

namespace Islet.Modules.Convert;

/// <summary>
/// The pages of a PDF as pictures, one at a time, drawn by Windows with the processor alone. Why
/// not the usual way: see <see cref="PdfPainter"/>, which is the preview's, built into both.
/// </summary>
internal sealed class PdfSource : IDisposable
{
    private const int WrongPassword = unchecked((int)0x8007052B);

    /// <summary>A drawing for a building site at 300 dots to the inch is a billion dots.</summary>
    private const int MostAcross = 10000;

    /// <summary>What Windows measures a page in: 96 to an inch.</summary>
    private const double UnitsPerInch = 96;

    private readonly Stream _file;
    private readonly PdfDocument _document;
    private PdfPainter? _painter;

    private PdfSource(Stream file, PdfDocument document) => (_file, _document) = (file, document);

    internal int Count => (int)_document.PageCount;

    internal static bool Is(string path) => string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    internal static PdfSource Open(string path, CancellationToken stop)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var document = PdfDocument.LoadFromStreamAsync(file.AsRandomAccessStream()).AsTask(stop).GetAwaiter().GetResult();
            if (document.PageCount == 0) throw new NotDoneException(Tr("there are no pages in the document"));
            return new PdfSource(file, document);
        }
        catch (Exception ex) when (ex is not NotDoneException and not OperationCanceledException)
        {
            file.Dispose();
            throw new NotDoneException(ex.HResult == WrongPassword
                ? Tr("the document is locked with a password")
                : Tr("the document is damaged, or is not a PDF"));
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    internal BitmapSource Draw(int index, int dotsPerInch)
    {
        using var page = _document.GetPage((uint)index);
        var scale = Math.Min(dotsPerInch / UnitsPerInch, MostAcross / Math.Max(1, Math.Max(page.Size.Width, page.Size.Height)));
        _painter ??= new PdfPainter();
        var (width, height) = ((int)Math.Max(1, Math.Round(page.Size.Width * scale)), (int)Math.Max(1, Math.Round(page.Size.Height * scale)));
        var drawn = _painter.Draw(page, width, height);

        // Again with the right number of dots to an inch, so that it prints at the size the page has.
        using var dots = Pixels.From(Colours.As(drawn, PixelFormats.Bgr24));
        return dots.Copy(scale * UnitsPerInch, scale * UnitsPerInch);
    }

    public void Dispose()
    {
        // Now, and not when .NET gets round to it: it holds everything the pages were drawn with.
        ((WinRT.IWinRTObject)_document).NativeObject.Dispose();
        _painter?.Dispose();
        _file.Dispose();
    }
}
