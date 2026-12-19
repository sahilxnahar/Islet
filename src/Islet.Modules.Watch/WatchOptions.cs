// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Modules.Watch;

/// <summary>
/// One saved watch: which window, which part of it, and what to call it.
/// </summary>
internal sealed class WatchEntry
{
    /// <summary>
    /// Stable across edits and renames, so the file can say which watch is the
    /// active one without pointing at a name that is about to change.
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>What the user calls it. Never used for matching.</summary>
    public string Name { get; set; } = "Watch";

    /// <summary>The title pattern this watch attaches by. See <see cref="WindowPattern"/>.</summary>
    public string Pattern { get; set; } = "*";

    /// <summary>
    /// The process the window must belong to, without the extension, or null for
    /// any. Narrowing by process is what stops "* - Notepad" attaching to a browser
    /// tab that happens to be reading about Notepad.
    /// </summary>
    public string? Process { get; set; }

    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    /// <summary>
    /// How big the window's frame was when the region was chosen. Kept so the file
    /// records what the numbers above meant, and so a region that no longer fits
    /// can be reported as clipped rather than silently trimmed.
    /// </summary>
    public int FrameWidth { get; set; }

    public int FrameHeight { get; set; }

    /// <summary>Frames a second for this watch. See <see cref="FrameClock"/>.</summary>
    public int Fps { get; set; } = FrameClock.DefaultFps;

    [JsonIgnore]
    public PixelRect Region
    {
        get => new(X, Y, Width, Height);
        set
        {
            X = value.X;
            Y = value.Y;
            Width = value.Width;
            Height = value.Height;
        }
    }
}

/// <summary>
/// Every watch, in <c>%APPDATA%\Islet\watch.json</c>.
///
/// Its own file rather than Islet.Core's shared settings, the same reasoning as the
/// Display module's: this is a growing list of records with a shape of its own, and
/// a user who wants to hand-edit or delete their watches should be able to find and
/// delete exactly that.
///
/// Nothing captured is ever written here. The file holds a title pattern, a process
/// name and four numbers; no image, no pixel, no window content of any kind ever
/// reaches disk.
/// </summary>
internal sealed class WatchOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // The file is meant to be opened and edited. Somebody adjusting a region by
        // hand will type "width" rather than "Width" as often as not, and a reader
        // that silently dropped the whole watch for it would be a nasty little
        // puzzle. Writing stays PascalCase, as everywhere else in the suite.
        PropertyNameCaseInsensitive = true,
    };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "watch.json");

    public List<WatchEntry> Watches { get; set; } = [];

    /// <summary>
    /// The <see cref="WatchEntry.Id"/> of the one currently showing, or null.
    ///
    /// One at a time is a deliberate limit rather than a shortcut. Each live watch
    /// is a capture session, a frame pool and a staging texture, and the island has
    /// room to show one region legibly; two would halve both.
    /// </summary>
    public string? ActiveId { get; set; }

    /// <summary>
    /// The watch the <see cref="ActiveId"/> points at, or null when it points at
    /// nothing — a watch deleted by hand out of the file, say.
    /// </summary>
    internal WatchEntry? Active =>
        ActiveId is null ? null : Watches.Find(w => w.Id == ActiveId);

    internal static WatchOptions Load() => Load(FilePath);

    internal static WatchOptions Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new WatchOptions();

            var text = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<WatchOptions>(text, Json) ?? new WatchOptions();
            loaded.Repair();
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Core.Log.Write($"watch: settings unreadable ({ex.GetType().Name}), using defaults");
            return new WatchOptions();
        }
    }

    /// <summary>
    /// Makes a file written by a newer version, an older one or a text editor safe
    /// to use. Everything here is a value that would otherwise reach the capture
    /// path and have to be defended against there instead.
    /// </summary>
    internal void Repair()
    {
        Watches ??= [];

        // A null entry is what a trailing comma in a hand-edited array deserialises
        // to, and it would be a null reference on the first redraw.
        Watches.RemoveAll(w => w is null);

        foreach (var watch in Watches)
        {
            watch.Id = string.IsNullOrWhiteSpace(watch.Id) ? Guid.NewGuid().ToString("N") : watch.Id;
            watch.Name = string.IsNullOrWhiteSpace(watch.Name) ? "Watch" : watch.Name;
            watch.Pattern = string.IsNullOrWhiteSpace(watch.Pattern) ? "*" : watch.Pattern;
            watch.Fps = Math.Clamp(watch.Fps, FrameClock.MinimumFps, FrameClock.MaximumFps);

            // A negative origin is legal on the way in — the region is clamped
            // against whatever frame turns up — but a negative size is not: it
            // would make Right smaller than X and every comparison downstream read
            // backwards.
            if (watch.Width < 0) watch.Width = 0;
            if (watch.Height < 0) watch.Height = 0;
            if (watch.Process is { Length: 0 }) watch.Process = null;
        }

        if (ActiveId is not null && !Watches.Exists(w => w.Id == ActiveId)) ActiveId = null;
    }

    internal void Save() => Save(FilePath);

    internal void Save(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Write($"watch: settings not saved ({ex.GetType().Name})");
        }
    }
}
