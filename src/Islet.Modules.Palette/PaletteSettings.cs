// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Palette;

/// <summary>
/// The palette's own preferences, in its own file.
///
/// Deliberately not part of <see cref="Settings"/>: a module that can be left out
/// of a build should not leave half a dozen orphan keys in the shared settings
/// file, and a module's settings file can be deleted to reset just that module.
/// </summary>
public sealed class PaletteSettings
{
    /// <summary>
    /// Ctrl+Alt+P by default. The obvious choices are all spoken for: Alt+Space is
    /// the window menu, Win+Space switches the keyboard layout, and Ctrl+Space --
    /// which this was, on the reasoning that it was "usually free" -- is code
    /// completion in every major editor and the input-mode switch for Chinese,
    /// Japanese and Korean keyboards. RegisterHotKey accepts it because editors
    /// never register their own keys, which is exactly why taking it is invisible
    /// until somebody cannot type their own language. See ShadowedShortcuts.
    /// </summary>
    public string Shortcut { get; set; } = "Ctrl+Alt+P";

    /// <summary>How many results to show at once.</summary>
    public int MaxResults { get; set; } = 9;

    /// <summary>
    /// Whether commands that are awkward to undo — emptying the Recycle Bin,
    /// sleeping, stopping somebody's dev server — ask before they go ahead.
    /// </summary>
    public bool ConfirmRiskyCommands { get; set; } = true;

    /// <summary>
    /// Whether installed apps are found. On: it is the first thing anybody types into a
    /// box like this, and the list is read only while the palette is open.
    /// </summary>
    public bool SearchApps { get; set; } = true;

    /// <summary>
    /// Whether files and folders are found by name. On as well: Windows has the index
    /// already, it is asked only while somebody types, and they come below everything
    /// else. Off for whoever opens this in front of other people, since file names say a
    /// good deal about their owner.
    /// </summary>
    public bool SearchFiles { get; set; } = true;

    /// <summary>
    /// Command ids most recently used, newest first. Nudges the things you actually
    /// use to the top of an otherwise alphabetical list. An app is in here as a scrambled
    /// id and a file not at all, so nothing in this list names either.
    /// </summary>
    public List<string> Recent { get; set; } = [];

    private const int RecentKept = 20;

    public void Remember(string commandId)
    {
        Recent.Remove(commandId);
        Recent.Insert(0, commandId);
        if (Recent.Count > RecentKept) Recent.RemoveRange(RecentKept, Recent.Count - RecentKept);
    }

    /// <summary>0 for the most recent, -1 for never used.</summary>
    public int RecencyOf(string commandId) => Recent.IndexOf(commandId);

    private static string FilePath => Path.Combine(Log.Directory, "palette-settings.json");

    public static PaletteSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new PaletteSettings();

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize(json, PaletteSettingsJson.Default.PaletteSettings)
                   ?? new PaletteSettings();
        }
        catch (Exception ex)
        {
            Log.Write($"Palette: could not read settings, using defaults ({ex.Message})");
            return new PaletteSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);

            // Same write-then-move as the shared settings: a crash mid-write leaves
            // the previous file rather than a truncated one.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, PaletteSettingsJson.Default.PaletteSettings));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"Palette: could not save settings ({ex.Message})");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PaletteSettings))]
internal sealed partial class PaletteSettingsJson : JsonSerializerContext;
