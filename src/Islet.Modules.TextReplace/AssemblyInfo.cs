// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The matcher's primitives — boundary rules, longest-suffix lookup, case folding —
// are internal because nothing outside this module should depend on them, but they
// are exactly the parts that can be wrong without looking wrong, so the check
// runner sees them.
[assembly: InternalsVisibleTo("Islet.Modules.TextReplace.Tests")]

// The live harness under harness\ starts the module outside the Islet host and
// drives a real application with it. It needs the same internals.
[assembly: InternalsVisibleTo("Islet.Modules.TextReplace.Harness")]
