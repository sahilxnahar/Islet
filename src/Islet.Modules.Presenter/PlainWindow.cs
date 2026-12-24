// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>
/// A window with nothing of WPF in it, for the ones that are one picture or one colour. A WPF
/// window the size of the screen holds two pictures of the screen; the sheet that dims holds none.
///
/// It never takes the keyboard, is never on the taskbar or in Alt+Tab, and Windows removes it by
/// itself when this program ends, however it ends.
/// </summary>
internal class PlainWindow : IDisposable
{
    private const string ClassName = "Islet.Presenter";

    /// <summary>Held for good: Windows keeps the pointer for as long as the class exists.</summary>
    private static readonly Procedure Shared = OnMessage;
    private static readonly ConcurrentDictionary<IntPtr, PlainWindow> Open = new();
    private static readonly Lock Gate = new();
    private static bool _registered;

    internal PlainWindow(string title, ScreenRect bounds, int exStyle, bool messageOnly = false)
    {
        Register();
        Bounds = bounds;
        Handle = NativeMethods.CreateWindow(
            exStyle | NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow, ClassName, title, NativeMethods.WsPopup,
            bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            messageOnly ? NativeMethods.MessageOnly : IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
        if (Handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastPInvokeError());
        Open[Handle] = this;
        NativeMethods.NotAFullScreenProgram(Handle);
    }

    internal IntPtr Handle { get; private set; }

    internal ScreenRect Bounds { get; private set; }

    /// <summary>Null from it leaves the message to Windows.</summary>
    internal Func<int, IntPtr, IntPtr, IntPtr?>? Hears { get; set; }

    internal void Place(ScreenRect bounds, IntPtr after = default, uint flags = 0)
    {
        Bounds = bounds;
        NativeMethods.SetWindowPos(
            Handle, after, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            NativeMethods.SwpNoActivate | flags | (after == default ? NativeMethods.SwpNoZOrder : 0));
    }

    internal void Show() => Flags(NativeMethods.SwpShow);

    internal void Hide() => Flags(NativeMethods.SwpHide);

    private void Flags(uint which) => NativeMethods.SetWindowPos(
        Handle, IntPtr.Zero, 0, 0, 0, 0,
        which | NativeMethods.SwpNoActivate | NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder);

    public virtual void Dispose()
    {
        if (Handle == IntPtr.Zero) return;
        Open.TryRemove(Handle, out _);
        NativeMethods.DestroyWindow(Handle);
        Handle = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    private static void Register()
    {
        lock (Gate)
        {
            if (_registered) return;
            var name = Marshal.StringToHGlobalUni(ClassName);
            try
            {
                const int arrow = 32512, black = 4;
                var definition = new NativeMethods.WindowClass
                {
                    Size = Marshal.SizeOf<NativeMethods.WindowClass>(),
                    Procedure = Marshal.GetFunctionPointerForDelegate(Shared),
                    Instance = NativeMethods.GetModuleHandle(IntPtr.Zero),
                    Cursor = NativeMethods.LoadCursor(IntPtr.Zero, arrow),
                    Background = NativeMethods.GetStockObject(black),
                    Name = name,
                };
                if (NativeMethods.RegisterClass(in definition) == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
                _registered = true;
            }
            finally
            {
                Marshal.FreeHGlobal(name);
            }
        }
    }

    private static IntPtr OnMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (Open.TryGetValue(window, out var one) && one.Hears?.Invoke((int)message, wParam, lParam) is { } answer) return answer;
        }
        catch (Exception ex)
        {
            // Nothing may escape into Windows, which would end the whole program.
            Log.Write($"presenter: a window of its own went wrong ({ex.GetType().Name}: {ex.Message})");
        }

        return message == NativeMethods.WmMouseActivate
            ? NativeMethods.DoNotActivate
            : NativeMethods.DefWindowProc(window, message, wParam, lParam);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr Procedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}

/// <summary>A picture in memory that Windows can copy from and to.</summary>
internal sealed class Picture : IDisposable
{
    private readonly IntPtr _bitmap;
    private readonly IntPtr _before;

    private Picture(int width, int height)
    {
        Width = width;
        Height = height;

        // Negative, so that the first row is the top one.
        var info = new NativeMethods.BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        Dc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);
        _bitmap = NativeMethods.CreateDIBSection(Dc, in info, 0, out var bits, IntPtr.Zero, 0);
        Bits = bits;
        if (_bitmap != IntPtr.Zero) _before = NativeMethods.SelectObject(Dc, _bitmap);
    }

    internal int Width { get; }

    internal int Height { get; }

    internal IntPtr Dc { get; }

    internal IntPtr Bits { get; }

    /// <summary>One screen, as it is this moment. Null if Windows would not give it.</summary>
    internal static Picture? OfScreen(ScreenRect area)
    {
        var picture = new Picture(area.Width, area.Height);
        var screen = NativeMethods.GetDC(IntPtr.Zero);
        try
        {
            if (picture.Bits != IntPtr.Zero && screen != IntPtr.Zero &&
                NativeMethods.BitBlt(picture.Dc, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, NativeMethods.SrcCopy))
            {
                NativeMethods.GdiFlush();
                return picture;
            }
        }
        finally
        {
            if (screen != IntPtr.Zero) _ = NativeMethods.ReleaseDC(IntPtr.Zero, screen);
        }

        picture.Dispose();
        Log.Write("presenter: the screen could not be copied, so there is no zoom");
        return null;
    }

    /// <param name="pixels">Blue, green, red and alpha, already multiplied by the alpha.</param>
    internal static Picture Of(byte[] pixels, int width, int height)
    {
        var picture = new Picture(width, height);
        if (picture.Bits != IntPtr.Zero) Marshal.Copy(pixels, 0, picture.Bits, width * height * 4);
        return picture;
    }

    public void Dispose()
    {
        if (_before != IntPtr.Zero) NativeMethods.SelectObject(Dc, _before);
        if (_bitmap != IntPtr.Zero) NativeMethods.DeleteObject(_bitmap);
        NativeMethods.DeleteDC(Dc);
    }
}
