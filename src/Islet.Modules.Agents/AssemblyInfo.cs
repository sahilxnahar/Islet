// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The classifier is the part worth checking and it is internal on purpose: it is
// how this module decides, not a surface anything else should reach for. Rather
// than widen it to public so a checker can see it, the checker is named — the same
// arrangement the Display module uses.
[assembly: InternalsVisibleTo("Islet.Modules.Agents.Tests")]
