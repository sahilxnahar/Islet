// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Files;

internal static class FileWording
{
    internal static string Size(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }

        // 1023.7 KB would be shown as 1024 KB.
        if (unit is > 0 and < 4 && Math.Round(value, value < 10 ? 1 : 0) >= 1024) { value /= 1024; unit++; }

        return unit == 0
            ? bytes == 1 ? "1 byte" : string.Create(CultureInfo.CurrentCulture, $"{Math.Max(0, bytes)} bytes")
            : value.ToString(value < 10 ? "0.#" : "0", CultureInfo.CurrentCulture) + " " + units[unit];
    }

    internal static string Files(int count) => count == 1 ? "1 file" : string.Create(CultureInfo.CurrentCulture, $"{count:n0} files");

    internal static string Count(int count, string one, string many) =>
        count == 1 ? $"1 {one}" : string.Create(CultureInfo.CurrentCulture, $"{count:n0} {many}");

    /// <summary>What the scan found, with everything it did not look at in the same breath.</summary>
    internal static string Summary(DuplicateReport report)
    {
        var skipped = report.Skipped;
        List<string> parts =
        [
            report.Groups.Count == 0
                ? $"No duplicates among {Files(report.FilesSeen)}."
                : $"{Count(report.Groups.Count, "set", "sets")} of identical files among {Files(report.FilesSeen)}. " +
                  $"Up to {Size(report.CouldFree)} could come back.",
        ];

        if (skipped.CloudOnly > 0) parts.Add($"{Count(skipped.CloudOnly, "is", "are")} only in the cloud and not compared, because that would download them.");
        if (skipped.Links > 0) parts.Add($"{Count(skipped.Links, "link", "links")} not followed.");
        if (skipped.Protected > 0) parts.Add($"{Count(skipped.Protected, "place", "places")} that belong to Windows or a program passed over.");
        if (skipped.Unreadable > 0) parts.Add($"{skipped.Unreadable} could not be read.");
        if (skipped.Changed > 0) parts.Add($"{skipped.Changed} changed while the scan ran.");
        return string.Join(" ", parts);
    }

    internal static string Progress(ScanProgress p) => p.Stage switch
    {
        ScanStage.Listing => $"Looking through the folders: {Files(p.Files)} so far.",
        ScanStage.Beginnings => $"Comparing the beginning and end of files of the same size: {p.Fraction:P0}.",
        _ => $"Comparing whole files: {Size(p.Bytes)} of {Size(p.OfBytes)}.",
    };
}
