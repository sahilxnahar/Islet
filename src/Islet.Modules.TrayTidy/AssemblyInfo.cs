// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The registry reader, the UI Automation scanner and the module's own state are
// internal because nothing outside this module should depend on them. They are
// also the only parts whose behaviour is a claim about Windows rather than about
// this code, so the harness under harness\ — which measures those claims against
// the real notification area — is given access to them.
[assembly: InternalsVisibleTo("Islet.Core.Tests")]
[assembly: InternalsVisibleTo("Islet.Modules.TrayTidy.Harness")]

// The accessibility checker builds this module's windows directly, because a
// hot key is not something a script on this machine can press. Its harness is
// src\Islet.A11y.Harness.
[assembly: InternalsVisibleTo("Islet.A11y.Harness")]
