// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// Everything worth checking here is internal: the wording, the redaction, the parsing of
// what the WLAN API hands back, and the speed test's arithmetic. Naming the checkers is
// cheaper than widening a surface nothing else should reach for.
[assembly: InternalsVisibleTo("Islet.Modules.Network.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Network.Harness")]
