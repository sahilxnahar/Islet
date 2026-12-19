// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Islet.Core;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace Islet.Modules.Watch;

/// <summary>One whole window, captured once, in BGRA.</summary>
internal sealed record Still(byte[] Pixels, int Width, int Height);

/// <summary>
/// Grabs a single frame of a window, for the picker to drag a rectangle over.
///
/// The picker could have let people drag over the live desktop, the way a screenshot
/// tool does, and that would have been the wrong thing in three separate ways. The
/// window you want to watch is usually behind the thing you are doing, so you would
/// have to bring it forward first and lose your place. A live surface moves while
/// you are trying to draw a box on it, which makes a progress bar genuinely hard to
/// select. And a region chosen against the screen is a region in screen coordinates,
/// which stops meaning anything the moment the window is moved.
///
/// A still of the window's own surface fixes all three. The rectangle comes out in
/// the window's coordinates, which is exactly what gets saved.
///
/// This is deliberately not built on <see cref="FrameGrabber"/>. That class is tuned
/// for running forever and crops as it goes; this one runs once and wants everything.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal static class StillFrame
{
    /// <summary>
    /// How long to wait for the window to present something.
    ///
    /// Starting a capture session normally makes the compositor hand over a frame
    /// straight away, and in practice the first one lands within a frame or two of
    /// the display's refresh. The wait is this long because a window that is busy —
    /// the build you want to watch, mid-build — can take a beat, and because a
    /// picker that gives up too early looks like a feature that does not work.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    public static async Task<Still?> GrabAsync(CaptureDevice device, IntPtr window)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (!device.IsAlive || !WindowList.StillThere(window)) return null;

        var item = CreateItem(window);
        if (item is null) return null;

        var size = item.Size;
        if (size.Width <= 0 || size.Height <= 0) return null;

        var waiting = new TaskCompletionSource<Still?>(TaskCreationOptions.RunContinuationsAsynchronously);

        Direct3D11CaptureFramePool? pool = null;
        GraphicsCaptureSession? session = null;
        var staging = IntPtr.Zero;
        var taken = 0;

        void OnFrame(Direct3D11CaptureFramePool sender, object args)
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null) return;

            // One frame only. A second arrival while the first is still being copied
            // would read and write the same staging texture from two threads.
            if (Interlocked.Exchange(ref taken, 1) != 0) return;

            waiting.TrySetResult(Copy(device, frame, size.Width, size.Height, ref staging));
        }

        try
        {
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                device.Graphics, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, size);
            pool.FrameArrived += OnFrame;

            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            session.StartCapture();

            try
            {
                // WaitAsync, not Task.WhenAny against a Task.Delay. The WhenAny form
                // leaves the delay's timer running for the rest of Patience after the
                // frame arrives — which is almost always, since a window that is
                // drawing answers in milliseconds — so every still left a two-second
                // timer behind it. Harmless once; this runs on a timer over a live
                // window. Caught by CA2027 on the CI runner's newer SDK and not by
                // the 10.0.405 on the machine this was written on, which is the whole
                // argument for having a second machine build it.
                return await waiting.Task.WaitAsync(Patience).ConfigureAwait(true);
            }
            catch (TimeoutException)
            {
                Log.Write("watch: the window did not draw anything within two seconds");
                return null;
            }
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or ObjectDisposedException)
        {
            Log.Write($"watch: a still of this window could not be taken ({ex.GetType().Name})");
            return null;
        }
        finally
        {
            try
            {
                session?.Dispose();
            }
            catch (COMException)
            {
                // The window went while we were looking at it.
            }

            if (pool is not null)
            {
                pool.FrameArrived -= OnFrame;

                try
                {
                    pool.Dispose();
                }
                catch (COMException)
                {
                    // As above.
                }
            }

            // A full-window staging texture is several megabytes. It exists for about
            // one frame and must not survive the picker.
            Interop.Release(ref staging);
        }
    }

    private static Still? Copy(CaptureDevice device, Direct3D11CaptureFrame frame, int width, int height, ref IntPtr staging)
    {
        var texture = IntPtr.Zero;
        var access = IntPtr.Zero;

        try
        {
            if (frame.Surface is not WinRT.IWinRTObject surface) return null;

            access = Interop.QueryInterface(surface.NativeObject.ThisPtr, in Interop.IidDxgiInterfaceAccess);
            if (access == IntPtr.Zero) return null;

            var getInterface = Interop.Bind<Interop.GetInterfaceFn>(access, Interop.SlotGetInterface);
            if (getInterface(access, in Interop.IidD3D11Texture2D, out texture) < 0 || texture == IntPtr.Zero)
            {
                return null;
            }

            staging = device.CreateStaging(width, height);
            if (staging == IntPtr.Zero) return null;

            device.CopyRegion(texture, staging, new PixelRect(0, 0, width, height));

            var pixels = new byte[Scaling.Stride(width) * height];
            return device.ReadInto(staging, pixels, width, height) ? new Still(pixels, width, height) : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Write($"watch: a still could not be read ({ex.GetType().Name})");
            return null;
        }
        finally
        {
            Interop.Release(ref texture);
            Interop.Release(ref access);
        }
    }

    private static GraphicsCaptureItem? CreateItem(IntPtr window)
    {
        try
        {
            using var factory = WinRT.ActivationFactory.Get(
                "Windows.Graphics.Capture.GraphicsCaptureItem", Interop.IidCaptureItemInterop);

            var create = Interop.Bind<Interop.CreateForWindowFn>(factory.ThisPtr, Interop.SlotCreateForWindow);
            if (create(factory.ThisPtr, window, in Interop.IidGraphicsCaptureItem, out var itemPtr) < 0 ||
                itemPtr == IntPtr.Zero)
            {
                return null;
            }

            try
            {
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
}
