// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// What is recorded: a window, or a part of one screen.
/// </summary>
/// <param name="Window">Zero for a part of a screen.</param>
/// <param name="Area">In desktop pixels. For a window, where it was when it was chosen.</param>
internal sealed record RecordingTarget(IntPtr Window, ScreenRect Area);

/// <summary>
/// The screen or window as it changes, from Windows.Graphics.Capture. The screenshot half of
/// this module copies the screen the older way and says why. A film is the other case: this
/// hands over a picture only when something changed, on the graphics card, follows a window
/// that is covered, and has Windows draw a border round what is being taken.
/// </summary>
internal sealed class ScreenSource : IDisposable
{
    private static readonly Guid IidItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid IidItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid IidAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");

    /// <summary>One held here, one on its way and one to spare.</summary>
    private const int Buffers = 3;

    private readonly GraphicsDevice _device;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly ScreenRect _part;

    private Direct3D11CaptureFrame? _frame;
    private IntPtr _texture;
    private SizeInt32 _size;
    private ScreenRect _have;
    private readonly IntPtr _window;
    private readonly IntPtr _screen;

    private ScreenSource(GraphicsDevice device, GraphicsCaptureItem item, IntPtr window, IntPtr screen, ScreenRect part, bool pointer)
    {
        _window = window;
        _screen = screen;
        _device = device;
        _part = part;
        _size = item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device.WinRt, DirectXPixelFormat.B8G8R8A8UIntNormalized, Buffers, _size);
        _session = _pool.CreateCaptureSession(item);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) _session.IsCursorCaptureEnabled = pointer;

        // The border Windows draws is left as it is. It is there to tell people.
        _session.StartCapture();
    }

    /// <summary>
    /// The window was closed, or the screen unplugged. Windows has an event for it, which does
    /// not come to a thread like this one, that takes no messages. So it is looked at.
    /// </summary>
    internal bool IsGone => _window != IntPtr.Zero
        ? NativeMethods.GetWindowThreadProcessId(_window, out _) == 0
        : Core.Screens.All().All(s => s.Handle != _screen);

    /// <summary>How many different pictures have come.</summary>
    internal int Arrived { get; private set; }

    /// <summary>When the picture now held was on the screen, by the performance counter.</summary>
    internal TimeSpan Shown { get; private set; }

    internal int Width => _part.Width;

    internal int Height => _part.Height;

    /// <summary>Null when this Windows cannot, or will not, for this one.</summary>
    internal static ScreenSource? Open(GraphicsDevice device, RecordingTarget target, bool pointer)
    {
        if (!GraphicsCaptureSession.IsSupported()) return null;

        var home = target.Window == IntPtr.Zero ? ScreenOf(target.Area) : null;
        var item = target.Window != IntPtr.Zero ? ItemFor(3, target.Window) : home is not null ? ItemFor(4, home.Handle) : null;
        if (item is null) return null;

        ScreenRect part;
        if (home is null)
        {
            part = new ScreenRect(0, 0, item.Size.Width, item.Size.Height);
        }
        else
        {
            var screen = home.Bounds;
            var area = target.Area.Within(screen);
            part = new ScreenRect(area.Left - screen.Left, area.Top - screen.Top, area.Right - screen.Left, area.Bottom - screen.Top);
        }

        return part.IsEmpty() ? null : new ScreenSource(device, item, target.Window, home?.Handle ?? IntPtr.Zero, part, pointer);
    }

    /// <summary>The screen most of an area is on. One recording is of one screen.</summary>
    internal static ScreenInfo? ScreenOf(ScreenRect area)
    {
        var all = Core.Screens.All();
        return all.Count == 0 ? null : all[MostOf(area, [.. all.Select(s => s.Bounds)])];
    }

    internal static int MostOf(ScreenRect area, IReadOnlyList<ScreenRect> screens)
    {
        var (best, most) = (0, -1L);
        for (var i = 0; i < screens.Count; i++)
        {
            var part = screens[i].Within(area);
            var size = part.IsEmpty() ? 0 : (long)part.Width * part.Height;
            if (size > most) (best, most) = (i, size);
        }

        return best;
    }

    private static GraphicsCaptureItem? ItemFor(int method, IntPtr handle)
    {
        using var factory = WinRT.ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem", IidItemInterop);
        var create = GraphicsDevice.Method<CreateItemFn>(factory.ThisPtr, method);
        var result = create(factory.ThisPtr, handle, in IidItem, out var pointer);
        if (result < 0 || pointer == IntPtr.Zero)
        {
            Log.Write($"capture: Windows would not record that (0x{result:X8})");
            return null;
        }

        try
        {
            return WinRT.MarshalInspectable<GraphicsCaptureItem>.FromAbi(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>Takes the newest picture, if there is one. True once there has ever been one.</summary>
    internal bool Refresh()
    {
        Direct3D11CaptureFrame? newest = null;
        while (_pool.TryGetNextFrame() is { } frame)
        {
            newest?.Dispose();
            newest = frame;
            Arrived++;
        }

        if (newest is null) return _frame is not null;

        Drop();
        _frame = newest;
        Shown = newest.SystemRelativeTime;
        using var surface = newest.Surface;
        var room = surface.Description;
        _have = new ScreenRect(0, 0, Math.Min(newest.ContentSize.Width, room.Width), Math.Min(newest.ContentSize.Height, room.Height));
        _texture = TextureOf((WinRT.IWinRTObject)surface);

        // A window that was made larger is in the next picture whole. Until then this one has
        // as much of it as there was room for.
        var size = newest.ContentSize;
        if (size.Width > 0 && size.Height > 0 && (size.Width != _size.Width || size.Height != _size.Height))
        {
            _size = size;
            _pool.Recreate(_device.WinRt, DirectXPixelFormat.B8G8R8A8UIntNormalized, Buffers, size);
        }

        return true;
    }

    /// <summary>
    /// Draws the picture held into another. The film keeps the size it began with: a window
    /// made smaller leaves black beside it, and one made larger is cut off.
    /// </summary>
    internal void DrawTo(IntPtr target, uint index, Func<IntPtr> black)
    {
        if (_frame is null) return;

        var part = _part.Within(_have);
        if (part.Width < _part.Width || part.Height < _part.Height) _device.Copy(black(), new ScreenRect(0, 0, _part.Width, _part.Height), target, index);
        if (!part.IsEmpty()) _device.Copy(_texture, part, target, index);
    }

    private static IntPtr TextureOf(WinRT.IWinRTObject surface)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surface.NativeObject.ThisPtr, in IidAccess, out var access));
        try
        {
            Marshal.ThrowExceptionForHR(GraphicsDevice.Method<GetInterfaceFn>(access, 3)(access, in MediaFoundation.IidTexture, out var texture));
            return texture;
        }
        finally
        {
            Marshal.Release(access);
        }
    }

    private void Drop()
    {
        if (_texture != IntPtr.Zero) Marshal.Release(_texture);
        _texture = IntPtr.Zero;
        _frame?.Dispose();
        _frame = null;
    }

    public void Dispose()
    {
        _session.Dispose();
        Drop();
        _pool.Dispose();
    }

    private delegate int CreateItemFn(IntPtr self, IntPtr handle, in Guid iid, out IntPtr item);

    private delegate int GetInterfaceFn(IntPtr self, in Guid iid, out IntPtr thing);
}
