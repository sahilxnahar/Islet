// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Dictation;

/// <summary>The choices, in <c>dictation.json</c>. Nothing that was said is ever in it.</summary>
internal sealed class DictationOptions
{
    /// <summary>Work it out from what is said.</summary>
    internal const string Detect = "";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// What the model says it was made for. English and Hindi were tried here; for the rest
    /// there is only its maker's word.
    /// </summary>
    private static readonly string[] Codes =
    [
        "ar-AR", "bg-BG", "cs-CZ", "da-DK", "de-DE", "en-GB", "en-US", "es-ES", "es-US", "et-EE", "fi-FI",
        "fr-CA", "fr-FR", "hi-IN", "hr-HR", "hu-HU", "it-IT", "ja-JP", "ko-KR", "nb-NO", "nl-NL", "pl-PL",
        "pt-BR", "pt-PT", "ro-RO", "ru-RU", "sk-SK", "sv-SE", "tr-TR", "uk-UA", "vi-VN", "zh-CN",
    ];

    internal static readonly string[] Languages = [Detect, .. Codes.OrderBy(Describe, StringComparer.CurrentCulture)];

    internal static string FilePath => Path.Combine(Log.Directory, "dictation.json");

    public string Language { get; set; } = Detect;

    /// <summary>So that the next thing dictated does not run into this one.</summary>
    public bool SpaceAfter { get; set; } = true;

    internal static string Describe(string language) => language switch
    {
        Detect => "Work it out",

        // Windows has no name for this one: the model means Arabic, not Arabic in one country.
        "ar-AR" => "Arabic",
        _ => CultureInfo.GetCultureInfo(language).EnglishName,
    };

    internal static DictationOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new DictationOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"dictation: settings unreadable ({ex.GetType().Name}), using defaults");
            return new DictationOptions();
        }
    }

    internal static DictationOptions Parse(string text)
    {
        var options = JsonSerializer.Deserialize<DictationOptions>(text, Json) ?? new DictationOptions();
        if (Array.IndexOf(Languages, options.Language) < 0) options.Language = Detect;
        return options;
    }

    internal void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"dictation: settings not saved ({ex.GetType().Name})");
        }
    }
}
