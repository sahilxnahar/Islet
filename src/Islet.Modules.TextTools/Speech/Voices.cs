// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.TextTools;

/// <summary>A voice that is installed in Windows.</summary>
/// <param name="Id">Its place in the registry, which is how the speech engine is told which one.</param>
/// <param name="Language">"en-IN".</param>
internal sealed record Voice(string Id, string Name, string Language)
{
    internal string TwoLetters => Language.Split('-')[0];

    /// <summary>"Heera, India". The language itself is the label beside the list.</summary>
    internal string Described
    {
        get
        {
            var name = Name.Replace("Microsoft ", "", StringComparison.Ordinal);
            try
            {
                return $"{name}, {new RegionInfo(Language).EnglishName}";
            }
            catch (ArgumentException)
            {
                return name;
            }
        }
    }
}

/// <summary>Reads the list from the registry, so that no speech engine is loaded to draw a page.</summary>
internal static class Voices
{
    /// <summary>The newer voices first. The older list has two of the same people in it, sounding worse.</summary>
    private static readonly string[] Lists = [@"SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens", @"SOFTWARE\Microsoft\Speech\Voices\Tokens"];

    internal static List<Voice> Installed()
    {
        var found = new List<Voice>();
        foreach (var list in Lists)
        {
            foreach (var (root, name) in new[] { (Registry.LocalMachine, "HKEY_LOCAL_MACHINE"), (Registry.CurrentUser, "HKEY_CURRENT_USER") })
            {
                try
                {
                    using var tokens = root.OpenSubKey(list);
                    foreach (var token in tokens?.GetSubKeyNames() ?? [])
                    {
                        using var attributes = tokens!.OpenSubKey(token + @"\Attributes");
                        if (attributes?.GetValue("Name") is not string called || LanguageOf(attributes.GetValue("Language") as string) is not { } language) continue;
                        var person = called.Replace(" Desktop", "", StringComparison.Ordinal);
                        if (!found.Exists(v => v.Name == person && v.Language == language)) found.Add(new Voice($@"{name}\{list}\{token}", person, language));
                    }
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
                {
                    Log.Write($"text-tools: a list of voices could not be read ({ex.GetType().Name})");
                }
            }
        }

        return found;
    }

    /// <summary>"4009" or "409;9", which are numbers in hexadecimal.</summary>
    internal static string? LanguageOf(string? numbers)
    {
        if (!int.TryParse(numbers?.Split(';')[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number)) return null;
        try
        {
            return CultureInfo.GetCultureInfo(number).Name is { Length: > 0 } name ? name : null;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// The voice for a language: the one that was chosen, or one from the same part of the
    /// world as this computer, or the first. Null when there is none.
    /// </summary>
    /// <param name="language">Null when it could not be told, which is then the language of Windows, or else any.</param>
    internal static Voice? For(string? language, IReadOnlyList<Voice> installed, IReadOnlyDictionary<string, string> chosen)
    {
        var region = CultureInfo.CurrentCulture;
        if (language is null)
        {
            foreach (var guess in new[] { CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "en" })
            {
                if (For(guess, installed, chosen) is { } one) return one;
            }

            return installed.Count > 0 ? installed[0] : null;
        }

        var able = installed.Where(v => v.TwoLetters == language).ToList();
        return able.Find(v => chosen.TryGetValue(language, out var id) && v.Id == id)
            ?? able.Find(v => v.Language == region.Name)
            ?? able.Find(v => v.Language.EndsWith("-" + Region(region), StringComparison.Ordinal))
            ?? (able.Count > 0 ? able[0] : null);
    }

    private static string Region(CultureInfo culture) => culture.Name.Contains('-', StringComparison.Ordinal) ? culture.Name[(culture.Name.LastIndexOf('-') + 1)..] : "none";

    /// <summary>What a language is called, in the language Islet is in where Windows knows it.</summary>
    internal static string NameOf(string language)
    {
        switch (language)
        {
            // These two are said most, and .NET names them in the language of Windows and not of Islet.
            case "en": return Tr("English");
            case "hi": return Tr("Hindi");
            default:
                try
                {
                    return CultureInfo.GetCultureInfo(language).EnglishName;
                }
                catch (CultureNotFoundException)
                {
                    return language;
                }
        }
    }
}
