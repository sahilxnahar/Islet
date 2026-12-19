// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.TextReplace;

/// <summary>
/// This module's own preferences, in its own file under %APPDATA%\Islet.
///
/// Deliberately separate from <c>Islet.Core.Settings</c>, and deliberately NOT the
/// settings file of the standalone TextReplacements app: that app may still be
/// installed and running, and two programs writing one file would corrupt it. The
/// list is copied across on first run, never moved.
/// </summary>
public sealed class TextReplaceOptions
{
    /// <summary>
    /// Expansions active. The module being started is a separate question: this is
    /// the pause switch, so the list stays open and editable while nothing fires.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Ignore keystrokes Windows has flagged as injected by another program.
    ///
    /// On by default, and it matters more than it sounds. Dictation tools type
    /// their result in with SendInput; without this, dictated text expands
    /// triggers that were never typed, and the dictation and the expansion race
    /// each other for the caret.
    /// </summary>
    public bool IgnoreSyntheticInput { get; set; } = true;

    public bool RestoreClipboard { get; set; } = true;

    public bool SuppressInPasswordFields { get; set; } = true;

    public CaseMode CaseMode { get; set; } = CaseMode.SmartCase;

    /// <summary>
    /// Hold a short trigger back while a longer one that starts with it is still
    /// reachable, so "ty" and "ty so much" can both exist.
    ///
    /// On by default. The cost is that the short trigger stops firing on its own
    /// where a longer one shadows it; the editor lists those pairs so the trade is
    /// visible rather than mysterious.
    /// </summary>
    public bool PreferLongerTriggers { get; set; } = true;

    public InjectionMode InjectionMode { get; set; } = InjectionMode.ClipboardPaste;

    /// <summary>Milliseconds to wait after backspacing before pasting. Raise for sluggish apps.</summary>
    public int PasteDelayMs { get; set; } = 20;

    /// <summary>
    /// Base milliseconds before putting the old clipboard back. The real wait scales
    /// with the number of backspaces; see <see cref="TextInjector"/> for why this
    /// cannot safely be small.
    /// </summary>
    public int ClipboardRestoreDelayMs { get; set; } = 400;

    /// <summary>Process names, without ".exe", that always get keystroke injection.</summary>
    public List<string> KeystrokeApps { get; set; } = [];

    /// <summary>Process names, without ".exe", where the module does nothing at all.</summary>
    public List<string> ExcludedApps { get; set; } = [];

    /// <summary>
    /// Count what the keyboard hook sees — physical, injected, our own — and write
    /// the totals to the log. Off by default.
    ///
    /// Totals only. The original app recorded each virtual key code here, which is
    /// a keystroke log in all but name; Islet's log is something users paste into
    /// bug reports, so what was typed never reaches it.
    /// </summary>
    public bool Diagnostics { get; set; }

    /// <summary>
    /// Whether the one-time "copy your list over from the old app?" question has
    /// been asked. Asked once and then never again, whatever the answer.
    /// </summary>
    public bool MigrationOffered { get; set; }

    // ------------------------------------------------------------------

    internal static string FilePath => Path.Combine(Log.Directory, "text-replace-settings.json");

    public static TextReplaceOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new TextReplaceOptions();

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize(json, TextReplaceOptionsJson.Default.TextReplaceOptions)
                   ?? new TextReplaceOptions();
        }
        catch (Exception ex)
        {
            Log.Write($"text-replace: could not read settings, using defaults: {ex.Message}");
            return new TextReplaceOptions();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);

            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, TextReplaceOptionsJson.Default.TextReplaceOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"text-replace: could not save settings: {ex.Message}");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TextReplaceOptions))]
internal sealed partial class TextReplaceOptionsJson : JsonSerializerContext;
