// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Camera;

/// <summary>What the preview looks like. Nothing here chooses what is recorded,
/// because nothing is ever recorded.</summary>
internal sealed class CameraOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FilePath =>
        Path.Combine(Log.Directory, "camera-settings.json");

    /// <summary>The camera to open, by its device id. Empty means the first one found.</summary>
    public string DeviceId { get; set; } = "";

    /// <summary>Flip left-to-right, so the preview behaves like a mirror. On by
    /// default because a preview that does not mirror makes people move the wrong
    /// way when they straighten their collar.</summary>
    public bool Mirror { get; set; } = true;

    /// <summary>Keep the window above others. The point of the window is to glance
    /// at it while doing something else, so this is on.</summary>
    public bool AlwaysOnTop { get; set; } = true;

    public double Width { get; set; } = 320;

    public static CameraOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new CameraOptions();
            var text = File.ReadAllText(FilePath);

            // An empty file is not a damaged one. Only the literal "null"
            // deserialises to null; an empty string throws. Another module logged
            // six "settings unreadable" lines today for exactly this reason.
            if (string.IsNullOrWhiteSpace(text)) return new CameraOptions();

            return JsonSerializer.Deserialize<CameraOptions>(text, Json) ?? new CameraOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"camera: settings unreadable ({ex.GetType().Name}), using defaults");
            return new CameraOptions();
        }
    }

    public void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"camera: could not save settings ({ex.GetType().Name})");
        }
    }
}
