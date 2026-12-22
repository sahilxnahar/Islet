// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The page's wording rules are internal: how a finding turns into a row, and how a
// list of screens or drives turns into a sentence. They are worth checking and they
// are not a surface another module should reach for, so the checker is named rather
// than the methods widened.
[assembly: InternalsVisibleTo("Islet.Modules.Machine.Tests")]

// The harness prints the same sentences the page draws, which is the point of it:
// a dump that composed its own wording would be checking the harness.
[assembly: InternalsVisibleTo("Islet.Modules.Machine.Harness")]
