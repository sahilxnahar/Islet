// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The allowlist and the winget table parser are internal on purpose: neither is a
// surface another module should reach for, and widening them to public so a checker
// can see them would be the wrong trade. The checker is named instead.
//
// The allowlist in particular is the one piece of this module where a mistake
// deletes somebody's work, so it is also the piece with the most checks pointed
// at it. See tests\Checks.cs.
[assembly: InternalsVisibleTo("Islet.Modules.Upkeep.Tests")]

// The harness hosts the two pages outside the Islet host so they can be looked at
// before the module is registered, and prints what a real scan of this machine
// measures. It is a manual driver, not part of the suite.
[assembly: InternalsVisibleTo("Islet.Modules.Upkeep.Harness")]
