// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The options file, the module's own state and its bounded history are internal
// because nothing outside this module should depend on them. The checks under
// tests\ are given access so that the history bound and the settings round-trip
// can be checked without widening the module's surface to do it.
[assembly: InternalsVisibleTo("Islet.Modules.Alerts.Tests")]
