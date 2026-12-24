// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;

namespace Islet.Modules.Preview;

/// <summary>
/// Draws PDF pages with a graphics device of our own, made by Windows out of the processor alone.
///
/// The ordinary way, <c>PdfPage.RenderToStreamAsync</c>, makes a device on the graphics card and
/// keeps it for as long as the process lives. That is sixty megabytes after a single page, and it is
/// let go only while the process ends, when some drivers wait for threads that are gone by then:
/// here Islet would have hung at every exit, with one processor busy and nothing able to stop it.
/// This one goes when the document does.
/// </summary>
internal sealed unsafe partial class PdfPainter : IDisposable
{
    // Places in the tables of methods. ID3D11Device, ID3D11DeviceContext and IPdfRendererNative.
    private const int Release = 2, CreateTexture2D = 5, Map = 14, Unmap = 15, CopyResource = 47, RenderPageToSurface = 3;

    private static readonly Guid DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid DxgiSurface = new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");

    private IntPtr _device, _context, _painter;

    internal PdfPainter()
    {
        const int Software = 5, SdkVersion = 7;
        const uint BgraSupport = 0x20;

        try
        {
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, Software, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, SdkVersion, out _device, out _, out _context));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(_device, in DxgiDevice, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(PdfCreateRenderer(dxgi, out _painter));
            }
            finally
            {
                Marshal.Release(dxgi);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>One page on white. Never two at once.</summary>
    internal BitmapSource Draw(PdfPage page, int width, int height)
    {
        ObjectDisposedException.ThrowIf(_painter == IntPtr.Zero, this);

        IntPtr drawn = IntPtr.Zero, surface = IntPtr.Zero, readable = IntPtr.Zero, native = IntPtr.Zero;
        try
        {
            const uint RenderTarget = 0x20, CpuRead = 0x20000;
            const int Default = 0, Staging = 3;
            drawn = Texture(width, height, Default, RenderTarget, 0);
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(drawn, in DxgiSurface, out surface));

            native = WinRT.MarshalInspectable<PdfPage>.FromManaged(page);
            var how = new Parameters { Width = (uint)width, Height = (uint)height, Red = 1, Green = 1, Blue = 1, Alpha = 1, IgnoreHighContrast = 1 };
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, long, Parameters*, int>)Method(_painter, RenderPageToSurface))(_painter, native, surface, 0, &how));

            // What was drawn on cannot be read. A second one, that can, gets a copy.
            readable = Texture(width, height, Staging, 0, CpuRead);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Method(_context, CopyResource))(_context, readable, drawn);

            const int Read = 1;
            Mapped pixels;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)Method(_context, Map))(_context, readable, 0, Read, 0, &pixels));
            try
            {
                var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels.Data, checked((int)pixels.Row * height), (int)pixels.Row);
                picture.Freeze();
                return picture;
            }
            finally
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Method(_context, Unmap))(_context, readable, 0);
            }
        }
        finally
        {
            LetGo(ref surface);
            LetGo(ref drawn);
            LetGo(ref readable);
            if (native != IntPtr.Zero) Marshal.Release(native);
        }
    }

    private IntPtr Texture(int width, int height, int usage, uint bind, uint cpu)
    {
        const int Bgra = 87;
        var description = new Description { Width = (uint)width, Height = (uint)height, Mips = 1, Slices = 1, Format = Bgra, Samples = 1, Usage = usage, Bind = bind, Cpu = cpu };
        IntPtr made;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, Description*, IntPtr, IntPtr*, int>)Method(_device, CreateTexture2D))(_device, &description, IntPtr.Zero, &made));
        return made;
    }

    private static void* Method(IntPtr of, int place) => (*(void***)of)[place];

    private static void LetGo(ref IntPtr what)
    {
        if (what != IntPtr.Zero) _ = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Method(what, Release))(what);
        what = IntPtr.Zero;
    }

    public void Dispose()
    {
        LetGo(ref _painter);
        LetGo(ref _context);
        LetGo(ref _device);
    }

    /// <summary>PDF_RENDER_PARAMS. The first four, all nothing, mean the whole page.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Parameters
    {
        public float Left, Top, Right, Bottom;
        public uint Width, Height;
        public float Red, Green, Blue, Alpha;
        public byte IgnoreHighContrast;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Description
    {
        public uint Width, Height, Mips, Slices;
        public int Format;
        public uint Samples, Quality;
        public int Usage;
        public uint Bind, Cpu, Misc;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped
    {
        public IntPtr Data;
        public uint Row, Slice;
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(IntPtr adapter, int kind, IntPtr software, uint flags, IntPtr levels, uint levelCount, uint version, out IntPtr device, out int level, out IntPtr context);

    [LibraryImport("Windows.Data.Pdf.dll")]
    private static partial int PdfCreateRenderer(IntPtr device, out IntPtr painter);
}
