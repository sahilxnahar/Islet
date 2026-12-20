// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The settings round trip is internal, and it is one of the two things in this
// module that can be wrong without looking wrong — the other, the priority
// policy, is public because the settings page shows what it would decide.
//
// Same arrangement as Islet.Modules.Input's AssemblyInfo.cs.
[assembly: InternalsVisibleTo("Islet.Modules.Audio.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.Audio.Probe")]
