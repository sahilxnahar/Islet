// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;

namespace Islet.Modules.Preview;

/// <summary>Sizes, dates and reasons, in words.</summary>
internal static class Say
{
    internal static string Size(long bytes)
    {
        const double K = 1024;
        return bytes switch
        {
            < 1024 => Plural(bytes, $"{bytes} byte", $"{bytes} bytes"),
            < 1024 * 1024 => Tr($"{Short(bytes / K)} KB"),
            < 1024L * 1024 * 1024 => Tr($"{Short(bytes / K / K)} MB"),
            < 1024L * 1024 * 1024 * 1024 => Tr($"{Short(bytes / K / K / K)} GB"),
            _ => Tr($"{Short(bytes / K / K / K / K)} TB"),
        };
    }

    /// <summary>Three figures, as File Explorer does: 1.23, 12.3, 123.</summary>
    private static string Short(double number) =>
        number.ToString(number < 9.995 ? "0.##" : number < 99.95 ? "0.#" : "0", CultureInfo.CurrentCulture);

    internal static string When(DateTime time) =>
        time.Year < 1980
            ? Tr("not known", "a date")
            : time.ToString("d MMM yyyy", CultureInfo.CurrentCulture) + ", " + time.ToString("t", CultureInfo.CurrentCulture);

    internal static string Time(TimeSpan time) =>
        time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    internal static string Files(long count) => Plural(count, $"{count:N0} file", $"{count:N0} files");

    internal static string Folders(long count) => Plural(count, $"{count:N0} folder", $"{count:N0} folders");

    /// <summary>Why a file could not be shown, without its name: that is above this already.</summary>
    internal static string Why(Exception ex) => ex switch
    {
        OnlineOnlyException => Tr("This is only online. Showing it would download it, so Islet has left it there. Opening it will download it."),
        FileNotFoundException or DirectoryNotFoundException => Tr("It is no longer there."),
        UnauthorizedAccessException => Tr("Windows does not allow Islet to read it."),
        IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) } => Tr("Another program is using it and does not let anybody else read it."),
        _ => Tr("Windows could not read it."),
    };
}
