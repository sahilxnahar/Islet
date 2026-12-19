// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Islet.Core;

using Windows.Graphics.DirectX.Direct3D11;

namespace Islet.Modules.Watch;

/// <summary>
/// The one Direct3D device the module uses, and the handful of Direct3D calls built
/// on it.
///
/// One device, not one per watch. A D3D11 device is the expensive object in this
/// whole pipeline — it carries a command queue, a driver-side allocator and a
/// user-mode driver instance, and on this machine it costs about nine megabytes the
/// moment it exists. Creating one per watch, or per picker preview, is how a feature
/// like this quietly turns into fifty megabytes.
///
/// It is created on the first watch and destroyed with the last one. A person who
/// has the module enabled and no watch running pays nothing for it at all.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class CaptureDevice : IDisposable
{
    private IntPtr _device;
    private IntPtr _context;
    private IDirect3DDevice? _graphics;

    private readonly Interop.CreateTexture2DFn _createTexture2D;
    private readonly Interop.CopySubresourceRegionFn _copyRegion;
    private readonly Interop.MapFn _map;
    private readonly Interop.UnmapFn _unmap;

    private CaptureDevice(IntPtr device, IntPtr context, IDirect3DDevice graphics)
    {
        _device = device;
        _context = context;
        _graphics = graphics;

        // Bound once. Marshal.GetDelegateForFunctionPointer allocates, and these are
        // called on every frame that survives the clock.
        _createTexture2D = Interop.Bind<Interop.CreateTexture2DFn>(device, Interop.SlotCreateTexture2D);
        _copyRegion = Interop.Bind<Interop.CopySubresourceRegionFn>(context, Interop.SlotCopySubresourceRegion);
        _map = Interop.Bind<Interop.MapFn>(context, Interop.SlotMap);
        _unmap = Interop.Bind<Interop.UnmapFn>(context, Interop.SlotUnmap);
    }

    /// <summary>The WinRT face of the same device, which is what a capture session wants.</summary>
    public IDirect3DDevice Graphics => _graphics ?? throw new ObjectDisposedException(nameof(CaptureDevice));

    public bool IsAlive => _device != IntPtr.Zero;

    /// <summary>
    /// Makes the device, preferring Microsoft's software rasteriser over the graphics
    /// card. That is not a typo, and it is the single most important decision in this
    /// module.
    ///
    /// A hardware Direct3D 11 device loads the graphics card's user-mode driver and
    /// commits its heaps. Measured inside a process that had already drawn a WPF
    /// window — which is what Islet is, so the renderer's own device and driver were
    /// already loaded — one hardware device cost 22.5 MB of private bytes and 24 MB
    /// of working set. A WARP device, doing the identical work against the identical
    /// window, cost 0.7 MB private and 11.2 MB of working set. Same frame rate, and
    /// slightly less processor time: 1.6% of one core against 2.2%.
    ///
    /// It costs nothing because nothing here is rendering. The only Direct3D work a
    /// watch does is copy a rectangle out of a texture and read it back to the CPU.
    /// There is no geometry, no shader and nothing to rasterise, so the software
    /// rasteriser never rasterises. It is being used as a memory allocator with a
    /// copy function, which is all this module ever needed.
    ///
    /// Hardware is still the fallback, for a machine where WARP is absent or refused.
    /// </summary>
    public static CaptureDevice? Create(bool preferHardware = false)
    {
        var made = preferHardware
            ? TryCreate(Interop.DriverTypeHardware) ?? TryCreate(Interop.DriverTypeWarp)
            : TryCreate(Interop.DriverTypeWarp) ?? TryCreate(Interop.DriverTypeHardware);

        if (made is null) Log.Write("watch: no Direct3D device could be created; capture is unavailable");
        return made;
    }
    private static CaptureDevice? TryCreate(uint driverType)
    {
        // BGRA support is not optional. The capture frame pool is created with
        // B8G8R8A8, and a device made without this flag fails to bind it with an
        // error that says nothing about the flag.
        var hr = Interop.D3D11CreateDevice(
            IntPtr.Zero, driverType, IntPtr.Zero, Interop.CreateDeviceBgraSupport,
            IntPtr.Zero, 0, Interop.D3D11SdkVersion,
            out var device, out _, out var context);

        if (hr < 0 || device == IntPtr.Zero)
        {
            if (context != IntPtr.Zero) Marshal.Release(context);
            if (device != IntPtr.Zero) Marshal.Release(device);
            return null;
        }

        var dxgi = IntPtr.Zero;
        var inspectable = IntPtr.Zero;

        try
        {
            dxgi = Interop.QueryInterface(device, in Interop.IidDxgiDevice);
            if (dxgi == IntPtr.Zero) return null;

            if (Interop.CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable) < 0 ||
                inspectable == IntPtr.Zero)
            {
                return null;
            }

            // FromAbi takes its own reference on the object; the one the factory
            // handed us is still ours to drop, in the finally below.
            var graphics = WinRT.MarshalInspectable<IDirect3DDevice>.FromAbi(inspectable);

            var made = new CaptureDevice(device, context, graphics);
            device = IntPtr.Zero;
            context = IntPtr.Zero;
            return made;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidCastException)
        {
            Log.Write($"watch: Direct3D device setup failed ({ex.GetType().Name})");
            return null;
        }
        finally
        {
            Interop.Release(ref inspectable);
            Interop.Release(ref dxgi);

            // Only still set when something above failed after they were created.
            Interop.Release(ref context);
            Interop.Release(ref device);
        }
    }

    /// <summary>
    /// A CPU-readable texture of exactly this size. Staging usage with read access is
    /// the only kind the CPU may map; a render target cannot be read directly however
    /// much one would like it to be.
    /// </summary>
    public IntPtr CreateStaging(int width, int height)
    {
        if (_device == IntPtr.Zero || width <= 0 || height <= 0) return IntPtr.Zero;

        var desc = new Interop.Texture2DDesc
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Interop.FormatB8G8R8A8Unorm,
            SampleCount = 1,
            SampleQuality = 0,
            Usage = Interop.UsageStaging,
            BindFlags = 0,
            CpuAccessFlags = Interop.CpuAccessRead,
            MiscFlags = 0,
        };

        return _createTexture2D(_device, in desc, IntPtr.Zero, out var texture) < 0 ? IntPtr.Zero : texture;
    }

    /// <summary>
    /// Copies one rectangle of a captured frame into a staging texture, on the GPU.
    ///
    /// This is the reason the module hand-rolls Direct3D rather than calling
    /// SoftwareBitmap.CreateCopyFromSurfaceAsync, which would be four lines. That
    /// call pulls the whole window across the bus every frame. Watching a
    /// hundred-pixel progress bar on a 1920-wide window, it would move eight
    /// megabytes to deliver seventy-six kilobytes, a hundred times the traffic, four
    /// times a second, for as long as the watch is up.
    /// </summary>
    public void CopyRegion(IntPtr source, IntPtr destination, PixelRect region)
    {
        if (_context == IntPtr.Zero) return;

        var box = new Interop.Box
        {
            Left = (uint)region.X,
            Top = (uint)region.Y,
            Front = 0,
            Right = (uint)region.Right,
            Bottom = (uint)region.Bottom,
            Back = 1,
        };

        _copyRegion(_context, destination, 0, 0, 0, 0, source, 0, in box);
    }

    /// <summary>
    /// Reads a staging texture into a plain byte buffer, row by row.
    ///
    /// Row by row because the mapped pitch is whatever the driver chose — on this
    /// machine a 404-pixel-wide region maps with a 1664-byte pitch, not 1616 — and
    /// copying the block in one go would shear the image by a few pixels more on
    /// every line.
    /// </summary>
    public bool ReadInto(IntPtr staging, byte[] destination, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (_context == IntPtr.Zero || staging == IntPtr.Zero) return false;

        var stride = Scaling.Stride(width);
        if (destination.Length < stride * height) return false;

        if (_map(_context, staging, 0, Interop.MapRead, 0, out var mapped) < 0) return false;

        try
        {
            if (mapped.Data == IntPtr.Zero) return false;

            var source = mapped.Data;
            for (var row = 0; row < height; row++)
            {
                Marshal.Copy(source, destination, row * stride, stride);
                source += (nint)mapped.RowPitch;
            }

            return true;
        }
        finally
        {
            _unmap(_context, staging, 0);
        }
    }

    public void Dispose()
    {
        // The WinRT wrapper first: it holds its own reference to the same device, and
        // letting it outlive the pointers would leave a live object pointing at
        // released memory.
        _graphics = null;

        Interop.Release(ref _context);
        Interop.Release(ref _device);
    }
}
