// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The geometry and the settings round trip are the parts worth checking, and both
// are internal on purpose: they are how this module works, not a surface anything
// else should reach for. Rather than widen them to public so a checker can see
// them, the checker is named — the same arrangement the Display module uses.
[assembly: InternalsVisibleTo("Islet.Modules.Radial.Tests")]

// The accessibility checker builds this module's windows directly, because a
// hot key is not something a script on this machine can press. Its harness is
// src\Islet.A11y.Harness.
[assembly: InternalsVisibleTo("Islet.A11y.Harness")]
