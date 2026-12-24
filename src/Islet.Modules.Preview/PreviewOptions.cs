// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Preview;

/// <summary>The one choice there is, in <c>preview.json</c>.</summary>
internal sealed class PreviewOptions
{
    /// <summary>Whether Space opens a preview. Without it there is the shortcut and the palette.</summary>
    public bool UseSpace { get; set; } = true;

    private static string FilePath => Path.Combine(Log.Directory, "preview.json");

    internal static PreviewOptions Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize(File.ReadAllText(FilePath), PreviewJson.Default.PreviewOptions) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write($"preview: the choices could not be read ({ex.GetType().Name})");
        }

        return new();
    }

    internal void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, PreviewJson.Default.PreviewOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"preview: the choices could not be saved ({ex.GetType().Name})");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PreviewOptions))]
internal sealed partial class PreviewJson : JsonSerializerContext;
