// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Modules.Input;

/// <summary>
/// This module's settings, in <c>%APPDATA%\Islet\input-settings.json</c>.
///
/// Its own file rather than the app's shared one, following the other modules: a
/// setting nobody outside this module reads has no business in the file every
/// other part of Islet has to parse.
/// </summary>
internal sealed class InputOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "input-settings.json");

    /// <summary>
    /// Turn the wheel on a mouse the other way round. On, because it is what the
    /// module is for — but the module itself is off until somebody asks for it, so
    /// nothing is inverted on a machine nobody has configured.
    /// </summary>
    public bool InvertWheel { get; set; } = true;

    /// <summary>
    /// Turn the trackpad round too. Off: separating the two is the whole point,
    /// and Windows already offers this one for the trackpad on its own.
    /// </summary>
    public bool InvertTouchpad { get; set; }

    /// <summary>Sideways scrolling as well. Off, because few people have a tilt wheel
    /// and fewer want it reversed.</summary>
    public bool InvertHorizontal { get; set; }

    /// <summary>
    /// What to do about a scroll nothing could identify — no raw-input device, and
    /// deltas whose shape says nothing. Off, so an unidentified scroll behaves
    /// exactly as it did before the module was installed.
    /// </summary>
    public bool InvertUnknown { get; set; }

    /// <summary>How long cleaning mode locks input for.</summary>
    public int CleaningSeconds { get; set; } = Countdown.DefaultSeconds;

    /// <summary>
    /// Classify and invert input other programs injected. Off, and it stays off
    /// outside the live harness: second-guessing another tool's wheel events is
    /// not this module's business, and a macro recorder playing back a scroll
    /// should get the scroll it recorded.
    /// </summary>
    public bool ProcessInjected { get; set; }

    internal static InputOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new InputOptions();

            var text = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<InputOptions>(text, Json) ?? new InputOptions();
            loaded.CleaningSeconds = Countdown.Clamp(loaded.CleaningSeconds);
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Core.Log.Write($"input: settings unreadable ({ex.GetType().Name}), using defaults");
            return new InputOptions();
        }
    }

    internal void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Write($"input: settings not saved ({ex.GetType().Name})");
        }
    }

    /// <summary>True when anything at all would be inverted.</summary>
    internal bool WantsScrollHook => InvertWheel || InvertTouchpad || InvertUnknown;
}
