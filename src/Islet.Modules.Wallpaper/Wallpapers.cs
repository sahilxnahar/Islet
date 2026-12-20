// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Wallpaper;

/// <summary>How a picture is laid out on a screen that is not its own shape.</summary>
public enum Fit
{
    Centre = 0,
    Tile = 1,
    Stretch = 2,
    Fit = 3,
    Fill = 4,

    /// <summary>One picture spread across every screen. Needs more than one.</summary>
    Span = 5,
}

/// <summary>One screen, as the desktop names it.</summary>
/// <param name="Id">
/// The device path. Opaque, stable across a session, and the only handle
/// IDesktopWallpaper accepts — a screen's friendly name will not do.
/// </param>
public sealed record Screen(string Id, int Index, int Width, int Height)
{
    public string Describe() => $"Screen {Index + 1} ({Width}×{Height})";
}

/// <summary>
/// The desktop wallpaper, per screen.
///
/// Windows has had a one-line way to set a wallpaper since the nineties
/// (SystemParametersInfo with SPI_SETDESKWALLPAPER) and it is the wrong one: it
/// sets ALL screens to the same picture and cannot say which screen it means.
/// IDesktopWallpaper, added in Windows 8, is the one that can — and is the
/// reason this module exists at all, because setting every screen alike is
/// something Settings already does perfectly well.
/// </summary>
public static class Wallpapers
{
    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        // The order of these declarations IS the vtable. Adding, removing or
        // reordering one silently calls a different function: nothing checks
        // the names. Every member below is declared even where unused, for
        // that reason alone.
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId,
                          [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);

        [return: MarshalAs(UnmanagedType.U4)]
        uint GetMonitorDevicePathCount();

        [return: MarshalAs(UnmanagedType.Struct)]
        Rect GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);

        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(Fit position);
        Fit GetPosition();
        void SetSlideshow(IntPtr items);
        IntPtr GetSlideshow();
        void SetSlideshowOptions(int options, uint slideshowTick);
        void GetSlideshowOptions(out int options, out uint slideshowTick);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, int direction);
        int GetStatus();
        void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    // The class is reached by CLSID rather than declared as a coclass: a
    // [ComImport] class with no [CoClass] on the interface will not cast, and
    // the compiler says only "cannot convert", which names neither cause nor cure.
    private static readonly Guid DesktopWallpaperClsid = new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD");

    private static IDesktopWallpaper? Open()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(DesktopWallpaperClsid);
            if (type is null) return null;

            return Activator.CreateInstance(type) as IDesktopWallpaper;
        }
        catch (Exception ex)
        {
            Log.Write($"wallpaper: the desktop would not answer ({ex.GetType().Name})");
            return null;
        }
    }

    /// <summary>Every screen the desktop will paint, or an empty list if it will not say.</summary>
    public static IReadOnlyList<Screen> Screens()
    {
        var desktop = Open();
        if (desktop is null) return [];

        var found = new List<Screen>();
        try
        {
            var count = desktop.GetMonitorDevicePathCount();
            for (uint i = 0; i < count; i++)
            {
                var id = desktop.GetMonitorDevicePathAt(i);

                // A path can be present and dark: a screen that is remembered but
                // not attached reports an empty rectangle rather than an error.
                var r = desktop.GetMonitorRECT(id);
                var w = r.Right - r.Left;
                var h = r.Bottom - r.Top;
                if (w <= 0 || h <= 0) continue;

                found.Add(new Screen(id, found.Count, w, h));
            }
        }
        catch (COMException ex)
        {
            Log.Write($"wallpaper: could not list screens (0x{ex.HResult:X8})");
        }
        finally
        {
            Release(desktop);
        }

        return found;
    }

    /// <summary>The picture now on a screen, or null. Pass null for "whatever is first".</summary>
    public static string? Current(string? screenId)
    {
        var desktop = Open();
        if (desktop is null) return null;

        try
        {
            var path = desktop.GetWallpaper(screenId);
            return string.IsNullOrEmpty(path) ? null : path;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Release(desktop);
        }
    }

    /// <summary>Puts a picture on one screen, or on all of them when screenId is null.</summary>
    public static bool Set(string? screenId, string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var desktop = Open();
        if (desktop is null) return false;

        try
        {
            desktop.SetWallpaper(screenId, path);
            return true;
        }
        catch (COMException ex)
        {
            Log.Write($"wallpaper: the desktop refused '{System.IO.Path.GetFileName(path)}' (0x{ex.HResult:X8})");
            return false;
        }
        finally
        {
            Release(desktop);
        }
    }

    /// <summary>How pictures are laid out. One setting for the whole desktop, not per screen.</summary>
    public static Fit Layout
    {
        get
        {
            var desktop = Open();
            if (desktop is null) return Fit.Fill;
            try { return desktop.GetPosition(); }
            catch (COMException) { return Fit.Fill; }
            finally { Release(desktop); }
        }

        set
        {
            var desktop = Open();
            if (desktop is null) return;
            try { desktop.SetPosition(value); }
            catch (COMException ex) { Log.Write($"wallpaper: layout refused (0x{ex.HResult:X8})"); }
            finally { Release(desktop); }
        }
    }

    private static void Release(IDesktopWallpaper? desktop)
    {
        if (desktop is not null) Marshal.ReleaseComObject(desktop);
    }
}
