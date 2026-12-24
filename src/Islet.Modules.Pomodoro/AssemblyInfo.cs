// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The cycle is the part of this module worth checking and the part nobody can see:
// when a focus block ends, which break follows it, what a second start does to a
// block already running, and what happens to a block the machine slept through. It
// is implementation detail rather than a surface another module should reach for —
// IslandTimer is that surface — so the checker is named here instead of widening it
// to public.
[assembly: InternalsVisibleTo("Islet.Modules.Pomodoro.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Pomodoro.Harness")]

// Timers are checked beside a real focus block, with its lengths supplied, because the ones
// on disk would switch on the real Do Not Disturb.
[assembly: InternalsVisibleTo("Islet.Modules.Timers.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Timers.Harness")]
