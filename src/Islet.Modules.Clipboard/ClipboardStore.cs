// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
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
    /// Images sit beside the history as files of their own rather than base64 inside
    /// it, which keeps the history small enough to load in milliseconds at start-up.
    /// Both are encrypted for this Windows account; see <see cref="AtRest"/>.
    /// </summary>
    internal static string ImageDirectory { get; } = Path.Combine(Log.Directory, "clipboard-images");

    /// <summary>
    /// Not clipboard.json, which is what it was called while it was readable. A new
    /// name means an older Islet put back by hand starts with an empty history
    /// instead of failing to parse this one and saving over it.
    /// </summary>
    internal static string FilePath => Path.Combine(Log.Directory, "clipboard.dat");

    /// <summary>Where the history was kept, unencrypted, up to 0.2.0.</summary>
    internal static string PlainFilePath => Path.Combine(Log.Directory, "clipboard.json");

    internal const string ImageExtension = ".dat";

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
        var plain = !File.Exists(FilePath);
        var path = plain ? PlainFilePath : FilePath;

        try
        {
            if (!File.Exists(path)) return;

            var json = AtRest.Open(File.ReadAllBytes(path));

            // File.ReadAllText used to swallow a byte-order mark; the parser does not.
            var text = json.AsSpan();
            if (text.StartsWith("\uFEFF"u8)) text = text[3..];

            var file = JsonSerializer.Deserialize(text, ClipboardFileJson.Default.ClipboardFile);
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

                if (plain) ProtectImage(entry);

                Entries.Add(entry);
            }

            Log.Write($"clipboard: loaded {Entries.Count} entries");

            // Now rather than at the next copy: until this has run, the readable
            // file is still there.
            if (plain) Save();
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException)
        {
            // Damaged, or encrypted for an account that is not this one any more.
            // The next save would write over it, so it is put aside first.
            Log.Write($"clipboard: the history could not be opened ({ex.GetType().Name}); it was set aside");
            SetAside(path);
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not read the history: {ex.Message}");
        }
    }

    private static void SetAside(string path)
    {
        try
        {
            File.Move(path, path + ".unreadable", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"clipboard: could not set the history aside: {ex.GetType().Name}");
        }
    }

    /// <summary>Encrypts an image kept by an older Islet, under a name that says it is not a PNG.</summary>
    private static void ProtectImage(ClipboardEntry entry)
    {
        if (entry.FullImagePath is not { } old || entry.ImageFile is null) return;

        try
        {
            var name = Path.ChangeExtension(entry.ImageFile, ImageExtension);
            AtRest.WriteFile(Path.Combine(ImageDirectory, name), AtRest.Open(File.ReadAllBytes(old)));
            entry.ImageFile = name;
            // The PNG itself has no entry pointing at it now, so the save removes it.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Log.Write($"clipboard: could not encrypt a stored image: {ex.GetType().Name}");
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);

            var file = new ClipboardFile { Entries = [.. Entries] };
            AtRest.WriteFile(FilePath, JsonSerializer.SerializeToUtf8Bytes(file, ClipboardFileJson.Default.ClipboardFile));

            // Only once the encrypted one is safely in place.
            File.Delete(PlainFilePath);

            RemoveOrphanImages();
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not save the history: {ex.Message}");
        }
    }

    /// <summary>
    /// An image with no entry pointing at it is a copied image the user can no longer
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

            foreach (var path in Directory.EnumerateFiles(ImageDirectory))
            {
                // Only the two kinds of file Islet has ever put here.
                if (Path.GetExtension(path) is not (".png" or ImageExtension)) continue;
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
