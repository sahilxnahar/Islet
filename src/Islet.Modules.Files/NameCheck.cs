// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Files;

/// <summary>Whether Windows will take a file name, and what is wrong with it if not.</summary>
internal static class NameCheck
{
    internal const int LongestName = 255;

    /// <summary>MAX_PATH less the end of the string. Islet can go past it; many programs cannot.</summary>
    internal const int LongestPath = 259;

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM\u00B9", "COM\u00B2", "COM\u00B3",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3",
    };

    /// <summary>What is wrong with the name, as a sentence, or null when nothing is.</summary>
    internal static string? Problem(string name)
    {
        if (name.Length == 0) return "There would be no name left.";
        if (name.Length > LongestName) return $"The name would be {name.Length} characters long. Windows allows {LongestName}.";

        foreach (var c in name)
        {
            if (c < ' ') return "The name would have a tab, a line break or another control character in it.";
            if ("<>:\"/\\|?*".Contains(c)) return $"Windows does not allow {c} in a name.";
        }

        // Half of a pair. Windows would take it, and nothing could write it down for the undo.
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsHighSurrogate(name[i]) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1])) i++;
            else if (char.IsSurrogate(name[i])) return "The name has a broken character in it.";
        }

        // Windows drops these at the end without saying so, so the file would get another name.
        if (name[^1] is '.' or ' ') return "Windows does not allow a name to end in a dot or a space.";

        // "nul.txt" and "NUL .txt" are the device as well, not only "NUL".
        var stem = name.Split('.')[0].TrimEnd(' ');
        return Reserved.Contains(stem) ? $"Windows keeps the name {stem.ToUpperInvariant()} for itself." : null;
    }

    internal static string? PathProblem(string folder, string newName, string oldName)
    {
        var length = Path.Combine(folder, newName).Length;
        return length > LongestPath && newName.Length > oldName.Length
            ? $"With its folder the name would be {length} characters long, and many programs cannot open more than {LongestPath}."
            : null;
    }
}
