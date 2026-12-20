// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// When a file counts as finished, and when a device's battery is worth interrupting
// somebody about, are the two decisions in this module that are worth checking and
// that nobody can see. They are implementation detail rather than a surface another
// module should reach for — IslandSurface is that surface — so the checker is named
// here instead of widening them to public.
[assembly: InternalsVisibleTo("Islet.Modules.DynamicIsland.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.DynamicIsland.Harness")]
