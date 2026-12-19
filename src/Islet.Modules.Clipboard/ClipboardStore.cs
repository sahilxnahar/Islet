// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Clipboard;

/// <summary>
/// The history itself: the list, the file it lives in, and the rules for what gets
/// thrown away.
///
/// It is an <see cref="ObservableCollection{T}"/> rather than a list plus a refresh
/// because the window is open while new things are copied, and a user watching the
/// list should see the thing they just copied appear at the top of it.
/// </summary>
internal sealed class ClipboardStore
{
    /// <summary>
    /// Images sit beside clipboard.json as ordinary PNGs rather than base64 inside
    /// it. That keeps the JSON small enough to load in milliseconds at start-up, and
    /// it means a user who wants to know what Islet is keeping can open the folder
    /// and look.
    /// </summary>
    internal static string ImageDirectory { get; } = Path.Combine(Log.Directory, "clipboard-images");

    private static string FilePath => Path.Combine(Log.Directory, "clipboard.json");

    private readonly ClipboardOptions _options;

    public ClipboardStore(ClipboardOptions options) => _options = options;

    public ObservableCollection<ClipboardEntry> Entries { get; } = [];

    /// <summary>Raised when the list changed in a way worth writing to disk.</summary>
    public event EventHandler? Changed;

    // ------------------------------------------------------------------

    /// <summary>
    /// Records a new entry, or moves the matching one to the top. Returns the entry
    /// that ended up at the top so the caller can log that something happened
    /// without logging what it was.
    /// </summary>
    public ClipboardEntry Add(ClipboardEntry entry)
    {
        var existing = FindDuplicate(entry);
        if (existing is not null)
        {
            // Re-copying something is a vote for it, so it goes back to the top with
            // a fresh timestamp. The pin survives, because the user set it.
            existing.CapturedUtc = entry.CapturedUtc;
            existing.SourceApp ??= entry.SourceApp;
            existing.RefreshTimestampText();

            var at = Entries.IndexOf(existing);
            if (at > 0) Entries.Move(at, 0);

            // The incoming image was written to disk before we knew it was a
            // duplicate; delete it rather than leave an orphan behind.
            if (entry.Kind == ClipboardEntryKind.Image && entry.ImageFile != existing.ImageFile)
                DeleteImage(entry);

            Changed?.Invoke(this, EventArgs.Empty);
            return existing;
        }

        Entries.Insert(0, entry);
        Trim();
        Changed?.Invoke(this, EventArgs.Empty);
        return entry;
    }

    public void Remove(ClipboardEntry entry)
    {
        if (!Entries.Remove(entry)) return;

        DeleteImage(entry);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        foreach (var entry in Entries) DeleteImage(entry);

        Entries.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private ClipboardEntry? FindDuplicate(ClipboardEntry entry) => entry.Kind switch
    {
        ClipboardEntryKind.Text => Entries.FirstOrDefault(e =>
            e.Kind == ClipboardEntryKind.Text &&
            string.Equals(e.Text, entry.Text, StringComparison.Ordinal)),

        ClipboardEntryKind.Image => entry.ImageHash is null ? null : Entries.FirstOrDefault(e =>
            e.Kind == ClipboardEntryKind.Image &&
            string.Equals(e.ImageHash, entry.ImageHash, StringComparison.Ordinal)),

        _ => null,
    };

    /// <summary>
    /// Drops the oldest entries past the caps. Pinned entries are skipped entirely:
    /// the whole point of a pin is that the thing survives, and an entry that
    /// quietly vanished after being pinned would be worse than no pin at all.
    /// </summary>
    private void Trim()
    {
        TrimBy(e => !e.IsPinned, Math.Max(1, _options.MaxEntries));
        TrimBy(e => !e.IsPinned && e.Kind == ClipboardEntryKind.Image, Math.Max(0, _options.MaxImageEntries));
    }

    /// <summary>
    /// Keeps the newest <paramref name="keep"/> entries that <paramref name="counts"/>
    /// accepts and removes the rest. The list is newest-first, so counting from the
    /// front is the same as keeping the most recent.
    /// </summary>
    private void TrimBy(Func<ClipboardEntry, bool> counts, int keep)
    {
        var seen = 0;

        for (var i = 0; i < Entries.Count; i++)
        {
            if (!counts(Entries[i])) continue;

            seen++;
            if (seen <= keep) continue;

            DeleteImage(Entries[i]);
            Entries.RemoveAt(i);
            i--;
        }
    }

    private static void DeleteImage(ClipboardEntry entry)
    {
        var path = entry.FullImagePath;
        if (path is null) return;

        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not delete a stored image: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------

    public void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;

            var json = File.ReadAllText(FilePath);
            var file = JsonSerializer.Deserialize(json, ClipboardFileJson.Default.ClipboardFile);
            if (file?.Entries is null) return;

            foreach (var entry in file.Entries)
            {
                // An entry whose PNG went missing — a half-deleted folder, a sync
                // tool — would be a blank row that cannot be pasted. Drop it.
                if (entry.Kind == ClipboardEntryKind.Image &&
                    (entry.FullImagePath is null || !File.Exists(entry.FullImagePath)))
                {
                    continue;
                }

                Entries.Add(entry);
            }

            Log.Write($"clipboard: loaded {Entries.Count} entries");
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not read the history: {ex.Message}");
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);

            var file = new ClipboardFile { Entries = [.. Entries] };
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(file, ClipboardFileJson.Default.ClipboardFile));
            File.Move(temp, FilePath, overwrite: true);

            RemoveOrphanImages();
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not save the history: {ex.Message}");
        }
    }

    /// <summary>
    /// A PNG with no entry pointing at it is a copied image the user can no longer
    /// see and did not ask to keep. Leaving it on disk would be a quiet leak of both
    /// space and privacy.
    /// </summary>
    private void RemoveOrphanImages()
    {
        try
        {
            if (!Directory.Exists(ImageDirectory)) return;

            var live = Entries
                .Where(e => e.ImageFile is not null)
                .Select(e => e.ImageFile!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var path in Directory.EnumerateFiles(ImageDirectory, "*.png"))
            {
                if (live.Contains(Path.GetFileName(path))) continue;
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not tidy the image folder: {ex.Message}");
        }
    }
}

internal sealed class ClipboardFile
{
    /// <summary>Bumped if the shape ever changes, so an old file can be migrated.</summary>
    public int Version { get; set; } = 1;

    public List<ClipboardEntry> Entries { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ClipboardFile))]
internal sealed partial class ClipboardFileJson : JsonSerializerContext;
