// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>
/// The module's few preferences, in their own file beside the shelf and the note.
///
/// Deliberately small. The shelf and the scratchpad are both things whose value is
/// that there is nothing to set up, and every option added to them is a decision
/// put in front of somebody who wanted a place to drop a file.
/// </summary>
public sealed class ShelfOptions
{
    /// <summary>
    /// Whether the shelf floats above other windows.
    ///
    /// True by default, and it has to be: the shelf is dragged onto from Explorer
    /// and dragged out of into Explorer, and a window that went behind Explorer the
    /// moment you clicked it would make both impossible without moving windows
    /// around first.
    /// </summary>
    public bool ShelfOnTop { get; set; } = true;

    /// <summary>
    /// Whether the scratchpad floats above other windows. False: a note is
    /// something you look at while you think, not something you drag onto.
    /// </summary>
    public bool ScratchpadOnTop { get; set; }

    // ------------------------------------------------------------------

    private static string FilePath => Path.Combine(Log.Directory, "shelf-settings.json");

    public static ShelfOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new ShelfOptions();

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize(json, ShelfOptionsJson.Default.ShelfOptions) ?? new ShelfOptions();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"shelf: could not read settings, using defaults: {ex.Message}");
            return new ShelfOptions();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);

            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, ShelfOptionsJson.Default.ShelfOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write($"shelf: could not save settings: {ex.Message}");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ShelfOptions))]
internal sealed partial class ShelfOptionsJson : JsonSerializerContext;
