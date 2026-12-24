// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;

// The history store's trimming and de-duplication rules, and the watcher's
// privacy-marker check, are internal and are the parts of this module where a
// mistake is silent — a copy that should never have been recorded looks exactly
// like one that should. The checks in Islet.Core\tests exercise them.
[assembly: InternalsVisibleTo("Islet.Core.Tests")]

// The URL cleaner's removal, host-scope and exception tables are internal and are
// the single most dangerous thing in this module: a wrong entry there does not
// crash, it quietly breaks one link in fifty, and the user finds out from whoever
// they sent it to. tests\ walks the real tables rather than a copy of them.
[assembly: InternalsVisibleTo("Islet.Modules.Clipboard.Tests")]

// The live harness under harness\ runs the watcher and the auto-clear outside the
// Islet host, against the real Win32 clipboard. Table checks cannot prove that the
// rewritten link actually reaches the clipboard, or that a session-lock
// notification really arrives; that needs the real thing.
[assembly: InternalsVisibleTo("Islet.Modules.Clipboard.Harness")]

// Pasting in order is tried in real windows by the harness of Text Tools, which has them, and
// which gives back every kind of content that was on the clipboard.
[assembly: InternalsVisibleTo("Islet.Modules.TextTools.Harness")]

// The accessibility checker builds this module's windows directly, because a
// hot key is not something a script on this machine can press. Its harness is
// src\Islet.A11y.Harness.
[assembly: InternalsVisibleTo("Islet.A11y.Harness")]
