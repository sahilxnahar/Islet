
## What Islet costs to run

Measured on the development machine (i5-13420H, Intel iGPU, Windows 11 build 26300),
release build, every module on, settled for a minute:

| | private | CPU idle | threads | DLLs |
|---|---|---|---|---|
| before this work | 98.5 MB | 1.8% | 37 | 215 |
| after | 55 MB | 0.4% | 15 | 164 |
| after a session with every page opened and closed | 77 MB | — | 20 | — |
| before, same session | 216 MB | — | 56 | — |

The floor — WPF, the tray icon, no modules — is 20 MB. Text replacement adds 0.1 MB.

### Where it was going

The managed heap was never the problem: it sits at about 18 MB and the GC keeps it
there. Three things were:

**The GPU path nothing used.** Seven of Islet's twelve windows set
`AllowsTransparency`, and WPF renders a layered window on the CPU whatever the render
mode says — including the island and the menu bar, the two that are always on screen.
Hardware rendering therefore loaded the Intel driver stack (`igc64.dll` alone is 83 MB
mapped), its threads and its per-frame work, for windows that never asked the GPU for
anything. `RenderOptions.ProcessRenderMode = SoftwareOnly` is now the default and is
both lighter and faster here. `UseHardwareRendering` in settings turns it back on for
a machine where that trade comes out differently.

**Windows built at sign-in for features nobody had used yet.** Five modules
constructed their window in `Start()` — Convert, the mixer, the quick panel, the
palette, tray tidy — to save a few tens of milliseconds on a first open that most
sessions never perform. Each cost 25-30 MB of visual tree. They are built on first use
now.

**Pages kept after the window closed.** The app window builds a page once and keeps it,
so returning to one finds it where you left it. That is right while the window is open
and wrong once it is shut: a visited-every-page session held about 45 MB of visual
trees nobody could see, for a window that spends most of its life hidden. Closing it
now drops every page but the one you were on. A view holding unfinished work — a
conversion running, replacements edited but not saved — keeps itself, via `IRetainsWork`.

An explicit `GC.Collect` after that release was tried and removed: it bought a dip of
about a megabyte that the next minute of menu-bar allocation undid.

What that release does *not* do is hand the memory straight back, and the difference
matters because it is the number a person looking at Task Manager sees. Measured on
one build, 20 December: fresh and never opened, 56.5 MB private; after opening the
window and walking all 28 pages, 105.5 MB; twelve seconds after closing it, 101.6 MB.
So the trees are dereferenced, and about 4 MB of the 45 comes back promptly. The rest
is the managed heap keeping pages it has already reclaimed, which it will reuse rather
than return.

That is ordinary .NET behaviour and not a leak — a later session showed the figure
going up and down, 72 to 82 to 73 to 77, under continuous load. It is written down
because "closing the window drops every page" is true of the object graph and not of
the memory, and stating the first while someone watches the second is how a true
sentence misleads. The honest claim is that an idle Islet that has never shown its
window costs about 56 MB, and that opening it costs more for as long as the process
lives.

Forcing the issue is possible — `GCSettings.LargeObjectHeapCompactionMode` plus a
blocking collection would return most of it — and is deliberately not done, for the
reason the paragraph above gives: the measured gain was about a megabyte, paid for
with a visible pause.

**The WinRT projection, loaded before anyone asked for it.** The now-playing readout
needs `Microsoft.Windows.SDK.NET.dll`, and the island used to reach for the media
session the moment it appeared. The row it feeds only exists while the island is
expanded, so the projection is now loaded on the first hover, and not at all if the
media row is switched off.

A caution about reading mapped sizes: that DLL is 24 MB mapped, and deferring it does
**not** save 24 MB of private memory. Measured either side of the first hover:

| | private | working set | DLLs |
|---|---|---|---|
| island never opened | 55.8 MB | 127 MB | 161 |
| after the first hover | 60.2 MB | 147 MB | 168 |

So it is worth about 4 MB private and 20 MB of working set, deferred rather than
removed. Mapped module size is mostly shared, file-backed metadata paged in on demand;
it is a good way to find what a process is dragging in, and a bad way to predict what
not loading it will save.

### What is left

Getting below roughly 20 MB would mean leaving WPF, which is a rewrite, not a tuning
pass.

The media row itself is still unverified end to end: no application on the development
machine publishes to the Windows media transport controls — VLC 3.x does not — so the
row has never been seen with a real track in it. `Now playing ready` in the log
confirms Windows hands back a session manager; it does not confirm the row renders.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
