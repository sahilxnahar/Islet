// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Storage;

/// <summary>How amounts and lengths of time are written on both pages.</summary>
internal static class Wording
{
    /// <summary>"1.4 GB". One figure after the point below ten and none above, by the region's own rules.</summary>
    internal static string Size(long bytes)
    {
        if (bytes < 0) return "−" + Size(-bytes);

        // Not translated: the units are the same everywhere Windows is.
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;

        // Rounded first: a byte under a megabyte is 1 MB and not 1024 KB.
        while (unit < units.Length - 1 && Math.Round(value) >= 1024)
        {
            value /= 1024;
            unit++;
        }

        var number = value.ToString(unit == 0 || Math.Round(value, 1) >= 10 ? "0" : "0.0", CultureInfo.CurrentCulture);
        return unit == 0 ? Plural(bytes, "1 byte", $"{number} bytes") : $"{number} {units[unit]}";
    }

    internal static string Count(long number) => number.ToString("N0", CultureInfo.CurrentCulture);

    internal static string Files(int number) => Plural(number, "1 file", $"{Count(number)} files");

    internal static string Share(double part, double whole) => whole <= 0 ? ""
        : part / whole is var share && share < 0.01 && part > 0 ? Tr("under 1%")
        : share.ToString("P0", CultureInfo.CurrentCulture);

    /// <summary>How long ago, roughly: nobody clears out by the day.</summary>
    internal static string Ago(long touched, DateTime now)
    {
        // Some files have no time at all, or one that was never true.
        if (touched < new DateTime(1990, 1, 1).ToFileTimeUtc()) return Tr("time unknown");
        var days = (int)Math.Max(0, (now - DateTime.FromFileTimeUtc(touched)).TotalDays);
        if (days < 60) return Plural(days, "1 day ago", $"{days} days ago");
        if (days < 730) return Tr($"{days / 30} months ago");
        return Tr($"{days / 365} years ago");
    }

    internal static string Of(Kind kind) => kind switch
    {
        Kind.Video => Tr("Video"),
        Kind.Pictures => Tr("Pictures"),
        Kind.Sound => Tr("Music and sound"),
        Kind.Documents => Tr("Documents"),
        Kind.Installers => Tr("Installers"),
        Kind.Archives => Tr("Archives"),
        Kind.DiskImages => Tr("Disk images"),
        Kind.Programs => Tr("Programs and their parts"),
        _ => Tr("Everything else"),
    };
}
