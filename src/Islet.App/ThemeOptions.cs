// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.App;

/// <summary>Which palette Islet paints itself with.</summary>
public enum ThemeMode
{
    /// <summary>Whatever Windows is set to, and change when it changes.</summary>
    System,

    /// <summary>Dark, whatever Windows is set to.</summary>
    Dark,

    /// <summary>Light, whatever Windows is set to.</summary>
    Light,
}

/// <summary>
/// How the app looks, in <c>%APPDATA%\Islet\appearance-settings.json</c>: the theme, and
/// how the sidebar has been arranged.
///
/// In a file of its own rather than another property on Islet.Core's
/// shared settings: the palette is read before any module exists and before the
/// settings window has ever been opened, and a file this small loads in no time
/// at a point in startup where everything else is still waiting its turn.
/// </summary>
public sealed class ThemeOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    internal static string FilePath => Path.Combine(Log.Directory, "appearance-settings.json");

    /// <summary>
    /// Following Windows is the default, and is what most people mean by a theme
    /// setting. The two overrides exist because some people keep Windows light and
    /// want a dark pill over it, or the other way round.
    /// </summary>
    public ThemeMode Mode { get; set; } = ThemeMode.System;

    /// <summary>
    /// The modules pinned to the top of the sidebar, by id, in order.
    ///
    /// The sidebar is here rather than in a file of its own because it is also how the app
    /// looks, and this file is already backed up and restored with the others.
    /// </summary>
    public List<string> Favourites { get; set; } = [];

    /// <summary>
    /// The headings somebody has opened. The open ones and not the closed ones, so that a
    /// heading added by a later version starts closed like the rest.
    /// </summary>
    public List<string> OpenGroups { get; set; } = [];

    /// <summary>The sidebar shows icons and no names.</summary>
    public bool NarrowSidebar { get; set; }

    internal static ThemeOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new ThemeOptions();

            var text = File.ReadAllText(FilePath);
            var options = JsonSerializer.Deserialize<ThemeOptions>(text, Json) ?? new ThemeOptions();

            // A file edited by hand may say null, which would be found much later.
            options.Favourites ??= [];
            options.OpenGroups ??= [];
            return options;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Core.Log.Write($"appearance: settings unreadable ({ex.GetType().Name}), following Windows");
            return new ThemeOptions();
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
            Core.Log.Write($"appearance: settings not saved ({ex.GetType().Name})");
        }
    }
}
