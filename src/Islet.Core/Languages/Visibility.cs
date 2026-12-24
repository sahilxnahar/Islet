// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The parser, the plural rules and the lookup are what the tool under src\Islet.Languages
// reads the same files with, so that what it approves is what Islet will do.
[assembly: InternalsVisibleTo("Islet.Languages.Tool")]
[assembly: InternalsVisibleTo("Islet.Languages.Tests")]

// Pictures of the page and its notices in each language.
[assembly: InternalsVisibleTo("Islet.Modules.Pomodoro.Tests")]
