// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Islet.Core;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace Islet.Modules.Watch;

/// <summary>
/// One live capture of one window, cropped to one region.
///
/// Windows.Graphics.Capture is the only way to do this on Windows without a driver
/// or administrator rights, and it is the only way at all to keep getting frames
/// from a window that something else is sitting on top of. It captures from the
/// window's own redirection surface, which the compositor keeps up to date whether
/// or not any of it is on screen. That is the entire reason this module exists: a
/// region grabbed off the screen with BitBlt goes blank, or shows the window in
/// front, the moment the watched window is covered.
///
/// Everything here is written around two facts about that API.
///
/// Frames do not arrive on a schedule. They arrive when the window presents — sixty
/// times a second for a video, not at all for a finished build. Every arrival must
/// be dequeued and disposed or the pool runs out of buffers and the capture stops;
/// only the ones <see cref="FrameClock"/> lets through are copied.
///
/// And frames arrive on a pool thread. The frame pool is created free-threaded
/// deliberately: the alternative wants a DispatcherQueue on the calling thread, and
/// a WPF Dispatcher is not one. So the GPU work happens off the UI thread, which is
/// where it belongs, and only the finished pixels are handed across.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class FrameGrabber : IDisposable
{
    private readonly CaptureDevice _device;
    private readonly FrameClock _clock = new();
    private readonly Lock _gate = new();

    private GraphicsCaptureItem? _item;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;

    private IntPtr _staging;
    private int _stagingWidth;
    private int _stagingHeight;

    private byte[] _pixels = [];
    private int _pixelWidth;
    private int _pixelHeight;
    private bool _hasFrame;

    private SizeInt32 _poolSize;
    private PixelRect _region;
    private bool _disposed;
    private bool _closedReported;

    private FrameGrabber(CaptureDevice device, IntPtr window, string title)
    {
        _device = device;
        Window = window;
        Title = title;
    }

    /// <summary>Raised on a pool thread once a frame has been copied. A signal, not the frame.</summary>
    public event EventHandler? FrameReady;

    /// <summary>Raised once, on a pool thread, when the watched window goes away.</summary>
    public event EventHandler? SourceClosed;

    public IntPtr Window { get; }

    public string Title { get; }

    /// <summary>True once the watched window has closed. Latches: it never comes back.</summary>
    public bool SourceIsGone { get; private set; }

    /// <summary>True once at least one frame has been drawn, so the panel can tell waiting from empty.</summary>
    public bool HasFrame => _hasFrame;

    public int Fps
    {
        get => _clock.Fps;
        set => _clock.Fps = value;
    }

    /// <summary>
    /// Starts capturing a window. Returns null when the window cannot be captured —
    /// it has already gone, or the capture service refused it, which happens for a
    /// few protected windows such as some DRM video players.
    /// </summary>
    public static FrameGrabber? Attach(CaptureDevice device, IntPtr window, string title, PixelRect region, int fps)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (!device.IsAlive || !WindowList.StillThere(window)) return null;

        var item = CreateItem(window);
        if (item is null) return null;

        var grabber = new FrameGrabber(device, window, title)
        {
            _item = item,
            _region = region,
        };
        grabber._clock.Fps = fps;

        try
        {
            grabber.Begin();
            return grabber;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or ObjectDisposedException)
        {
            Log.Write($"watch: could not start capturing \"{title}\" ({ex.GetType().Name})");
            grabber.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Turns an HWND into a capture item.
    ///
    /// GraphicsCaptureItem has no public constructor that takes a window. The
    /// supported route is IGraphicsCaptureItemInterop on its activation factory, and
    /// it has been the route since this API shipped in 2018. The newer
    /// TryCreateFromWindowId does exist, but only from Windows 11's SDK, and this
    /// project projects the Windows 10 2004 surface so that it still runs on
    /// Windows 10.
    /// </summary>
    private static GraphicsCaptureItem? CreateItem(IntPtr window)
    {
        try
        {
            using var factory = WinRT.ActivationFactory.Get(
                "Windows.Graphics.Capture.GraphicsCaptureItem", Interop.IidCaptureItemInterop);

            var create = Interop.Bind<Interop.CreateForWindowFn>(factory.ThisPtr, Interop.SlotCreateForWindow);

            var hr = create(factory.ThisPtr, window, in Interop.IidGraphicsCaptureItem, out var itemPtr);
            if (hr < 0 || itemPtr == IntPtr.Zero) return null;

            try
            {
                // FromAbi takes its own reference; the one CreateForWindow handed us
                // is dropped below.
                return WinRT.MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPtr);
            }
            finally
            {
                Marshal.Release(itemPtr);
            }
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or TypeLoadException)
        {
            Log.Write($"watch: the capture service refused this window ({ex.GetType().Name})");
            return null;
        }
    }

    private void Begin()
    {
        var item = _item!;

        _poolSize = item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            _device.Graphics, DirectXPixelFormat.B8G8R8A8UIntNormalized, BufferCount, _poolSize);

        _pool.FrameArrived += OnFrameArrived;
        item.Closed += OnItemClosed;

        _session = _pool.CreateCaptureSession(item);

        // The pointer is not part of the window's content and flickering it through
        // a watched region is a distraction. Available from Windows 10 1903.
        try
        {
            _session.IsCursorCaptureEnabled = false;
        }
        catch (Exception ex) when (ex is COMException or NotSupportedException)
        {
            // An older build. The cursor shows; nothing else is affected.
        }

        TryRemoveBorder(_session);

        _session.StartCapture();
    }

    /// <summary>
    /// Asks Windows not to draw its yellow capture border around the watched window.
    ///
    /// IsBorderRequired arrived with Windows 11 and is not in the Windows 10 2004
    /// projection this project compiles against, so it is reached through its COM
    /// interface instead of through the projection. On Windows 10 the interface is
    /// not there, the query fails, and the border was never drawn in the first
    /// place. On Windows 11 the border otherwise sits around the user's build window
    /// for as long as the watch is up.
    /// </summary>
    private static void TryRemoveBorder(GraphicsCaptureSession session)
    {
        if (session is not WinRT.IWinRTObject projected) return;

        var pointer = IntPtr.Zero;
        try
        {
            pointer = Interop.QueryInterface(projected.NativeObject.ThisPtr, in Interop.IidCaptureSession3);
            if (pointer == IntPtr.Zero) return;

            var put = Interop.Bind<Interop.PutBoolFn>(pointer, Interop.SlotPutIsBorderRequired);
            _ = put(pointer, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // Left as it was. A border is cosmetic.
        }
        finally
        {
            Interop.Release(ref pointer);
        }
    }

    /// <summary>
    /// Two buffers, which is the fewest the pool will take.
    ///
    /// More buffers buy smoothness under load by letting the producer run ahead, and
    /// this module does not want the producer to run ahead: it is throwing most
    /// frames away on purpose. Each buffer is a full-window BGRA texture — about
    /// eight megabytes of video memory for a 1080p window — so the difference
    /// between two and four here is the difference between sixteen and thirty-two.
    /// </summary>
    private const int BufferCount = 2;

    /// <summary>Changes which part of the window is shown, without restarting the capture.</summary>
    public void SetRegion(PixelRect region)
    {
        lock (_gate)
        {
            if (_region == region) return;

            _region = region;

            // The staging texture is sized to the region, so a new region needs a new
            // one. Dropping it here rather than resizing in place keeps the only
            // texture-creating code on the capture thread.
            ReleaseStaging();
            _hasFrame = false;
        }

        _clock.Reset();
    }

    public PixelRect Region
    {
        get { lock (_gate) return _region; }
    }

    /// <summary>
    /// Hands the most recent frame to a reader, under the lock that keeps the capture
    /// thread from overwriting it half way through.
    ///
    /// The buffer is never handed out: a reader that kept it would be reading a
    /// buffer the next frame is writing. This shape also means exactly one copy of
    /// the pixels exists, however many things want to look at it.
    /// </summary>
    public bool Read(Action<byte[], int, int> reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        lock (_gate)
        {
            if (!_hasFrame || _pixelWidth <= 0 || _pixelHeight <= 0) return false;

            reader(_pixels, _pixelWidth, _pixelHeight);
            return true;
        }
    }

    private void OnItemClosed(GraphicsCaptureItem sender, object args)
    {
        SourceIsGone = true;

        if (_closedReported) return;
        _closedReported = true;

        SourceClosed?.Invoke(this, EventArgs.Empty);
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        // Every arrival is dequeued and disposed even when it is not wanted. A frame
        // left in the pool is a buffer the pool cannot reuse, and two unreturned
        // frames stop the capture dead.
        using var frame = sender.TryGetNextFrame();
        if (frame is null) return;

        try
        {
            if (_disposed) return;

            var content = frame.ContentSize;

            // The window was resized. The pool's textures are the old size, so every
            // frame from here on would be letterboxed or cropped against them. Resize
            // the pool and take the next frame instead of drawing this one.
            if (content.Width != _poolSize.Width || content.Height != _poolSize.Height)
            {
                if (content.Width > 0 && content.Height > 0)
                {
                    _poolSize = content;
                    sender.Recreate(
                        _device.Graphics, DirectXPixelFormat.B8G8R8A8UIntNormalized, BufferCount, _poolSize);
                }

                return;
            }

            if (!_clock.ShouldRender(Stopwatch.GetTimestamp())) return;

            if (Copy(frame)) FrameReady?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidCastException)
        {
            // A frame that cannot be read is not worth taking the app down for. The
            // next one usually can be; if none can, the panel keeps the last good
            // picture and the window-gone check will speak up.
            Log.Write($"watch: a frame could not be read ({ex.GetType().Name})");
        }
    }

    private bool Copy(Direct3D11CaptureFrame frame)
    {
        var texture = IntPtr.Zero;
        var access = IntPtr.Zero;

        try
        {
            if (frame.Surface is not WinRT.IWinRTObject surface) return false;

            access = Interop.QueryInterface(surface.NativeObject.ThisPtr, in Interop.IidDxgiInterfaceAccess);
            if (access == IntPtr.Zero) return false;

            var getInterface = Interop.Bind<Interop.GetInterfaceFn>(access, Interop.SlotGetInterface);
            if (getInterface(access, in Interop.IidD3D11Texture2D, out texture) < 0 || texture == IntPtr.Zero)
            {
                return false;
            }

            lock (_gate)
            {
                if (_disposed) return false;

                // Against the frame's own content size, not the region as it was
                // saved: a window that came back smaller than it was when the watch
                // was made must show the part of the region that still exists rather
                // than read off the end of the texture.
                var region = PixelRect.Clamp(_region, _poolSize.Width, _poolSize.Height);
                if (region.IsEmpty) return false;

                if (!EnsureStaging(region.Width, region.Height)) return false;

                _device.CopyRegion(texture, _staging, region);

                var stride = Scaling.Stride(region.Width);
                var needed = stride * region.Height;
                if (_pixels.Length < needed) _pixels = new byte[needed];

                if (!_device.ReadInto(_staging, _pixels, region.Width, region.Height)) return false;

                _pixelWidth = region.Width;
                _pixelHeight = region.Height;
                _hasFrame = true;
                return true;
            }
        }
        finally
        {
            Interop.Release(ref texture);
            Interop.Release(ref access);
        }
    }

    /// <summary>
    /// Keeps one staging texture, remade only when the region's size changes.
    ///
    /// A texture per frame would be correct and would also mean a Direct3D allocation
    /// and free four times a second forever, which is exactly the shape of leak this
    /// module was told to avoid.
    /// </summary>
    private bool EnsureStaging(int width, int height)
    {
        if (_staging != IntPtr.Zero && _stagingWidth == width && _stagingHeight == height) return true;

        ReleaseStaging();

        _staging = _device.CreateStaging(width, height);
        if (_staging == IntPtr.Zero) return false;

        _stagingWidth = width;
        _stagingHeight = height;
        return true;
    }

    private void ReleaseStaging()
    {
        Interop.Release(ref _staging);
        _stagingWidth = 0;
        _stagingHeight = 0;
    }

    /// <summary>
    /// Takes the capture apart, in the one order that does not leave a thread holding
    /// something that has gone.
    ///
    /// The session stops first, so no further frame can be produced. The handler is
    /// unhooked next, so a frame already in flight finds nothing to call. Only then
    /// is the pool closed and the staging texture released. Closing the pool while a
    /// handler is mid-frame is the documented way to crash this API.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }

        var session = _session;
        var pool = _pool;
        var item = _item;

        _session = null;
        _pool = null;
        _item = null;

        try
        {
            session?.Dispose();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException)
        {
            // Already gone with the window.
        }

        if (pool is not null)
        {
            pool.FrameArrived -= OnFrameArrived;

            try
            {
                pool.Dispose();
            }
            catch (Exception ex) when (ex is COMException or ObjectDisposedException)
            {
                // As above.
            }
        }

        if (item is not null)
        {
            try
            {
                item.Closed -= OnItemClosed;
            }
            catch (Exception ex) when (ex is COMException or ObjectDisposedException)
            {
                // A closed item will not let its handler go; it has none left either.
            }
        }

        lock (_gate)
        {
            ReleaseStaging();

            // The pixel buffer is the largest thing here and the easiest to forget:
            // a region of 800 by 400 is well over a megabyte, and a module that is
            // off should be holding none of it.
            _pixels = [];
            _pixelWidth = 0;
            _pixelHeight = 0;
            _hasFrame = false;
        }

        FrameReady = null;
        SourceClosed = null;
    }
}
