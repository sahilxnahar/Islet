// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The JSON context, the thermal-zone and storage sensor readers and the key-name
// table are internal because nothing outside this assembly should depend on them,
// and they are exactly the parts that can be wrong without looking wrong. The
// headless checks under tests\ exercise them directly.
//
// Same arrangement as Islet.Modules.Snap's AssemblyInfo.cs.
[assembly: InternalsVisibleTo("Islet.Core.Tests")]
