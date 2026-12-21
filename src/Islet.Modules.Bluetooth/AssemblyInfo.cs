// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The planner and the classifier are the parts worth checking and the parts nobody
// can see from outside: which devices are in scope, the keyboard-and-mouse guard,
// and what a wake restores. Rather than widen them to public so a checker can reach
// them, the one program that needs them is named.
[assembly: InternalsVisibleTo("Islet.Modules.Bluetooth.Tests")]
