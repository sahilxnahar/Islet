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

// The update path is checked by its own suite, under update-tests\. The parts it
// reaches for are the ones with no safe way to exercise them from outside: the
// install-kind decision takes the machine's state as arguments so the checks can walk
// it through cases this machine is not in, and the swap script's quoting has to be
// read as text because the only other way to test it is to let it run.
[assembly: InternalsVisibleTo("Islet.Core.UpdateTests")]

// The focus timer's harness reads the real Do Not Disturb to prove it was put back.
[assembly: InternalsVisibleTo("Islet.Modules.Pomodoro.Harness")]
