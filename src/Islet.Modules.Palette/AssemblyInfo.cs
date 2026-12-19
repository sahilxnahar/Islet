// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The radial menu is populated from this module's command list rather than from a
// second one of its own, which is the only way the two stay the same as commands
// are added. `PaletteCommand` and `CommandOutcome` are already public; `Commands`
// — the builder — is not, and widening it to public would make an internal detail
// of the palette part of its published surface for the sake of one caller inside
// the same solution. Naming the caller is the smaller change.
[assembly: InternalsVisibleTo("Islet.Modules.Radial")]
