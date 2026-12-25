// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>What a program is called, for people.</summary>
public static class DescribedName
{
    /// <summary>
    /// The description out of a program's file, or null where it is no better than the file's
    /// name. Notepad in Windows 11 describes itself as "Notepad.exe".
    /// </summary>
    public static string? FromDescription(string? description)
    {
        var text = description?.Trim();
        return string.IsNullOrEmpty(text) || text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? null : text;
    }
}
