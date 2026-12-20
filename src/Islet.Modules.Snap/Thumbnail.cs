// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Snap;

/// <summary>
/// A live view of another window, drawn by the compositor into a rectangle of
/// one of ours.
///
/// This is <c>DwmRegisterThumbnail</c>, and it is the only honest way to show
/// what a window looks like right now. The obvious alternative — <c>PrintWindow</c>
/// or a <c>BitBlt</c> on a timer — copies pixels out of another process several
/// times a second, comes back blank for anything the GPU renders (which is most
/// things now), returns the stale pre-minimise frame for a minimised window, and
/// costs real CPU for every row on screen. A thumbnail costs a registration and a
/// rectangle: DWM already holds the source window's redirection surface and is
/// already compositing it.
///
/// Two things about it are worth knowing before using one:
///
/// <b>It is not WPF content.</b> The compositor paints it over the destination
/// window, above everything WPF draws there. So the destination rectangle has to
/// be somewhere nothing else wants, and anything that should appear on top of a
/// thumbnail cannot.
///
/// <b>The destination must not be a layered window.</b> A WPF window with
/// <c>AllowsTransparency="True"</c> is <c>WS_EX_LAYERED</c>, and DWM will not
/// compose a thumbnail onto one — it registers successfully and then nothing is
/// drawn. That is why the switcher is an opaque window with its corners rounded
/// by DWM rather than a transparent one with a drop shadow, the way the rest of
/// Islet's overlays are built.
/// </summary>
internal sealed class Thumbnail : IDisposable
{
    private IntPtr _handle;

    private Thumbnail(IntPtr handle, IntPtr source)
    {
        _handle = handle;
        Source = source;
    }

    /// <summary>The window being shown.</summary>
    internal IntPtr Source { get; }

    /// <summary>
    /// Registers a view of <paramref name="source"/> onto <paramref name="destination"/>.
    /// Null when DWM refuses, which it does for a window that has gone, for a
    /// destination that is not yet realised, and on a machine with composition off.
    /// </summary>
    internal static Thumbnail? Register(IntPtr destination, IntPtr source)
    {
        if (destination == IntPtr.Zero || source == IntPtr.Zero) return null;
        if (!NativeMethods.IsWindow(source)) return null;

        var hr = NativeMethods.DwmRegisterThumbnail(destination, source, out var handle);
        if (hr != 0 || handle == IntPtr.Zero) return null;

        return new Thumbnail(handle, source);
    }

    /// <summary>
    /// Puts the view inside <paramref name="destination"/> — client coordinates of
    /// the destination window, in physical pixels — keeping the source window's
    /// aspect ratio and centring what is left over.
    ///
    /// DWM will happily stretch a 16:9 window into a square box, which looks like
    /// a rendering fault rather than a thumbnail, so the arithmetic is done here
    /// rather than left to the compositor.
    /// </summary>
    internal void Place(NativeMethods.Rect destination, bool visible)
    {
        if (_handle == IntPtr.Zero) return;

        var box = destination;

        if (visible && NativeMethods.DwmQueryThumbnailSourceSize(_handle, out var size) == 0
            && size.Width > 0 && size.Height > 0)
        {
            box = Fit(destination, size.Width, size.Height);
        }

        var properties = new NativeMethods.ThumbnailProperties
        {
            dwFlags = NativeMethods.TnpRectDestination | NativeMethods.TnpVisible
                      | NativeMethods.TnpOpacity | NativeMethods.TnpSourceClientAreaOnly,
            rcDestination = box,
            opacity = 255,
            fVisible = visible && box.Width > 0 && box.Height > 0 ? 1 : 0,

            // The client area only: a row of thumbnails each wearing its own title
            // bar is a row of title bars, and the frame is the least informative
            // part of a window at this size.
            fSourceClientAreaOnly = 1,
        };

        LastResult = NativeMethods.DwmUpdateThumbnailProperties(_handle, ref properties);
    }

    /// <summary>
    /// What DWM said about the last placement — zero for success. Kept rather than
    /// logged: this runs on every layout pass, so a failure would otherwise either
    /// fill the log or be thrown away. The harness asserts it is zero, which is how
    /// "the thumbnails are really being drawn" becomes something a run can check
    /// rather than something a screenshot has to be squinted at for.
    /// </summary>
    internal int LastResult { get; private set; }

    /// <summary>The largest box of the source's shape that fits, centred in <paramref name="within"/>.</summary>
    internal static NativeMethods.Rect Fit(NativeMethods.Rect within, int sourceWidth, int sourceHeight)
    {
        if (within.Width <= 0 || within.Height <= 0 || sourceWidth <= 0 || sourceHeight <= 0) return within;

        // Long arithmetic: a 4K source times a 400px box overflows an int, and the
        // result of that overflow is a thumbnail somewhere off the side of the row.
        var width = within.Width;
        var height = (int)((long)width * sourceHeight / sourceWidth);

        if (height > within.Height)
        {
            height = within.Height;
            width = (int)((long)height * sourceWidth / sourceHeight);
        }

        var left = within.Left + ((within.Width - width) / 2);
        var top = within.Top + ((within.Height - height) / 2);

        return new NativeMethods.Rect { Left = left, Top = top, Right = left + width, Bottom = top + height };
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;

        var hr = NativeMethods.DwmUnregisterThumbnail(_handle);
        if (hr != 0) Islet.Core.Log.Write($"snap: DWM would not release a thumbnail (0x{hr:X8})");

        _handle = IntPtr.Zero;
    }
}
