// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using static Islet.Core.Tests.Checks;

namespace Islet.Core.Tests;

internal static class PageSearchChecks
{
    internal static void Run()
    {
        Section("Page search — what the sidebar keeps");

        Check("an empty box keeps every page", PageSearch.Matches("", "Volume mixer"));
        Check("spaces alone keep every page", PageSearch.Matches("   ", "Volume mixer"));
        Check("no text at all is treated as empty", PageSearch.Matches(null, "Volume mixer"));
        Check("the start of a word is enough", PageSearch.Matches("mix", "Volume mixer"));
        Check("capitals do not matter", PageSearch.Matches("VOL", "Volume mixer"));
        Check("the middle of a word is not a match", !PageSearch.Matches("ram", "Program settings"));
        Check("words may come in any order", PageSearch.Matches("mix vol", "Volume mixer"));
        Check("every word has to be found", !PageSearch.Matches("volume banana", "Volume mixer"));
        Check("words may come from different texts", PageSearch.Matches("volume speaker", "Volume mixer", null, "sound speaker"));
        Check("a hyphen separates words", PageSearch.Matches("in", "What starts at sign-in"));
        Check("punctuation typed on its own changes nothing", PageSearch.Matches("-", "Volume mixer"));
    }
}