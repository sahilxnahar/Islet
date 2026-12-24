// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text.Json;

namespace Islet.Core.Languages;

/// <summary>A language Islet has files for.</summary>
/// <param name="Code">"hi", "pt-BR": the name of its folder.</param>
/// <param name="Name">What it calls itself, so that somebody who reads only that can find it.</param>
/// <param name="IsReady">
/// Whether it is finished enough to be used without being asked for. Until its files say
/// so, somebody whose Windows is in that language is given English, and can still choose it.
/// </param>
public sealed record AvailableLanguage(string Code, string Name, bool IsReady);

/// <summary>
/// Which language Islet speaks.
///
/// Settled the first time anything asks for a sentence, and not changed again until Islet
/// next starts. Live would be nicer to look at and could not be relied on: a page keeps the
/// text it was built with, the tray menu and the shortcut names were made at start-up, and
/// thirty-odd modules would each have to notice. Half a window in the old language is worse
/// than a button that says "Restart Islet".
///
/// Settling it on first use is also what makes text built early safe. There is no line in
/// the start-up order that has to come first, and a <c>static readonly</c> string is right
/// whenever it is made.
/// </summary>
public static class LanguageChoice
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly Lock Gate = new();

    private static volatile bool _settled;
    private static Translation? _spoken;
    private static string _current = "en";

    /// <summary>
    /// Beside Islet.exe and not inside it, so that somebody translating can change a file,
    /// start Islet again and read it on the page.
    /// </summary>
    internal static string Folder { get; set; } = Path.Combine(AppContext.BaseDirectory, "languages");

    /// <summary>
    /// A file of its own, like the theme's, because it is wanted before the shared settings
    /// and by code that never sees them.
    /// </summary>
    internal static string FilePath => Path.Combine(Log.Directory, "language.json");

    /// <summary>The sentences in use, or null in English, which needs none.</summary>
    internal static Translation? Spoken
    {
        get
        {
            if (!_settled) Settle();
            return _spoken;
        }
    }

    /// <summary>The code of the language in use.</summary>
    public static string Current
    {
        get
        {
            if (!_settled) Settle();
            return _current;
        }
    }

    /// <summary>
    /// For the name of a day or a month inside a sentence. Not for numbers, and never for
    /// anything that is written to a file or read from one: those follow the region Windows
    /// is set to, or none, as they always have, and choosing a language does not touch them.
    /// </summary>
    public static CultureInfo Culture =>
        Spoken is { Pretends: false } spoken && Describe(spoken.Code) is { } culture &&
        culture.TwoLetterISOLanguageName != CultureInfo.CurrentCulture.TwoLetterISOLanguageName
            ? culture
            : CultureInfo.CurrentCulture;

    /// <summary>
    /// What somebody chose: a code, "en" for English whatever Windows is in, or empty to
    /// follow Windows. Setting it saves it for the next start.
    /// </summary>
    public static string Chosen
    {
        get => Read();
        set => Write(value ?? string.Empty);
    }

    /// <summary>True when the next start will be in another language than this one.</summary>
    public static bool ChangesAtNextStart => Resolve(Read()) != Current;

    /// <summary>What a choice comes to on this computer. For "Follow Windows", which language that is.</summary>
    public static string Resolve(string chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);

        // Most starts. There is nothing to look for, so no file is opened.
        var windows = CultureInfo.CurrentUICulture;
        if (chosen.Length == 0 && windows.TwoLetterISOLanguageName == "en") return "en";

        return Resolve(chosen, windows, Available());
    }

    /// <summary>
    /// The rule on its own. A choice is taken as it is, finished or not; Windows is followed
    /// only into a language that is ready, from "pt-BR" to "pt" and no further.
    /// </summary>
    internal static string Resolve(string chosen, CultureInfo windows, IReadOnlyList<AvailableLanguage> available)
    {
        ArgumentNullException.ThrowIfNull(chosen);

        if (chosen.Equals(PretendLanguage.Code, StringComparison.OrdinalIgnoreCase)) return PretendLanguage.Code;
        if (chosen.Equals("en", StringComparison.OrdinalIgnoreCase)) return "en";
        if (chosen.Length > 0 && Named(chosen) is { } picked) return picked.Code;

        // Also where a choice ends up whose files have gone. It is not forgotten: they may
        // be back with the next version.
        for (var culture = windows; culture.Name.Length > 0; culture = culture.Parent)
        {
            // English comes before any language further from what Windows is in.
            if (culture.Name == "en") break;
            if (Named(culture.Name) is { IsReady: true } found) return found.Code;
        }

        return "en";

        AvailableLanguage? Named(string code) =>
            available.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The languages there are files for, by name. English is not among them.</summary>
    public static IReadOnlyList<AvailableLanguage> Available()
    {
        try
        {
            if (!Directory.Exists(Folder)) return [];

            return
            [
                .. Directory.EnumerateDirectories(Folder)
                    .Select(static folder => About(folder))
                    .OfType<AvailableLanguage>()
                    .OrderBy(static language => language.Name, StringComparer.InvariantCultureIgnoreCase),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"language: the translations could not be listed ({ex.GetType().Name})");
            return [];
        }
    }

    /// <summary>
    /// The file that speaks for a whole language: its name, and whether it is ready.
    /// </summary>
    internal const string AboutFile = "Islet.Languages.po";

    private static AvailableLanguage? About(string folder)
    {
        var code = Path.GetFileName(folder);
        if (Describe(code) is not { } culture) return null;

        var name = culture.NativeName;
        var ready = false;

        var about = Path.Combine(folder, AboutFile);
        if (File.Exists(about))
        {
            using var text = File.OpenText(about);
            var file = PoFile.Parse(text, forPeople: false, headerOnly: true);
            if (file["X-Islet-Name"] is { Length: > 0 } own) name = own;
            ready = string.Equals(file["X-Islet-Status"], "ready", StringComparison.OrdinalIgnoreCase);
        }
        else if (!Directory.EnumerateFiles(folder, "*.po").Any())
        {
            return null;
        }

        return new AvailableLanguage(code, name, ready);
    }

    private static CultureInfo? Describe(string code)
    {
        try
        {
            return CultureInfo.GetCultureInfo(code, predefinedOnly: true);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    // ---- settling ----

    private static void Settle()
    {
        lock (Gate)
        {
            if (_settled) return;

            _current = Resolve(Read());
            _spoken = Load(_current);
            _settled = true;
        }
    }

    /// <summary>For the checks and the pictures, which speak several in one run.</summary>
    internal static void Use(string code)
    {
        lock (Gate)
        {
            _current = code;
            _spoken = Load(code);
            _settled = true;
        }
    }

    internal static Translation? Load(string code)
    {
        if (code == PretendLanguage.Code) return new Translation(code, pretends: true);
        if (code == "en") return null;

        try
        {
            var translation = new Translation(code);

            // In order of name, so that which file wins is not up to the disk.
            foreach (var path in Directory.GetFiles(Path.Combine(Folder, code), "*.po").Order(StringComparer.Ordinal))
            {
                using var text = File.OpenText(path);
                translation.Add(PoFile.Parse(text, forPeople: false));
            }

            return translation.Count > 0 ? translation : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // English is always there, because it is in the program.
            Log.Write($"language: a translation could not be read, using English ({ex.GetType().Name})");
            return null;
        }
    }

    // ---- the setting ----

    /// <summary>What the file holds. An object, so that something can be added to it later.</summary>
    private sealed class Stored
    {
        public string Language { get; set; } = string.Empty;
    }

    private static string Read()
    {
        try
        {
            if (!File.Exists(FilePath)) return string.Empty;
            return JsonSerializer.Deserialize<Stored>(File.ReadAllText(FilePath), Json)?.Language ?? string.Empty;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"language: settings unreadable ({ex.GetType().Name}), following Windows");
            return string.Empty;
        }
    }

    private static void Write(string code)
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(new Stored { Language = code }, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"language: settings not saved ({ex.GetType().Name})");
        }
    }
}
