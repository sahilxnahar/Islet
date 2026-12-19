// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The classifier, the countdown arithmetic and the lock's teardown are the parts
// worth checking, and all three are internal on purpose: they are how this module
// works, not a surface other modules should reach for. The checkers are named
// rather than the types widened.
[assembly: InternalsVisibleTo("Islet.Modules.Input.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Input.Probe")]
[assembly: InternalsVisibleTo("Islet.Modules.Input.Harness")]
