// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// Matching, placement and the monitor memory are the parts of this module that go
// wrong quietly, and none of them is a surface another module should reach for.
[assembly: InternalsVisibleTo("Islet.Modules.Layouts.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Layouts.Harness")]
