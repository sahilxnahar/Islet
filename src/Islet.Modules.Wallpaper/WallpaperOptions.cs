// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Wallpaper;

/// <summary>What the wallpaper tool remembers between runs.</summary>
public sealed class WallpaperOptions
{
    /// <summary>A folder of pictures to rotate through. Empty means no rotation.</summary>
    public string Folder { get; set; } = "";

    /// <summary>Minutes between changes. Zero or less means never.</summary>
    public int EveryMinutes { get; set; }

    /// <summary>A different picture on each screen, rather than the same one everywhere.</summary>
    public bool DifferentPerScreen { get; set; }

    public Fit Layout { get; set; } = Fit.Fill;

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public static string FilePath => Path.Combine(Log.Directory, "wallpaper.json");

    public static WallpaperOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new WallpaperOptions();

            var text = File.ReadAllText(FilePath);

            // An empty file is a fresh install or an interrupted write, not
            // corruption. Treating it as corruption writes a scary line into the
            // log on every clean start, which the radial module did for six runs
            // before anyone looked.
            if (string.IsNullOrWhiteSpace(text)) return new WallpaperOptions();

            return JsonSerializer.Deserialize<WallpaperOptions>(text) ?? new WallpaperOptions();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"wallpaper: settings unreadable ({ex.GetType().Name}), starting from defaults");
            return new WallpaperOptions();
        }
    }

    public void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath,
                JsonSerializer.Serialize(this, Pretty));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"wallpaper: could not save settings ({ex.GetType().Name})");
        }
    }
}
