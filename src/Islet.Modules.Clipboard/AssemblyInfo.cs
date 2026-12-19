// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The history store's trimming and de-duplication rules, and the watcher's
// privacy-marker check, are internal and are the parts of this module where a
// mistake is silent — a copy that should never have been recorded looks exactly
// like one that should. The checks in Islet.Core\tests exercise them.
[assembly: InternalsVisibleTo("Islet.Core.Tests")]
