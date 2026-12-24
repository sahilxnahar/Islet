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

// The focus timer draws into this window, and the only way to photograph the
// panel it draws into is to open it — which, on an island with no mouse, means
// DriveExpanded. The Pomodoro module itself sees none of this: it is named here
// for its harness alone, the same bargain the island's own harness already makes.
[assembly: InternalsVisibleTo("Islet.Modules.Pomodoro.Harness")]

// A timer beside a focus block: whose it is on the island, and that no button of the one
// reaches the other.
[assembly: InternalsVisibleTo("Islet.Modules.Timers.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Timers.Harness")]
