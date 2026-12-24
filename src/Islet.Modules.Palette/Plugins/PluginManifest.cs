// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Islet.Modules.Palette.Plugins;

/// <summary>Why a plug-in cannot be used, in a sentence for whoever made it or wants it.</summary>
internal sealed class PluginProblem(string message) : Exception(message);

/// <summary>Something a plug-in can be asked, by typing its keyword and a colon.</summary>
internal sealed record PluginCommand(string Keyword, string Title, string Description);

/// <summary>What a plug-in says about itself, in its plugin.json.</summary>
/// <param name="Run">The program or script, inside its folder.</param>
internal sealed record PluginManifest(
    string Name, string Author, string Description, string Run, IReadOnlyList<PluginCommand> Commands)
{
    public const string FileName = "plugin.json";

    /// <summary>Of the manifest, and of what is said to a plug-in and by it.</summary>
    public const int Format = 1;

    internal const int LargestFile = 64 * 1024;

    private const int MostCommands = 10;

    /// <summary>
    /// Words with a meaning in front of a colon already: Islet's own, and the beginnings
    /// of addresses, which somebody may well paste into the box.
    /// </summary>
    private static readonly string[] Taken =
    [
        "clip", "port", "ports", "islet", "windows", "http", "https", "ftp", "ftps", "sftp", "ssh", "file", "mailto", "tel",
        "sms", "data", "javascript", "shell", "localhost", "about", "chrome", "edge", "microsoft-edge", "view-source",
    ];

    private static readonly SearchValues<char> NotInAFileName = SearchValues.Create("<>:\"|?*");

    public static bool IsScript(string run) => run.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Strict, down to a property it does not know. A misspelt one that is quietly passed
    /// over costs whoever is writing it an evening.
    /// </summary>
    /// <exception cref="PluginProblem">With what is wrong.</exception>
    public static PluginManifest Read(ReadOnlyMemory<byte> json)
    {
        if (json.Span.StartsWith(Encoding.UTF8.Preamble)) json = json[Encoding.UTF8.Preamble.Length..];

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8, AllowDuplicateProperties = false });
            var root = document.RootElement;
            Knows(root, FileName, "format", "name", "author", "description", "run", "commands");

            if (!root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out var number))
                throw new PluginProblem($"{FileName} has to have \"format\": {Format}.");
            if (number != Format) throw new PluginProblem($"It is made for another version of Islet (format {number}; this one knows {Format}).");

            var name = Text(root, "name", 40);
            if (PretendsToBeIslet(name)) throw new PluginProblem("Its name could be taken for Islet's or Microsoft's own.");

            return new PluginManifest(name, Text(root, "author", 60), Text(root, "description", 300), Inside(Text(root, "run", 200, exact: true)), CommandsIn(root));
        }
        catch (JsonException ex)
        {
            var line = ex.LineNumber is { } at ? $" near line {(at + 1).ToString(CultureInfo.InvariantCulture)}" : string.Empty;
            throw new PluginProblem($"{FileName} is not JSON that can be read{line}.");
        }
        catch (InvalidOperationException)
        {
            // Half a character, written out as an escape.
            throw new PluginProblem($"{FileName} has text in it that cannot be read.");
        }
    }

    /// <summary>
    /// Whether it could be taken for something of Islet's or Microsoft's by its name.
    ///
    /// Letters that look alike count as the same ones: "lslet" with an L is the first thing
    /// anybody would try. A name in Greek or Russian is fine, one that has a few such letters
    /// among Latin ones is not, since there is one reason to write that.
    /// </summary>
    internal static bool PretendsToBeIslet(string name)
    {
        var look = LooksLike(name);
        if (look.Contains("ISIET", StringComparison.Ordinal) || look.Contains("MICR0S0FT", StringComparison.Ordinal)) return true;

        var (latin, alike) = (false, false);
        foreach (var letter in name.Normalize(NormalizationForm.FormKC))
        {
            if (char.IsAsciiLetter(letter)) latin = true;

            // Greek, Cyrillic, Armenian and Cherokee, the alphabets that share shapes with ours.
            if (char.IsLetter(letter) && letter is (>= '\u0370' and <= '\u058F') or (>= '\u13A0' and <= '\u13FF') or (>= '\u1C80' and <= '\u1C8F')
                or (>= '\u1F00' and <= '\u1FFF') or (>= '\uA640' and <= '\uA69F') or (>= '\uAB70' and <= '\uABBF')) alike = true;
        }

        return latin && alike;
    }

    /// <summary>The shape of a name, for telling whether two would be taken for one another.</summary>
    internal static string LooksLike(string name)
    {
        var shape = new StringBuilder(name.Length);
        foreach (var letter in name.Normalize(NormalizationForm.FormKD))
        {
            if (letter is '|' or '!' or 'l' or 'L' or '1' or 'i' or 'I' or 'ı') shape.Append('I');
            else if (letter is 'o' or 'O' or '0') shape.Append('0');
            else if (letter is 's' or 'S' or '5' or '$') shape.Append('S');
            else if (letter is 'e' or 'E' or '3') shape.Append('E');
            else if (char.IsLetterOrDigit(letter)) shape.Append(char.ToUpperInvariant(letter));
        }

        return shape.ToString();
    }

    private static List<PluginCommand> CommandsIn(JsonElement root)
    {
        if (!root.TryGetProperty("commands", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new PluginProblem($"{FileName} has no \"commands\", so there would be no way to reach it.");
        if (list.GetArrayLength() > MostCommands) throw new PluginProblem($"It has more than {MostCommands} commands.");

        var commands = new List<PluginCommand>();
        foreach (var entry in list.EnumerateArray())
        {
            Knows(entry, "a command", "keyword", "title", "description");
            var keyword = Text(entry, "keyword", 20);

            if (!IsKeyword(keyword))
                throw new PluginProblem($"\"{keyword}\" cannot be a keyword. Use 2 to 20 small letters, digits or hyphens, beginning with a letter.");
            if (Taken.Contains(keyword) || keyword.StartsWith("ms-", StringComparison.Ordinal))
                throw new PluginProblem($"\"{keyword}:\" means something already, so it cannot be a keyword.");
            if (commands.Exists(other => other.Keyword == keyword)) throw new PluginProblem($"It has the keyword \"{keyword}\" twice.");

            commands.Add(new PluginCommand(keyword, Text(entry, "title", 60), Text(entry, "description", 120, needed: false)));
        }

        return commands;
    }

    internal static bool IsKeyword(ReadOnlySpan<char> typed)
    {
        if (typed.Length is < 2 or > 20 || !char.IsAsciiLetterLower(typed[0])) return false;
        foreach (var letter in typed)
            if (!char.IsAsciiLetterLower(letter) && !char.IsAsciiDigit(letter) && letter != '-') return false;

        return true;
    }

    /// <summary>
    /// The program, as a path that cannot lead out of the folder. That it is one of the
    /// files there is asked later, of the files themselves.
    /// </summary>
    private static string Inside(string run)
    {
        var parts = run.Split('/', '\\');
        foreach (var part in parts)
        {
            // Dots and spaces at the end are taken off by Windows, which would make it
            // another name than the one that was looked at. A colon is a drive, or a
            // second file hidden behind the first.
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.AsSpan().ContainsAny(NotInAFileName))
                throw new PluginProblem("\"run\" has to name a file in its own folder, and nothing outside it.");
        }

        if (!IsScript(run) && !run.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new PluginProblem("\"run\" has to be an .exe or a .ps1.");

        return string.Join('\\', parts);
    }

    private static void Knows(JsonElement element, string what, params ReadOnlySpan<string> properties)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new PluginProblem($"{Capital(what)} is not written as {{ … }}.");
        foreach (var property in element.EnumerateObject())
        {
            if (!properties.Contains(property.Name))
                throw new PluginProblem($"{Capital(what)} has \"{PlainText.Line(property.Name, 30)}\", which Islet does not know.");
        }
    }

    private static string Capital(string what) => what == FileName ? what : char.ToUpperInvariant(what[0]) + what[1..];

    private static string Text(JsonElement element, string property, int most, bool needed = true, bool exact = false)
    {
        var text = string.Empty;
        if (element.TryGetProperty(property, out var value))
        {
            if (value.ValueKind != JsonValueKind.String) throw new PluginProblem($"\"{property}\" has to be text in quotes.");
            var written = value.GetString()!;
            if (written.Length > most) throw new PluginProblem($"\"{property}\" is longer than {most} characters.");
            text = PlainText.Line(written, most);
            if (exact && text != written) throw new PluginProblem($"\"{property}\" has characters in it that cannot be seen, or spaces at an end.");
        }

        if (needed && text.Length == 0) throw new PluginProblem($"{FileName} has no \"{property}\".");
        return text;
    }
}
