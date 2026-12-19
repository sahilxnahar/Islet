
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

### What is left

`Microsoft.Windows.SDK.NET.dll` is 24 MB mapped and loads at startup for the
now-playing readout alone. Making it lazy would help a user who turns that row off.
Getting below roughly 20 MB would mean leaving WPF, which is a rewrite, not a tuning
pass.
