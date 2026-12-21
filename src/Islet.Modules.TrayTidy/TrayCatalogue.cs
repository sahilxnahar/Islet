// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.TrayTidy;

/// <summary>
/// One row as the user sees it: a live icon from the shell, joined to whatever
/// Windows has recorded about it in the registry.
/// </summary>
internal sealed class TrayItem
{
    /// <summary>The accessible name, which is the icon's current tooltip.</summary>
    public required string Name { get; init; }

    /// <summary>First line only — several applications put status on later lines.</summary>
    public string Title => Name.Split('\n', 2)[0].Trim();

    /// <summary>Anything after the first line, shown smaller. Often empty.</summary>
    public string Detail
    {
        get
        {
            var parts = Name.Split('\n', 2);
            return parts.Length < 2 ? string.Empty : parts[1].Replace("\n", " ", StringComparison.Ordinal).Trim();
        }
    }

    public TrayPlacement Placement { get; init; }

    public bool IsHidden => Placement == TrayPlacement.Hidden;

    /// <summary>The registry record, when one could be matched. Often null.</summary>
    public NotifyIconEntry? Entry { get; init; }

    /// <summary>The icon, decoded from the registry snapshot. Null when unmatched.</summary>
    public ImageSource? Icon { get; init; }

    /// <summary>What the registry currently says about this icon being promoted.</summary>
    public bool IsPinned => Entry?.IsPromoted == 1;

    /// <summary>Shown in the settings list under the name.</summary>
    public string Source => Entry is null ? "no registry record" : Entry.ExecutableName;

    /// <summary>
    /// The row in words, for a screen reader.
    ///
    /// <para>A row of an ItemsControl has no name of its own, so without this
    /// it is announced as the bound object's ToString —
    /// "Islet.Modules.TrayTidy.TrayItem" — identically for every icon in the
    /// list, which is the whole content of both of the lists this type appears
    /// in.</para>
    ///
    /// <para>Whether an icon is hidden is shown on screen by which list it is
    /// in, and that is not something a screen reader conveys, so it is said.</para>
    /// </summary>
    public string Spoken
    {
        get
        {
            var where = IsHidden ? "Hidden" : "On the taskbar";
            return Detail.Length == 0 ? $"{Title}. {where}" : $"{Title}. {Detail}. {where}";
        }
    }
}

/// <summary>
/// Joins the two halves of the picture: what the shell is showing (UI Automation,
/// live and authoritative but icon-less) and what the registry remembers (icon
/// bitmaps and executable paths, but no idea what is on screen right now).
///
/// Neither source is sufficient alone, and the join is by name, which is a guess.
/// It is a good guess — the registry's recorded tooltip is usually a prefix of the
/// live one — but a row with no icon means the guess failed, not that something is
/// broken, and the UI is written to look unremarkable when that happens.
/// </summary>
internal static class TrayCatalogue
{
    /// <summary>
    /// Everything currently in the hidden-icons flyout. Opening the flyout is
    /// visible to the user, so this is called on demand rather than on a timer.
    /// </summary>
    internal static IReadOnlyList<TrayItem> Hidden() => Join(TrayScanner.ReadHidden());

    /// <summary>Everything the shell is showing, taskbar and flyout together.</summary>
    internal static IReadOnlyList<TrayItem> All()
    {
        var live = new List<LiveTrayIcon>(TrayScanner.ReadTaskbar());
        live.AddRange(TrayScanner.ReadHidden());
        return Join(live);
    }

    private static List<TrayItem> Join(IEnumerable<LiveTrayIcon> live)
    {
        var entries = NotifyIconRegistry.Read();
        var items = new List<TrayItem>();

        foreach (var icon in live)
        {
            var entry = Match(entries, icon.Name);

            items.Add(new TrayItem
            {
                Name = icon.Name,
                Placement = icon.Placement,
                Entry = entry,
                Icon = entry is null ? null : Decode(entry.IconSnapshot),
            });
        }

        return items;
    }

    /// <summary>
    /// Finds the registry row for a live icon.
    ///
    /// Three passes, each weaker than the last: an exact tooltip match, then a
    /// prefix match (the registry keeps "ShareX" where the live icon now says
    /// "ShareX 22.5"), then the executable name appearing in the live name. A row
    /// that matches none of them is left unmatched rather than guessed at, because
    /// a wrong icon is worse than no icon.
    /// </summary>
    private static NotifyIconEntry? Match(IReadOnlyList<NotifyIconEntry> entries, string liveName)
    {
        var first = liveName.Split('\n', 2)[0].Trim();
        if (first.Length == 0) return null;

        foreach (var e in entries)
        {
            if (e.Tooltip.Length > 0
                && string.Equals(e.Tooltip.Trim(), first, StringComparison.OrdinalIgnoreCase))
            {
                return e;
            }
        }

        foreach (var e in entries)
        {
            var tip = e.Tooltip.Trim();
            if (tip.Length >= 3 && first.StartsWith(tip, StringComparison.OrdinalIgnoreCase))
            {
                return e;
            }
        }

        foreach (var e in entries)
        {
            var exe = e.ExecutableName;
            if (exe.Length >= 4 && first.Contains(exe, StringComparison.OrdinalIgnoreCase))
            {
                return e;
            }
        }

        return null;
    }

    /// <summary>
    /// Turns the registry's <c>IconSnapshot</c> blob into something WPF can draw.
    /// The blob is a PNG — the bytes begin with the PNG signature — so this is a
    /// plain decode, frozen so the image can cross threads.
    /// </summary>
    private static BitmapImage? Decode(byte[]? png)
    {
        if (png is null || png.Length < 8) return null;

        try
        {
            using var stream = new MemoryStream(png, writable: false);

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();

            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or IOException)
        {
            // Not a format WIC knows. The row simply shows no icon.
            return null;
        }
    }
}
