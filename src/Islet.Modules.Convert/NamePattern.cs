// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers;
using System.Globalization;

namespace Islet.Modules.Convert;

/// <summary>
/// The names of the new files, from a pattern such as <c>Goa [number]</c>.
///
/// The words in brackets are in English in every language: they are typed into a box, and a
/// pattern somebody wrote down should go on working. The page has a button for each.
/// </summary>
internal static class NamePattern
{
    internal const string Name = "[name]", Number = "[number]", Date = "[date]";

    private static readonly SearchValues<char> NotAllowed = SearchValues.Create([.. Path.GetInvalidFileNameChars()]);

    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    internal static bool WantsDate(string pattern) => pattern.Contains(Date, StringComparison.OrdinalIgnoreCase);

    /// <param name="pattern">What was typed. Empty means the old name.</param>
    /// <param name="oldName">Without its ending.</param>
    /// <param name="place">1 for the first file.</param>
    /// <param name="count">How many there are, so that 7 of 120 is 007 and the names sort.</param>
    /// <param name="date">When the picture was taken, or the file last changed.</param>
    internal static string Make(string pattern, string oldName, int place, int count, DateTime date)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return oldName;

        var digits = Math.Max(2, count.ToString(CultureInfo.InvariantCulture).Length);

        // The old name goes in last: a file may be called "[date]" itself.
        var made = pattern
            .Replace(Number, place.ToString("D" + digits, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace(Date, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace(Name, oldName, StringComparison.OrdinalIgnoreCase);
        return Allowed(made, oldName);
    }

    /// <summary>The same with a dash for every sign Windows does not allow in a name.</summary>
    internal static string Allowed(string wanted, string otherwise)
    {
        var made = string.Create(wanted.Length, wanted, static (to, from) =>
        {
            for (var i = 0; i < to.Length; i++) to[i] = NotAllowed.Contains(from[i]) ? '-' : from[i];
        }).Trim().TrimEnd('.', ' ');

        if (made.Length == 0) return otherwise;

        // Windows still takes these for the printer and the serial port, with or without an ending.
        return Devices.Contains(made.Split('.')[0].TrimEnd()) ? "_" + made : made;
    }
}
