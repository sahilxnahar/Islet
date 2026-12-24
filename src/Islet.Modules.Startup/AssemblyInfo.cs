// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The parsing, the on/off encoding and the arithmetic are internal: worth checking,
// and not something another module should reach for.
[assembly: InternalsVisibleTo("Islet.Modules.Startup.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Startup.Harness")]
