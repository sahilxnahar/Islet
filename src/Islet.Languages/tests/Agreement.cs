// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Islet.Languages.Tests;

/// <summary>
/// Every way of writing a sentence, to prove that what the tool reads out of the source is
/// what Islet looks up when it runs. If the two ever disagree about a brace or a line
/// break, the translation is in the file and is never found, and nothing says so.
///
/// So this file is compiled, and is also copied beside the program for the tool to read.
/// </summary>
internal static class Agreement
{
    private const string App = "Islet";

    private const string Folder = "the " + App + " folder";

    internal static IEnumerable<string> Everything(int n, string name, DateTime when, bool yes)
    {
        yield return Tr("Plain");
        yield return Tr("With {braces} and \"quotes\", a \\ and a tab\t.");
        yield return Tr("One part, " + "and another.");
        yield return Tr("Opens " + Folder + " now");
        yield return Tr($"Opens {Folder} at once");
        yield return Tr($"Opens {Folder} for {name}");
        yield return Tr(@"Verbatim ""quotes"" and C:\path");
        yield return Tr("""
            Raw text
            on two lines
            """);
        yield return Tr("Two\nlines");
        yield return Tr($"{name} at the front");
        yield return Tr($"At the end {name}");
        yield return Tr($"{n} of {name}, {n}");
        yield return Tr($"{n:n0} of {when:d} and {n,6} and {n}");
        yield return Tr($"Real {{braces}} and {name}");
        yield return Tr($"First {name} " + $"and then {n}.");
        yield return Tr($"{(yes ? n : 0)} and {name.ToUpperInvariant()} and {Math.Max(n, 1)}");
        yield return Tr($"No values in this one");
        yield return Tr(yes ? "Yes, it is" : "No, it is not");
        yield return Tr(n switch { 0 => "None of them", _ => "Some of them" });
        yield return Tr("Open", "button");
        yield return Tr("Open", "state of a port");
        yield return Tr($"Open {name}", "button");
        yield return Plural(n, $"{n} file", $"{n} files");
        yield return Plural(n, "One file", $"{n} files");
        yield return Plural(n, "The file is gone", "The files are gone");
        yield return Plural(n, $"{n} file in {name}", $"{n} files in {name}", "folder");
        yield return TrKeywords("timer countdown");
    }
}
