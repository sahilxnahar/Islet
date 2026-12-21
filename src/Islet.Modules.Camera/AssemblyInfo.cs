// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Islet.Modules.Camera.Tests")]

// The accessibility checker builds this module's windows directly, because a
// hot key is not something a script on this machine can press. Its harness is
// src\Islet.A11y.Harness.
[assembly: InternalsVisibleTo("Islet.A11y.Harness")]
