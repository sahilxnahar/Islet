// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Palette.Search;

/// <summary>
/// What somebody copied, found from the palette, and only when they say so.
///
/// Saying so is typing "clip:". With a colon, because without one it is the beginning of
/// Clip Studio and of "clipboard", and what somebody copied would be on the screen, in
/// front of whoever is looking, because of an app they were opening. The row that says
/// "Search the clipboard history" does no more than type it for them, so there is one way
/// in, and finding the row teaches it.
/// </summary>
internal static class Clips
{
    public const string Prefix = "clip:";

    public static bool IsAskedFor(string query, out string wanted)
    {
        var asked = query.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        wanted = asked ? query[Prefix.Length..].Trim() : string.Empty;
        return asked;
    }

    /// <summary>Below the command that opens the history's own window, which has the whole of it.</summary>
    public static PaletteCommand WayIn { get; } = new()
    {
        Id = "clipboard.search",
        Title = "Search the clipboard history",
        Subtitle = "Or type clip: and part of what you copied",
        Glyph = "\uE721",
        Keywords = "copy paste copied clips find earlier past",
        Weight = -10,
        RefillsSearchOnly = true,
        Run = () => CommandOutcome.Search(Prefix + " "),
    };

    public static IEnumerable<PaletteCommand> Rows(
        IPrivateHistory history, string wanted, int most, IntPtr windowInFront, Func<PrivateItem, RowIcon?> pictureOf)
    {
        IReadOnlyList<PrivateItem> found;
        try
        {
            found = history.Find(wanted, most);
        }
        catch (Exception ex)
        {
            // What sort and no more, as everywhere that has private text in hand.
            Log.Write($"Palette: could not search the clipboard history ({ex.GetType().Name})");
            found = [];
        }

        return found.Select(item => new PaletteCommand
        {
            // The same for each, because this goes in the log if one goes wrong.
            Id = "clip",
            Title = item.Title,
            Subtitle = item.Subtitle,
            Glyph = item.Glyph,
            Picture = pictureOf(item),
            KeptOutOfRecent = true,
            Verb = windowInFront == IntPtr.Zero ? "copy" : "paste",
            Run = () => Said(item.Paste(windowInFront)),
            Second = new SecondAction("only copy", () => Said(item.Copy())),
        });
    }

    public static PaletteCommand Off(PaletteHost host, IModule history) => new()
    {
        Id = "clips-off",
        Title = "The clipboard history is off",
        Subtitle = "What you copy is not kept until you turn it on. Enter opens its page",
        Glyph = "\uE946",
        KeptOutOfRecent = true,
        OpensWindow = true,
        Verb = "open its page",
        Run = () =>
        {
            host.OpenPage(history.Name);
            return CommandOutcome.Done;
        },
    };

    private static CommandOutcome Said(string? message) => message is null ? CommandOutcome.Done : CommandOutcome.Say(message);
}

/// <summary>
/// The small pictures beside the clips that are pictures, read and decoded off the UI
/// thread and only for the rows on show. Gone when the palette closes.
/// </summary>
internal sealed class ClipPictures : IDisposable
{
    /// <summary>Twice what the row gives it, for a screen at 200%.</summary>
    private const int Width = 192, Height = 68;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, (RowIcon Row, Func<byte[]?> Read)> _pictures = new(StringComparer.Ordinal);
    private LatestWorker? _worker;

    /// <summary>The place a picture will be, there already or not. Null for a clip that is not one.</summary>
    public RowIcon? For(PrivateItem item)
    {
        if (item.Picture is not { } read) return null;
        if (!_pictures.TryGetValue(item.Key, out var known)) _pictures[item.Key] = known = (new RowIcon(), read);
        return known.Row;
    }

    public void Fetch(IReadOnlyList<RowIcon> shown)
    {
        var missing = _pictures.Values.Where(picture => !picture.Row.HasImage && shown.Contains(picture.Row)).ToList();
        if (missing.Count == 0) return;

        // WPF gives a thread that decodes a picture a dispatcher and a window of its own,
        // which outlive it unless they are ended.
        _worker ??= new LatestWorker("Palette: pictures")
        {
            Closing = () => Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown(),
        };

        _worker.Do(stale =>
        {
            foreach (var (row, read) in missing)
            {
                if (stale()) return;
                if (Small(read) is { } image) _dispatcher.BeginInvoke(DispatcherPriority.Background, () => row.Show(image));
            }
        }, TimeSpan.Zero);
    }

    public void Dispose()
    {
        _worker?.Dispose();
        _worker = null;
        _pictures.Clear();
    }

    private static BitmapImage? Small(Func<byte[]?> read)
    {
        try
        {
            if (read() is not { Length: > 24 } png) return null;

            // A PNG says how big it is in the same place every time.
            var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
            var height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));

            using var stream = new MemoryStream(png, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;

            // Whichever side is the one in the way, or a long thin one comes out enormous.
            if ((long)width * Height > (long)height * Width) image.DecodePixelWidth = Math.Min(width, Width);
            else image.DecodePixelHeight = Math.Min(height, Height);

            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Log.Write($"Palette: a picture from the clipboard history could not be drawn ({ex.GetType().Name})");
            return null;
        }
    }
}
