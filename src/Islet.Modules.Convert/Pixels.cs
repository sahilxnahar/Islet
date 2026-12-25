// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>
/// The dots of one picture, in memory that is given back the moment it is done with.
///
/// WPF's own bitmaps are given back whenever .NET next tidies up, and it does not know that the
/// small object it is looking at holds a hundred megabytes. In a batch that is the difference
/// between one picture in memory and twenty.
/// </summary>
internal sealed unsafe class Pixels : IDisposable
{
    /// <summary>More than this for one picture and a laptop starts to stand still.</summary>
    private const long MostBytes = 1L << 30;

    private byte* _at;

    internal Pixels(int width, int height, PixelFormat format, double dpiX, double dpiY)
    {
        (Width, Height, Format, DpiX, DpiY) = (width, height, format, dpiX, dpiY);
        Step = format.BitsPerPixel / 8;

        // Rows start at a multiple of four, as everything in Windows that reads them expects.
        var stride = ((long)width * Step + 3) & ~3L;
        var size = stride * height;
        if (size > MostBytes) throw new NotDoneException(Tr($"the picture is too large to change ({width} x {height})"));

        Stride = (int)stride;
        Size = (int)size;
        _at = (byte*)NativeMemory.Alloc((nuint)size);
    }

    internal int Width { get; }

    internal int Height { get; }

    internal PixelFormat Format { get; }

    internal double DpiX { get; }

    internal double DpiY { get; }

    /// <summary>Bytes from one dot to the next.</summary>
    internal int Step { get; }

    internal int Stride { get; }

    private int Size { get; }

    internal byte* Row(int y)
    {
        ObjectDisposedException.ThrowIf(_at is null, this);
        return _at + ((long)y * Stride);
    }

    internal Span<byte> RowBytes(int y) => new(Row(y), Width * Step);

    /// <summary>All of a picture, read once from beginning to end.</summary>
    internal static Pixels From(BitmapSource picture)
    {
        var pixels = new Pixels(picture.PixelWidth, picture.PixelHeight, picture.Format, picture.DpiX, picture.DpiY);
        try
        {
            picture.CopyPixels(new Int32Rect(0, 0, pixels.Width, pixels.Height), (IntPtr)pixels._at, pixels.Size, pixels.Stride);
            return pixels;
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    internal Pixels Turned(Orientation how)
    {
        var (wide, high) = how.Swap ? (Height, Width) : (Width, Height);
        var turned = new Pixels(wide, high, Format, how.Swap ? DpiY : DpiX, how.Swap ? DpiX : DpiY);

        // In squares, because walking down a column of a large picture misses the processor's
        // cache at every dot. This is about five times quicker for a photo.
        const int Tile = 64;
        for (var top = 0; top < high; top += Tile)
        {
            for (var left = 0; left < wide; left += Tile)
            {
                for (var y = top; y < Math.Min(high, top + Tile); y++)
                {
                    var to = turned.Row(y) + ((long)left * Step);
                    var seenY = how.FlipY ? high - 1 - y : y;
                    for (var x = left; x < Math.Min(wide, left + Tile); x++, to += Step)
                    {
                        var seenX = how.FlipX ? wide - 1 - x : x;
                        var from = how.Swap ? _at + ((long)seenX * Stride) + ((long)seenY * Step) : _at + ((long)seenY * Stride) + ((long)seenX * Step);
                        for (var i = 0; i < Step; i++) to[i] = from[i];
                    }
                }
            }
        }

        return turned;
    }

    /// <summary>White behind whatever can be seen through. Only for four bytes a dot, the last of them the alpha.</summary>
    internal void PutOnWhite()
    {
        for (var y = 0; y < Height; y++)
        {
            var at = Row(y);
            for (var x = 0; x < Width; x++, at += 4)
            {
                var alpha = at[3];
                if (alpha == 255) continue;
                for (var i = 0; i < 3; i++) at[i] = (byte)(((at[i] * alpha) + (255 * (255 - alpha)) + 127) / 255);
                at[3] = 255;
            }
        }
    }

    /// <summary>A copy that WPF looks after, for showing or for after this is gone.</summary>
    internal BitmapSource Copy(double dpiX, double dpiY)
    {
        ObjectDisposedException.ThrowIf(_at is null, this);
        var copy = BitmapSource.Create(Width, Height, dpiX, dpiY, Format, null, (IntPtr)_at, Size, Stride);
        copy.Freeze();
        return copy;
    }

    /// <summary>For WPF to read. Good for as long as this is.</summary>
    internal BitmapSource AsSource() => new Window(this);

    public void Dispose()
    {
        NativeMemory.Free(_at);
        _at = null;
    }

    /// <summary>
    /// Lets WPF read the dots where they are. Its own ways of wrapping memory either make a second
    /// copy or forget how many dots there are to an inch, which a printer goes by.
    /// </summary>
    private sealed class Window(Pixels? of) : BitmapSource
    {
        private Pixels Of => of ?? throw new InvalidOperationException();

        public override PixelFormat Format => Of.Format;

        public override int PixelWidth => Of.Width;

        public override int PixelHeight => Of.Height;

        public override double DpiX => Of.DpiX;

        public override double DpiY => Of.DpiY;

        public override double Width => PixelWidth * 96 / DpiX;

        public override double Height => PixelHeight * 96 / DpiY;

        public override BitmapPalette? Palette => null;

        public override bool IsDownloading => false;

        // Nothing here is ever downloaded, so nobody is ever told that it was.
#pragma warning disable CS0067
        public override event EventHandler? DownloadCompleted;

        public override event EventHandler<DownloadProgressEventArgs>? DownloadProgress;

        public override event EventHandler<ExceptionEventArgs>? DownloadFailed;

        public override event EventHandler<ExceptionEventArgs>? DecodeFailed;
#pragma warning restore CS0067

        public override void CopyPixels(Int32Rect part, Array pixels, int stride, int offset)
        {
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                CopyPixels(part, handle.AddrOfPinnedObject() + offset, Buffer.ByteLength(pixels) - offset, stride);
            }
            finally
            {
                handle.Free();
            }
        }

        public override void CopyPixels(Array pixels, int stride, int offset) => CopyPixels(Int32Rect.Empty, pixels, stride, offset);

        public override void CopyPixels(Int32Rect part, IntPtr buffer, int bufferSize, int stride)
        {
            if (part.IsEmpty) part = new Int32Rect(0, 0, PixelWidth, PixelHeight);
            var length = part.Width * Of.Step;
            if (part.X < 0 || part.Y < 0 || part.X + part.Width > PixelWidth || part.Y + part.Height > PixelHeight || stride < length
                || bufferSize < ((long)stride * (part.Height - 1)) + length)
                throw new ArgumentOutOfRangeException(nameof(part));

            for (var y = 0; y < part.Height; y++)
            {
                Buffer.MemoryCopy(Of.Row(part.Y + y) + ((long)part.X * Of.Step), (byte*)buffer + ((long)y * stride), length, length);
            }
        }

        protected override Freezable CreateInstanceCore() => new Window(null);
    }
}

/// <summary>Why a file could not be done, in words for the person who asked. Already translated.</summary>
internal sealed class NotDoneException(string message) : Exception(message);
