// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Shared;

/// <summary>Text from another program, made to fit on one line of Islet's.</summary>
internal static class OneLine
{
    private const int Longest = 120;

    internal static string Of(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= Longest) return line;

        // Not through the middle of an emoji, which is two characters and draws as a
        // box with either one missing.
        var end = char.IsHighSurrogate(line[Longest - 1]) ? Longest - 1 : Longest;
        return line[..end] + "…";
    }
}
