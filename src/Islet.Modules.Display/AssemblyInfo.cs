// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The parts worth checking here are internal on purpose: the range scaling and the
// settings round trip are implementation detail, not a surface other modules should
// reach for. Rather than widen them to public so a checker can see them, the checker
// is named.
[assembly: InternalsVisibleTo("Islet.Modules.Display.Tests")]
