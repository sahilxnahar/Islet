// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;

namespace Islet.Modules.Preview;

/// <summary>
/// The pages of a PDF, drawn one at a time by the part of Windows that Edge once used for it. It
/// draws and nothing else: scripts, links, forms and attached files in the document do nothing.
/// </summary>
internal sealed class PdfPages : IDisposable
{
    private const int WrongPassword = unchecked((int)0x8007052B), MostTall = 8000;

    private readonly LetGoStream _stream;
    private readonly PdfDocument _document;
    private readonly SemaphoreSlim _one = new(1);
    private PdfPainter? _painter;
    private bool _disposed;

    private PdfPages(LetGoStream stream, PdfDocument document) => (_stream, _document) = (stream, document);

    internal int Count => (int)_document.PageCount;

    /// <summary>How tall the first page is for its width. The others are asked when they are drawn.</summary>
    internal double Shape { get; private init; }

    internal static PdfContent Load(Facts facts, CancellationToken stop)
    {
        // Not the token of this load: the pages are read for as long as somebody looks at them.
        var stream = new LetGoStream(facts.Path, CancellationToken.None);
        try
        {
            var document = PdfDocument.LoadFromStreamAsync(stream.AsRandomAccessStream()).AsTask(stop).GetAwaiter().GetResult();
            if (document.PageCount == 0) throw new NotShownException(Tr("There are no pages in this document."));

            using var first = document.GetPage(0);
            var pages = new PdfPages(stream, document) { Shape = Math.Clamp(first.Size.Height / Math.Max(1, first.Size.Width), 0.1, 10) };
            return new PdfContent(pages) { About = Plural(pages.Count, $"{pages.Count} page", $"{pages.Count} pages") };
        }
        catch (Exception ex)
        {
            stream.Dispose();
            if (ex.HResult == WrongPassword) throw new NotShownException(Tr("This document is locked with a password. Open it to type the password."));
            throw;
        }
    }

    /// <summary>One page, so many pixels wide. Away from the thread that draws.</summary>
    internal async Task<BitmapSource?> DrawAsync(int index, int width, CancellationToken stop)
    {
        await _one.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if (_disposed) return null;
            using var page = _document.GetPage((uint)index);
            var tall = page.Size.Height / Math.Max(1, page.Size.Width) * width;

            // A page the shape of a till receipt would otherwise be drawn a hundred thousand pixels long.
            if (tall > MostTall) (width, tall) = ((int)Math.Max(1, width * MostTall / tall), MostTall);

            _painter ??= new PdfPainter();
            return _painter.Draw(page, width, (int)Math.Max(1, tall));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One damaged page of many. The others are still worth looking at.
            return null;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>A page may be half drawn. Whoever draws it finishes first, and nobody waits here for that.</summary>
    public void Dispose() => _ = Task.Run(async () =>
    {
        await _one.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;

            // Now, and not when .NET gets round to it: it holds everything the pages were drawn with.
            ((WinRT.IWinRTObject)_document).NativeObject.Dispose();
            _painter?.Dispose();
            _painter = null;
            _stream.Dispose();
        }
        finally
        {
            _one.Release();
        }
    });
}
