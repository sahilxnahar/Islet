// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>What is written to shelf.json. Versioned so a later shape can be read.</summary>
public sealed class ShelfFile
{
    public int Version { get; set; } = 1;

    public List<ShelfRecord> Items { get; set; } = [];
}

/// <summary>One line of shelf.json.</summary>
public sealed class ShelfRecord
{
    public string Path { get; set; } = "";

    public DateTime AddedUtc { get; set; }
}

/// <summary>
/// The shelf itself: an ordered list of paths, and the file it survives a restart in.
///
/// Three rules it will not bend on.
///
/// <list type="bullet">
/// <item><description>
/// It holds references. Nothing in this class reads or writes the files it lists,
/// and <see cref="Clear"/> in particular deletes nothing — the shelf is a place to
/// put things on their way somewhere else, and a shelf that could lose your work
/// when you tidied it would not be usable for that.
/// </description></item>
/// <item><description>
/// The same path twice is one entry. Dragging a file on again is a thing people do
/// when they are not sure it landed, and it should not leave a duplicate that then
/// gets dropped out twice.
/// </description></item>
/// <item><description>
/// A path that has stopped leading anywhere stays on the list, shown as missing.
/// Silently dropping it would hide the fact that a file you were about to move has
/// been renamed out from under you.
/// </description></item>
/// </list>
/// </summary>
public sealed class ShelfStore
{
    /// <summary>
    /// A cap, only so that a runaway drop — somebody selecting a whole drive — cannot
    /// write a hundred megabytes of JSON. Far above anything a person would stage by
    /// hand.
    /// </summary>
    public const int MaxItems = 500;

    private readonly string _directory;
    private readonly List<ShelfItem> _items = [];

    /// <summary>
    /// A shelf reading and writing shelf.json in <paramref name="directory"/>, or in
    /// %APPDATA%\Islet when that is null. The parameter exists for the checks, which
    /// must never touch the user's own shelf.
    /// </summary>
    public ShelfStore(string? directory = null) => _directory = directory ?? Log.Directory;

    /// <summary>Raised after anything is added, removed or cleared.</summary>
    public event EventHandler? Changed;

    public string FilePath => Path.Combine(_directory, "shelf.json");

    /// <summary>Oldest first, which is the order they were dropped on in.</summary>
    public IReadOnlyList<ShelfItem> Items => _items;

    public int Count => _items.Count;

    /// <summary>
    /// Puts paths on the shelf. Returns how many were new — the window uses it to
    /// say nothing happened when a drop was entirely duplicates.
    ///
    /// Anything that is not a path is ignored rather than rejected: a drop can carry
    /// several formats and only some of them are files.
    /// </summary>
    public int Add(IEnumerable<string> paths, DateTime? addedUtc = null)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var when = addedUtc ?? DateTime.UtcNow;
        var added = 0;

        foreach (var raw in paths)
        {
            if (_items.Count >= MaxItems) break;

            var path = ShelfItem.Normalise(raw);
            if (path is null) continue;
            if (Contains(path)) continue;

            _items.Add(new ShelfItem(path, when));
            added++;
        }

        if (added > 0) Changed?.Invoke(this, EventArgs.Empty);
        return added;
    }

    /// <summary>
    /// Windows paths are case-insensitive, so <c>C:\Work\a.txt</c> and
    /// <c>c:\work\A.TXT</c> are the same file and must be one entry.
    /// </summary>
    public bool Contains(string path)
    {
        var normalised = ShelfItem.Normalise(path);
        if (normalised is null) return false;

        foreach (var item in _items)
        {
            if (string.Equals(item.Path, normalised, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>Takes one thing off the shelf. The file is not touched.</summary>
    public bool Remove(string path)
    {
        var normalised = ShelfItem.Normalise(path);
        if (normalised is null) return false;

        var index = _items.FindIndex(i => string.Equals(i.Path, normalised, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;

        _items.RemoveAt(index);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Empties the shelf. Deletes nothing from disk, ever: this class has no code
    /// that removes a file, and the checks prove it with real files in a temporary
    /// folder.
    /// </summary>
    public void Clear()
    {
        if (_items.Count == 0) return;

        _items.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Drops the entries whose paths no longer lead anywhere. Called after a drag
    /// out that Explorer treated as a move, where the files have legitimately left —
    /// never on its own, because a file that has gone missing for any other reason
    /// should be shown as missing rather than quietly forgotten.
    /// </summary>
    public int RemoveMissing(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var removed = 0;
        foreach (var raw in paths)
        {
            var path = ShelfItem.Normalise(raw);
            if (path is null) continue;

            var index = _items.FindIndex(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
            if (index < 0 || _items[index].Exists) continue;

            _items.RemoveAt(index);
            removed++;
        }

        if (removed > 0) Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Reads shelf.json. A missing, empty, corrupt or newer-than-us file leaves an
    /// empty shelf rather than throwing: losing the list is a small misfortune, and
    /// taking the whole app down with it would be a larger one.
    /// </summary>
    public void Load()
    {
        _items.Clear();

        try
        {
            if (!File.Exists(FilePath)) return;

            var json = File.ReadAllText(FilePath);
            if (string.IsNullOrWhiteSpace(json)) return;

            var file = JsonSerializer.Deserialize(json, ShelfJson.Default.ShelfFile);
            if (file?.Items is null) return;

            foreach (var record in file.Items)
            {
                if (_items.Count >= MaxItems) break;

                var path = ShelfItem.Normalise(record.Path);
                if (path is null || Contains(path)) continue;

                _items.Add(new ShelfItem(path, record.AddedUtc));
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"shelf: could not read {FilePath}, starting empty: {ex.Message}");
            _items.Clear();
        }
    }

    /// <summary>
    /// Writes shelf.json through a temporary file, the same way the rest of Islet
    /// writes its settings: a crash half way leaves the old list, not half of a new
    /// one.
    /// </summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(_directory);

            var file = new ShelfFile
            {
                Items = [.. _items.Select(i => new ShelfRecord { Path = i.Path, AddedUtc = i.AddedUtc })],
            };

            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(file, ShelfJson.Default.ShelfFile));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write($"shelf: could not save {FilePath}: {ex.Message}");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ShelfFile))]
internal sealed partial class ShelfJson : JsonSerializerContext;
