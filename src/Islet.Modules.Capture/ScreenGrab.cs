// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>
/// Copies what is on the screen.
///
/// By BitBlt, and not by Windows.Graphics.Capture as the Watch module does. Watch follows
/// one window that may be covered, for as long as it is asked to, and that is what the
/// newer way is for. This wants every screen, once, at this instant, and the older way does
/// that in a few milliseconds without loading WinRT or Direct3D and without the coloured
/// border Windows 10 draws round whatever is being captured. What both respect is a window
/// that asks not to be captured.
/// </summary>
internal static class ScreenGrab
{
    /// <summary>Null, with the reason in the log, if Windows would not give a picture.</summary>
    internal static FrozenScreens? Freeze()
    {
        var frozen = new List<FrozenScreen>();

        foreach (var screen in Core.Screens.All())
        {
            if (Copy(screen.Bounds) is not { } picture) return null;
            frozen.Add(new FrozenScreen(screen.Bounds, screen.Scale, picture));
        }

        return frozen.Count == 0 ? null : new FrozenScreens(frozen);
    }

    /// <summary>One area of the desktop, in physical pixels.</summary>
    internal static BitmapSource? Copy(ScreenRect area)
    {
        if (area.IsEmpty()) return null;

        var screen = NativeMethods.GetDC(IntPtr.Zero);
        var memory = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var before = IntPtr.Zero;

        try
        {
            if (screen == IntPtr.Zero) return Refused("no screen");

            memory = NativeMethods.CreateCompatibleDC(screen);
            var info = new NativeMethods.BitmapInfo
            {
                Size = 40,
                Width = area.Width,

                // Negative means the first row is the top one.
                Height = -area.Height,
                Planes = 1,
                BitCount = 32,
            };

            bitmap = NativeMethods.CreateDIBSection(memory, in info, 0, out var bits, IntPtr.Zero, 0);
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero || bits == IntPtr.Zero) return Refused("no memory for it");

            before = NativeMethods.SelectObject(memory, bitmap);

            if (!NativeMethods.BitBlt(
                    memory, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, NativeMethods.SrcCopy))
            {
                return Refused("error " + Marshal.GetLastPInvokeError().ToString(CultureInfo.InvariantCulture));
            }

            NativeMethods.GdiFlush();

            var stride = area.Width * 4;
            var picture = BitmapSource.Create(
                area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, bits, stride * area.Height, stride);
            picture.Freeze();
            return picture;
        }
        finally
        {
            if (before != IntPtr.Zero) NativeMethods.SelectObject(memory, before);
            if (bitmap != IntPtr.Zero) NativeMethods.DeleteObject(bitmap);
            if (memory != IntPtr.Zero) NativeMethods.DeleteDC(memory);
            if (screen != IntPtr.Zero) _ = NativeMethods.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private static BitmapSource? Refused(string why)
    {
        Log.Write($"capture: the screen could not be copied ({why})");
        return null;
    }
}
