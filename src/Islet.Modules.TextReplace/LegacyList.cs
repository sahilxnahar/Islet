// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.TextReplace;

/// <summary>
/// The standalone TextReplacements app's list, and the one-time copy of it.
///
/// That app may still be installed, still running, and still writing to its own
/// folder — so this only ever READS from it. Nothing here moves, renames or
/// deletes the original, and the copy merges without overwriting, so running it
/// twice cannot clobber anything the user has since changed on this side.
/// </summary>
internal static class LegacyList
{
    /// <summary>Where the standalone app keeps its list.</summary>
    internal static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "TextReplacements", "replacements.csv");

    /// <summary>
    /// Whether to put the question to the user at all: once only, and only when
    /// there is nothing here yet to merge it into. Someone who has already built a
    /// list in Islet does not want to be asked about an older one.
    /// </summary>
    internal static bool ShouldOffer(TextReplaceOptions options, ReplacementStore store, string path)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);

        return !options.MigrationOffered
            && store.Count == 0
            && File.Exists(path);
    }

    /// <summary>How many replacements the old list holds, or 0 if it cannot be read.</summary>
    internal static int Count(string path)
    {
        try
        {
            return CsvFile.ReadFile(path, out _).Count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"text-replace: could not read the old app's list: {ex.Message}");
            return 0;
        }
    }

    /// <summary>
    /// Copies the old list in, keeping anything already here. Returns how many
    /// were added. The source file is only opened for reading.
    /// </summary>
    internal static int CopyInto(ReplacementStore store, string path)
    {
        ArgumentNullException.ThrowIfNull(store);

        var incoming = CsvFile.ReadFile(path, out var skipped);
        store.Merge(incoming, overwriteExisting: false, out var added, out _, out _);

        if (skipped > 0) Log.Write($"text-replace: {skipped} row(s) of the old list were malformed");

        return added;
    }
}
