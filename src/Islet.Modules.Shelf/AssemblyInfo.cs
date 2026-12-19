// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The shelf store and the scratchpad buffer are the two things worth checking, and
// both are public anyway. What is internal and still wanted by the checker is the
// seam in ScratchpadFile that lets a child process be killed between writing the
// temporary file and moving it into place — the only honest way to prove the write
// is atomic.
[assembly: InternalsVisibleTo("Islet.Modules.Shelf.Tests")]
