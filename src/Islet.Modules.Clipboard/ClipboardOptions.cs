// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using Islet.Core;

namespace Islet.Modules.Clipboard;

/// <summary>
/// This module's own preferences, in its own file.
///
/// Deliberately not part of <c>Islet.Core.Settings</c>: clipboard history is the one
/// feature whose configuration is about privacy, and keeping it separate means a
/// user can delete clipboard-settings.json and clipboard.json and have removed
/// every trace of the feature without touching the rest of the app.
/// </summary>
public sealed class ClipboardOptions
{
    /// <summary>
    /// How many unpinned entries to keep. Pinned entries are kept on top of this
    /// rather than counted against it, so pinning a dozen snippets cannot silently
    /// shrink the history to nothing.
    /// </summary>
    public int MaxEntries { get; set; } = 200;

    /// <summary>
    /// Images are capped separately because they cost roughly a thousand times what
    /// a line of text costs. 200 screenshots would be a gigabyte on disk.
    /// </summary>
    public int MaxImageEntries { get; set; } = 30;

    public bool CaptureImages { get; set; } = true;

    /// <summary>
    /// Process names, without ".exe", whose copies are never recorded. Empty by
    /// default — the user decides what is sensitive, not a list someone guessed.
    /// Matched case-insensitively against the process that owns the clipboard.
    /// </summary>
    public List<string> IgnoredApps { get; set; } = [];

    /// <summary>
    /// The hotkey that opens the history, as "Ctrl+Shift+V". Not Win+V: Windows owns
    /// that one and <c>RegisterHotKey</c> would simply fail against it.
    /// </summary>
    public string Hotkey { get; set; } = "Ctrl+Shift+V";

    // ------------------------------------------------------------------

    internal static string FilePath =>
        Path.Combine(Log.Directory, "clipboard-settings.json");

    public static ClipboardOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new ClipboardOptions();

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize(json, ClipboardOptionsJson.Default.ClipboardOptions)
                   ?? new ClipboardOptions();
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not read settings, using defaults: {ex.Message}");
            return new ClipboardOptions();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);

            // Same temp-then-move as Settings.Save: a crash mid-write should leave
            // the old file, not half of a new one.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, ClipboardOptionsJson.Default.ClipboardOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not save settings: {ex.Message}");
        }
    }

    /// <summary>
    /// Turns "Ctrl+Shift+V" into the pair <c>RegisterHotKey</c> wants. Returns false
    /// for anything it cannot read, so a hand-edited settings file falls back to the
    /// default rather than leaving the module with no way to open.
    /// </summary>
    public static bool TryParseHotkey(string? text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(text)) return false;

        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL":
                    modifiers |= NativeMethods.ModControl;
                    break;
                case "SHIFT":
                    modifiers |= NativeMethods.ModShift;
                    break;
                case "ALT":
                    modifiers |= NativeMethods.ModAlt;
                    break;
                case "WIN" or "WINDOWS":
                    modifiers |= NativeMethods.ModWin;
                    break;
                default:
                    if (!Enum.TryParse<Key>(raw, ignoreCase: true, out var key)) return false;
                    virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
                    break;
            }
        }

        // A bare letter is not a global hotkey: it would swallow that key everywhere.
        return virtualKey != 0 && modifiers != 0;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ClipboardOptions))]
internal sealed partial class ClipboardOptionsJson : JsonSerializerContext;
