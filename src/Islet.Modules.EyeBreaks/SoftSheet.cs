// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.EyeBreaks;

/// <summary>
/// The screens, softly darker. Clicks and typing go on underneath as if it were not there, and
/// Windows takes it away by itself if Islet is closed or stops working.
///
/// A plain black window of a kind Windows draws itself. A WPF window would hold two pictures the
/// size of the screens for something that is one colour.
/// </summary>
internal sealed partial class SoftSheet : IDisposable
{
    /// <summary>Dark enough to be noticed. What is underneath can still be read.</summary>
    internal const double Darkest = 0.45;

    private static readonly TimeSpan Fade = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(40);

    private readonly IntPtr _window;

    /// <summary>Only while it gets darker, which is a second.</summary>
    private readonly DispatcherTimer _timer;
    private int _step;

    internal SoftSheet(ScreenRect area)
    {
        const int popup = unchecked((int)0x80000000);
        const int black = 0x0004;
        const int topmost = 0x8, clicksGoThrough = 0x20, tool = 0x80, layered = 0x80000, neverActive = 0x8000000;

        // Not translated: STATIC is what Windows calls this kind of window.
        _window = CreateWindow(
            topmost | clicksGoThrough | tool | layered | neverActive, "STATIC", Tr("Islet: eye break, screens dimmed"), popup | black,
            area.Left, area.Top, area.Width, area.Height, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        // Or the taskbar steps back, as it does for a film.
        SetProp(_window, "NonRudeHWND", 1);
        Show(0);
        const uint inPlace = 0x0001 | 0x0002 | 0x0010 | 0x0040;
        SetWindowPos(_window, new IntPtr(-1), 0, 0, 0, 0, inPlace);

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = Step };
        _timer.Tick += (_, _) => Darker();
        if (SystemParameters.ClientAreaAnimation) _timer.Start();
        else Show(Darkest);
    }

    internal IntPtr Handle => _window;

    internal static ScreenRect Everything(IReadOnlyList<ScreenInfo> screens) => screens.Count == 0 ? default : new ScreenRect(
        screens.Min(s => s.Bounds.Left), screens.Min(s => s.Bounds.Top), screens.Max(s => s.Bounds.Right), screens.Max(s => s.Bounds.Bottom));

    private void Darker()
    {
        var along = Math.Min(1, ++_step * Step / Fade);
        Show(Darkest * along);
        if (along >= 1) _timer.Stop();
    }

    private void Show(double amount) => SetLayeredWindowAttributes(_window, 0, (byte)Math.Round(amount * 255), 2);

    public void Dispose()
    {
        _timer.Stop();
        DestroyWindow(_window);
    }

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateWindow(
        int exStyle, string name, string title, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr extra);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "SetPropW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProp(IntPtr window, string name, IntPtr value);
}
