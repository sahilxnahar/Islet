// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The WIC component enumeration behind Formats is internal. The checks in
// Islet.Core\tests look at what this machine actually reports rather than at a
// list of formats someone assumed.
[assembly: InternalsVisibleTo("Islet.Core.Tests")]

// Every step a picture goes through is internal too.
[assembly: InternalsVisibleTo("Islet.Modules.Convert.Tests")]
