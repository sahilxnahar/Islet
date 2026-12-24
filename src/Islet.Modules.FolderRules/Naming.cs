// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;

namespace Islet.Modules.FolderRules;

/// <summary>What a file is called after a rule, and what Windows will not take.</summary>
internal static class Naming
{
    /// <summary>
    /// The words in braces, which stand for something about the file. Not translated: they are
    /// kept in the rule. The page has a button for each, with what it means.
    /// </summary>
    internal static readonly string[] Pieces = ["{name}", "{date}", "{year}", "{month}", "{day}", "{time}"];

    private const int LongestName = 255;

    /// <summary>MAX_PATH less the end of the string. Islet can go past it; many programs cannot.</summary>
    private const int LongestPath = 259;

    // Not translated: names Windows keeps for devices.
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM\u00B9", "COM\u00B2", "COM\u00B3",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3",
    };

    /// <summary>The ending is never changed: it says which program opens the file.</summary>
    internal static string Fill(string pattern, string name, DateTime date)
    {
        var ending = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);

        // The name last, so that a file called "{date}" is not filled in as well.
        var filled = pattern
            .Replace("{date}", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{year}", date.ToString("yyyy", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{month}", date.ToString("MM", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{day}", date.ToString("dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", date.ToString("HH-mm", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{name}", stem, StringComparison.OrdinalIgnoreCase);
        return filled.Trim() + ending;
    }

    internal static string Numbered(string name, int number) =>
        number < 2 ? name : string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileNameWithoutExtension(name)} ({number}){Path.GetExtension(name)}");

    /// <summary>What is wrong with a pattern whatever file it is used on, or null.</summary>
    internal static string? Problem(string pattern)
    {
        var left = pattern;
        foreach (var piece in Pieces) left = left.Replace(piece, "", StringComparison.OrdinalIgnoreCase);
        if (left.AsSpan().IndexOfAny('{', '}') >= 0) return Tr("There is something in braces that Islet does not know. Use the buttons to put one in.");
        return NameProblem(Fill(pattern, "a.txt", new DateTime(2026, 1, 2)));
    }

    internal static string? NameProblem(string name)
    {
        if (name.Length > LongestName) return Tr("The name would be too long for Windows.");
        foreach (var c in name)
        {
            if (c < ' ' || "<>:\"/\\|?*".Contains(c)) return Tr("The name would have a character in it that Windows does not allow.");
        }

        var stem = name.Split('.')[0].TrimEnd(' ');
        if (stem.Length == 0 && Path.GetFileNameWithoutExtension(name).Trim(' ', '.').Length == 0) return Tr("There would be no name left.");
        if (name[^1] is '.' or ' ') return Tr("Windows does not allow a name to end in a dot or a space.");
        return Reserved.Contains(stem) ? Tr("Windows keeps that name for itself.") : null;
    }

    internal static string? PathProblem(string path) => path.Length > LongestPath ? Tr("With its folder the name would be too long for many programs.") : null;
}
