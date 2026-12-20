// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The readout logic, the options file and the Bluetooth probe are internal because
// nothing outside this module should depend on them. The checks under tests\ are
// given access so the unit conversions, the colour-band boundaries and the
// decision to leave an unavailable readout off the bar can be checked headlessly,
// without widening the module's surface to do it.
[assembly: InternalsVisibleTo("Islet.Modules.MenuBar.Tests")]

// preview\ is a development-only host that shows the real bar on the real screen
// and renders it to a PNG, so that what it looks like can be checked without
// building the whole suite. It ships with nothing.
[assembly: InternalsVisibleTo("Islet.Modules.MenuBar.Preview")]
