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
/// user can delete clipboard-settings.json and clipboard.dat and have removed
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
    /// The hotkey that opens the history, as "Ctrl+Alt+V". Not Win+V: Windows owns
    /// that one and <c>RegisterHotKey</c> would simply fail against it.
    /// </summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+V";

    // ------------------------------------------------------------------
    // Cleaning tracking parameters out of copied links.

    /// <summary>
    /// Whether a copied link has its tracking parameters stripped before it reaches
    /// the clipboard. Off by default, because rewriting what somebody copied is the
    /// kind of help that has to be asked for.
    /// </summary>
    public bool CleanLinks { get; set; }

    /// <summary>
    /// Whether a cleaned link raises a brief notice on screen. On by default, but
    /// only reachable once <see cref="CleanLinks"/> is on — the notice is the part
    /// that keeps the feature honest, so turning it off is a deliberate second act
    /// rather than the starting position.
    /// </summary>
    public bool AnnounceCleanedLinks { get; set; } = true;

    /// <summary>
    /// Whether several copies can be collected and pasted one after another. Off, it has no
    /// shortcuts and no commands. What is collected is never saved, here or anywhere.
    /// </summary>
    public bool PasteInOrder { get; set; }

    // ------------------------------------------------------------------
    // Clearing the clipboard automatically. Three independent triggers, each off
    // on its own: there is no master switch to leave half-on by accident.

    /// <summary>
    /// Seconds after a copy before the clipboard is emptied. Zero — the default —
    /// means no timer at all.
    /// </summary>
    public int AutoClearAfterSeconds { get; set; }

    /// <summary>Empty the clipboard when the session is locked.</summary>
    public bool AutoClearOnLock { get; set; }

    /// <summary>Empty the clipboard when the machine goes to sleep.</summary>
    public bool AutoClearOnSleep { get; set; }

    /// <summary>True when any auto-clear trigger is armed. Nothing is hooked until it is.</summary>
    [JsonIgnore]
    public bool AnyAutoClear => AutoClearAfterSeconds > 0 || AutoClearOnLock || AutoClearOnSleep;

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
    /// Turns "Ctrl+Alt+V" into the pair <c>RegisterHotKey</c> wants. Returns false
    /// for anything it cannot read, so a hand-edited settings file falls back to the
    /// default rather than leaving the module with no way to open.
    /// </summary>
    public static bool TryParseHotkey(string? text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        // Core already reads this format, and reads it correctly. The copy that lived
        // here sent anything it did not recognise to Enum.TryParse<Key>, which happily
        // accepts a number: "Ctrl+Alt+5" came back as Key.Clear rather than the digit,
        // so the shortcut someone set was not the one they got. Two parsers for one
        // format was the real defect; this was the weaker one.
        //
        // The MOD_* values in NativeMethods are the same numbers as HotKeyModifiers,
        // because both are what RegisterHotKey itself expects, so the cast is exact.
        if (!HotKey.TryParse(text, out var key)) return false;

        modifiers = (uint)key.Modifiers;
        virtualKey = key.VirtualKey;

        // A bare letter is not a global hotkey: it would swallow that key everywhere.
        return virtualKey != 0 && modifiers != 0;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ClipboardOptions))]
internal sealed partial class ClipboardOptionsJson : JsonSerializerContext;
