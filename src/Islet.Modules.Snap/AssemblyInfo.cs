// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The layout arithmetic and the window-eligibility rules are internal because
// nothing outside this module should depend on them, and they are exactly the
// parts that can be wrong without looking wrong. The live harness under harness\
// starts the module outside the Islet host and snaps real windows with it.
[assembly: InternalsVisibleTo("Islet.Core.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Snap.Harness")]

// The accessibility checker builds this module's windows directly, because a
// hot key is not something a script on this machine can press. Its harness is
// src\Islet.A11y.Harness.
[assembly: InternalsVisibleTo("Islet.A11y.Harness")]
