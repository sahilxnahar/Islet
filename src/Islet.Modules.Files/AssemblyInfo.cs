// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// Naming, planning, scanning and the guards are internal: worth checking, and not
// something another module should reach for.
[assembly: InternalsVisibleTo("Islet.Modules.Files.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Files.Harness")]
