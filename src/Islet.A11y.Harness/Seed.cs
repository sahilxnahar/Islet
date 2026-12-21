// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;

namespace Islet.A11y.Harness;

/// <summary>
/// Fake data, shaped like the real thing, written into the sandbox folder.
///
/// <para>Three of the windows this harness opens are lists of the user's own
/// material: the clipboard history, the replacements list and the shelf. On this
/// machine the replacements list holds bank details and a home address, and the
/// clipboard holds whatever was last copied. None of that is loaded here — the
/// sandbox is empty when the process starts — but an empty list proves nothing
/// about the checker's masking, because a list with no rows has nothing to mask.
/// </para>
///
/// <para>So the sandbox is seeded with rows that <b>look</b> like the dangerous
/// ones and are not: a bank-account-shaped number that belongs to nobody, a
/// street address on a street that does not exist. If any of these strings turns
/// up in the checker's output, the masking has a hole — and finding that out has
/// cost nothing. Every value here is also distinctive enough to grep for, which
/// is exactly how the masking is tested.</para>
/// </summary>
internal static class Seed
{
    /// <summary>
    /// The strings that must never appear in the checker's output. Kept here, in
    /// one list, so the test for the masking is a search for these and not a
    /// judgement call. GB29 NWBK is the IBAN documentation example; the rest are
    /// invented.
    /// </summary>
    internal static readonly string[] MustNeverBePrinted =
    [
        "GB29NWBK60161331926819",
        "41 Nonesuch Terrace, Thornbury",
        "sparrowhawk-cantilever-9471",
    ];

    internal static void Write(string sandbox)
    {
        // The replacements list, as the CSV the store reads back. Written as a
        // file rather than through the store so that the window's own Load() is
        // the thing being exercised.
        File.WriteAllLines(
            Path.Combine(sandbox, "replacements.csv"),
            [
                "trigger,expansion",
                "@iban," + MustNeverBePrinted[0],
                "@addr,\"" + MustNeverBePrinted[1] + "\"",
                "@pw," + MustNeverBePrinted[2],
                "@sig,Kind regards",
            ]);

        // Two real files for the shelf, which drops a path that is not on disk.
        var files = Path.Combine(sandbox, "shelf-files");
        Directory.CreateDirectory(files);

        foreach (var name in new[] { "quarterly-review.txt", "bank-mandate.txt" })
        {
            var path = Path.Combine(files, name);
            if (!File.Exists(path)) File.WriteAllText(path, MustNeverBePrinted[1]);
        }

        // The scratchpad, which is a plain text file beside the rest.
        File.WriteAllText(
            Path.Combine(sandbox, "scratchpad.txt"),
            string.Create(
                CultureInfo.InvariantCulture,
                $"Account {MustNeverBePrinted[0]}\nShipping to {MustNeverBePrinted[1]}\n"));
    }

    internal static string[] ShelfFiles(string sandbox) =>
        [.. Directory.EnumerateFiles(Path.Combine(sandbox, "shelf-files"))];
}
