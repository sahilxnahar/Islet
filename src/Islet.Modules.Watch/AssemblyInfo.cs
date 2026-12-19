// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The arithmetic is the part worth checking and the part nobody can see: region
// clamping, the fit-into-a-box scaling, title matching, the frame clock and the
// settings round trip are all implementation detail, not a surface other modules
// should reach for. Rather than widen them to public so a checker can see them, the
// two programs that need them are named.
[assembly: InternalsVisibleTo("Islet.Modules.Watch.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Watch.Harness")]
