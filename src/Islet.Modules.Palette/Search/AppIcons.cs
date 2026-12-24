// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Islet.Modules.Palette.Search;

/// <summary>A picture for a row, which may turn up after the row does.</summary>
public sealed class RowIcon : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ImageSource? Image { get; private set; }

    public bool HasImage => Image is not null;

    internal void Show(ImageSource image)
    {
        Image = image;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasImage)));
    }
}

/// <summary>
/// The icons of the apps on show, fetched off the UI thread and only for those.
///
/// Kept while the palette is open and a few beyond that: a kilobyte or four each, and
/// asked for again it takes Windows some milliseconds to draw one.
/// </summary>
internal sealed class AppIcons : IDisposable
{
    private const int Pixels = 32;
    private const int Kept = 64;
    private const int IconOnly = 0x4;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, RowIcon> _icons = new(StringComparer.Ordinal);
    private LatestWorker? _worker;

    /// <summary>The place an app's icon will be, there already or not.</summary>
    public RowIcon For(InstalledApp app)
    {
        if (!_icons.TryGetValue(app.Id, out var icon)) _icons[app.Id] = icon = new RowIcon();
        return icon;
    }

    /// <summary>Fetches the ones missing from what is on show now, and forgets about any it was still fetching.</summary>
    public void Fetch(IReadOnlyList<RowIcon> shown)
    {
        var missing = _icons.Where(pair => !pair.Value.HasImage && shown.Contains(pair.Value)).ToList();
        if (missing.Count == 0) return;

        _worker ??= new LatestWorker("Palette: icons");
        _worker.Do(stale =>
        {
            foreach (var (id, icon) in missing)
            {
                if (stale()) return;
                if (Drawn(id) is not { } pixels) continue;

                // Made into a picture over there, because WPF would otherwise give this
                // thread a dispatcher and a window that outlive it.
                _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    //
                    // The colours come as they are and not already dimmed by how clear
                    // they are, which would leave light edges round nearly every icon.
                    var image = BitmapSource.Create(Pixels, Pixels, 96, 96, PixelFormats.Bgra32, null, pixels, Pixels * 4);
                    image.Freeze();
                    icon.Show(image);
                });
            }
        }, TimeSpan.Zero);
    }

    /// <summary>Ends the thread, and keeps no more pictures than are worth keeping.</summary>
    public void Rest()
    {
        _worker?.Dispose();
        _worker = null;

        foreach (var (id, _) in _icons.Where(pair => !pair.Value.HasImage).ToList()) _icons.Remove(id);
        if (_icons.Count > Kept) _icons.Clear();
    }

    public void Dispose()
    {
        Rest();
        _icons.Clear();
    }

    private static byte[]? Drawn(string id)
    {
        if (Native.SHCreateItemFromParsingName("shell:AppsFolder\\" + id, IntPtr.Zero, typeof(Native.IShellItem2).GUID, out var item) != 0 || item is null)
            return null;

        try
        {
            var size = new Native.Size { Width = Pixels, Height = Pixels };
            if (item is not Native.IShellItemImageFactory drawing || drawing.GetImage(size, IconOnly, out var bitmap) != 0) return null;

            var screen = Native.GetDC(IntPtr.Zero);
            try
            {
                // Top row first, which is what a height below nought asks for.
                var header = new Native.BitmapHeader { Size = 40, Width = Pixels, Height = -Pixels, Planes = 1, Bits = 32 };
                var pixels = new byte[Pixels * Pixels * 4];
                return Native.GetDIBits(screen, bitmap, 0, Pixels, pixels, ref header, 0) == Pixels ? pixels : null;
            }
            finally
            {
                _ = Native.ReleaseDC(IntPtr.Zero, screen);
                Native.DeleteObject(bitmap);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }
}
