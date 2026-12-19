// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Modules.TrayTidy;

/// <summary>
/// This module's settings, in <c>%APPDATA%\Islet\traytidy-settings.json</c>.
///
/// Deliberately not in Islet.Core's shared settings file: this module owns an
/// undo record for registry values it changed, and that is nobody else's business
/// to carry around.
/// </summary>
internal sealed class TrayTidyOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "traytidy-settings.json");

    /// <summary>Summons the hidden-icons panel from anywhere.</summary>
    public string Hotkey { get; set; } = "Ctrl+Shift+H";

    /// <summary>
    /// Whether the per-icon pin controls are offered at all.
    ///
    /// Off by default, and the settings page explains why: on the Windows 11 build
    /// this was written against, pinning writes the right registry value and the
    /// shell simply does not draw the icon — it vanishes from the flyout without
    /// appearing on the taskbar. Shipping that switched on would be shipping a
    /// control that quietly makes things worse.
    /// </summary>
    public bool EnablePinning { get; set; }

    /// <summary>
    /// Registry values this module has changed, and what they were beforehand, so
    /// that switching the module off can put every one of them back.
    /// </summary>
    public Dictionary<string, PromotionRecord> Changed { get; set; } = [];

    internal static TrayTidyOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new TrayTidyOptions();

            var text = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<TrayTidyOptions>(text, Json) ?? new TrayTidyOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Core.Log.Write($"tray-tidy: settings unreadable ({ex.GetType().Name}), using defaults");
            return new TrayTidyOptions();
        }
    }

    internal void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Write($"tray-tidy: settings not saved ({ex.GetType().Name})");
        }
    }
}

/// <summary>
/// One reversible change. <see cref="Original"/> being null records that the value
/// was absent, which restoring reproduces by deleting rather than writing zero.
/// </summary>
internal sealed class PromotionRecord
{
    public int? Original { get; set; }

    public string? Label { get; set; }
}
