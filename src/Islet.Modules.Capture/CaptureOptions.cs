// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;
using Islet.Modules.Capture.Recording;

namespace Islet.Modules.Capture;

/// <summary>The settings, in <c>capture.json</c>.</summary>
internal sealed class CaptureOptions
{
    internal const int MostColours = 8;

    internal static readonly int[] Delays = [0, 3, 5, 10];

    internal static readonly int[] Rates = [30, 60];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    internal static string FilePath => Path.Combine(Log.Directory, "capture.json");

    /// <summary>Where pictures are saved. Empty until somebody picks one: the first save asks.</summary>
    public string Folder { get; set; } = string.Empty;

    public PictureFormat Format { get; set; }

    /// <summary>Seconds between the shortcut and the picture.</summary>
    public int Delay { get; set; }

    /// <summary>A language tag such as "fr-FR", or empty for whichever Windows prefers.</summary>
    public string Language { get; set; } = string.Empty;

    public bool KeepLineBreaks { get; set; }

    public ColourFormat ColourFormat { get; set; }

    /// <summary>The last few, newest first, as #RRGGBB.</summary>
    public List<string> RecentColours { get; set; } = [];

    // ---- screen recording ----

    /// <summary>Where recordings are saved. Empty until the first, which asks.</summary>
    public string RecordingFolder { get; set; } = string.Empty;

    /// <summary>Pictures a second.</summary>
    public int RecordingRate { get; set; } = 30;

    public RecordingQuality RecordingQuality { get; set; } = RecordingQuality.Balanced;

    public bool RecordingPointer { get; set; } = true;

    /// <summary>Three seconds before it begins.</summary>
    public bool RecordingCountdown { get; set; } = true;

    /// <summary>What the computer is playing.</summary>
    public bool RecordingSound { get; set; }

    public bool RecordingMicrophone { get; set; }

    internal void Remember(Rgb colour)
    {
        var text = ColourText.Write(colour, ColourFormat.Hex);
        RecentColours.Remove(text);
        RecentColours.Insert(0, text);
        Clamp();
    }

    internal static CaptureOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new CaptureOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"capture: settings unreadable ({ex.GetType().Name}), using defaults");
            return new CaptureOptions();
        }
    }

    internal static CaptureOptions Parse(string text)
    {
        var options = JsonSerializer.Deserialize<CaptureOptions>(text, Json) ?? new CaptureOptions();

        // "Folder": null is legal JSON, and would be a crash later.
        options.Folder ??= string.Empty;
        options.RecordingFolder ??= string.Empty;
        options.Language ??= string.Empty;
        options.RecentColours ??= [];
        options.Clamp();
        return options;
    }

    internal string ToJson() => JsonSerializer.Serialize(this, Json);

    private void Clamp()
    {
        if (!Enum.IsDefined(Format)) Format = PictureFormat.Png;
        if (!Enum.IsDefined(ColourFormat)) ColourFormat = ColourFormat.Hex;
        if (!Delays.Contains(Delay)) Delay = 0;
        if (!Rates.Contains(RecordingRate)) RecordingRate = 30;
        if (!Enum.IsDefined(RecordingQuality)) RecordingQuality = RecordingQuality.Balanced;

        RecentColours.RemoveAll(c => !ColourText.TryReadHex(c, out _));
        if (RecentColours.Count > MostColours) RecentColours.RemoveRange(MostColours, RecentColours.Count - MostColours);
    }

    internal void Save()
    {
        try
        {
            Clamp();
            AtomicFile.WriteAllText(FilePath, ToJson());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"capture: settings not saved ({ex.GetType().Name})");
        }
    }
}
