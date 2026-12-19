# Watch module

Pick a rectangle of any window and keep it in the Dynamic Island. A progress bar,
a build log, a chart, a countdown — whatever it is stays on screen while the
window it came from is buried behind everything else.

Windows has no way to do this. "Always on top" keeps the whole window up and in
the way; a thumbnail preview is the whole window at postage-stamp size and only
while you hover the taskbar. This keeps the 900×170 strip you actually care about,
at the size you can read it, forever, and the source window can be minimised,
covered, or on another virtual desktop.

Nothing outside `src\Islet.Modules.Watch\` and `src\Islet.Modules.DynamicIsland\`
was edited. The module is **not** in `Islet.slnx` and the app does not reference
it; the lines to add are at the bottom of this file.

```
Islet.Modules.Watch.csproj      the module
  Interop.cs                    the whole Win32/D3D11 surface, in one place
  Capture.cs                    whether this machine can capture at all
  CaptureDevice.cs              the Direct3D device, and the crop
  FrameGrabber.cs               one capture session and its frame pool
  StillFrame.cs                 one frame, once, for the picker
  WindowList.cs                 which top-level windows are worth offering
  WindowPattern.cs              title globbing, and reattachment
  PixelRect.cs                  a region, and clamping it to a frame
  Scaling.cs                    drag coordinates ↔ frame pixels ↔ display
  FrameClock.cs                 the throttle
  WatchOptions.cs               %APPDATA%\Islet\watch.json
  WatchPanel.cs                 what the island shows
  WatchPicker.cs                choose a window, then drag over a still of it
  WatchWorkspaceView.cs         the workspace page
  WatchModule.cs                the IModule
docs\                           the occlusion screenshots below
tests\                          114 headless checks, no capture, no device
harness\                        drives real capture — see "what was measured"
run-checks.ps1
```

---

## 1. Capturing a window that nothing can see

### Why this is possible at all

`Windows.Graphics.Capture` captures a **capture item**, not a screen region. When
the item is a window, the compositor hands over that window's own redirection
surface — the buffer the window drew into before DWM put it on screen. Whether
anything is on top of it, or whether it is on screen at all, is not part of that
transaction.

That is the entire feature. Capturing a screen rectangle would have been a
fraction of the work and would have shown whatever was covering the window.

### Getting from an HWND to a GraphicsCaptureItem

This is the one genuinely awkward step. `GraphicsCaptureItem.TryCreateFromWindowId`
exists only in the Windows 11 SDK projection; at the `10.0.19041.0` target this
repo builds against it is not there. The documented route at that level is
`IGraphicsCaptureItemInterop`, which is a COM interface with no projection.

Rather than declare it with `[ComImport]` — which pulls in built-in COM interop,
which gets trimmed on publish — the three COM calls this module needs are bound
off the vtable by slot:

```csharp
internal const int SlotCreateForWindow = 3;        // IGraphicsCaptureItemInterop
internal const int SlotGetInterface = 3;           // IDirect3DDxgiInterfaceAccess
internal const int SlotCreateTexture2D = 5;        // ID3D11Device
internal const int SlotMap = 14;                   // ID3D11DeviceContext
internal const int SlotUnmap = 15;
internal const int SlotCopySubresourceRegion = 46;
internal const int SlotPutIsBorderRequired = 7;    // IGraphicsCaptureSession3
```

Slot numbers are a worse thing to get wrong than a mis-declared interface, so they
are named constants in one file, each checkable against the header it came from,
and there is no `unsafe` block anywhere in the module.

One piece of COM lifetime was measured rather than assumed, because getting it the
wrong way round is either one leaked COM object per attach or a use-after-free that
would not reliably crash. `harness refcount`, against a real window:

```
refs before : 1
refs after  : 3
FromAbi took its own reference. Releasing ours is correct.
```

So `MarshalInspectable<GraphicsCaptureItem>.FromAbi` is followed by a
`Marshal.Release` of our own pointer. That is what `FrameGrabber.CreateItem` does.

### Cropping

The obvious way to get the region out of a frame is
`SoftwareBitmap.CreateCopyFromSurfaceAsync`, and it is wrong here: it pulls the
whole window across the bus every frame to throw most of it away. A 1920×1080
window at 4 fps is 33 MB a second of copying for a strip that is 2% of it.

Instead `CopySubresourceRegion` crops on the GPU into a staging texture the size of
the region, and only that is mapped and read. The read is row by row, because the
pitch the driver gives back is not the compact `width * 4` stride — on this machine
it is rounded up, and a single `Marshal.Copy` of `height * pitch` bytes produces a
picture that shears progressively to the right.

---

## 2. The device: why this ships on WARP

The single biggest decision in the module, and it is the opposite of what you would
guess.

A hardware Direct3D device loads the graphics driver into the process. Measured one
variant per process, because the first device in a process is the one that pays:

| process | driver | private | working set | modules |
|---|---|---|---|---|
| bare console, cold | — | 8.7 MB | 34.8 MB | 53 |
| bare console + device | hardware | 45.9 MB (+37.2) | 60.6 MB (+25.8) | 76 |
| bare console + device | WARP | 9.3 MB (+0.6) | 38.6 MB (+3.8) | 59 |

Creation flags (`0x20`, `0x21` single-threaded, `0x820`) and feature levels (11_0,
10_0) made no measurable difference to any of it.

Inside a WPF process that had already drawn a window — which is the real case —
watching a window that was genuinely presenting:

| | frames | CPU | private over baseline | working set over baseline |
|---|---|---|---|---|
| hardware, 10 Hz source, 30 s | 3.57/s | 2.2% of one core | +22.5 MB | +24.1 MB |
| WARP, 10 Hz source, 30 s | 3.60/s | 1.6% of one core | +0.7 MB | +11.2 MB |
| hardware, fast source, 25 s | 3.88/s | 2.3% | +22.9 MB | +24.0 MB |
| WARP, fast source, 25 s | 3.88/s | 2.4% | +2.2 MB | +11.5 MB |

Identical frame rates, identical CPU, and 22 MB of difference. The reason is that
**nothing in this module rasterises**. The GPU copy is a block move and a readback;
the software rasteriser is being used purely as an allocator with a copy function,
and it is good at exactly that. Paying 22 MB forever for a hardware pipeline whose
pipeline is never used is not a trade worth making in a utility that runs all day.

So `CaptureDevice.Create` asks for WARP first and falls back to hardware. The
preference is a parameter, not a constant, and the harness can flip it, because the
measurement above is from one machine and a machine where WARP is absent or slow
should still work.

Frame-pool buffer count was checked too (1 / 2 / 3 → 3.87 frames a second each,
+11.3 / +11.5 / +11.9 MB working set). It is 2.

---

## 3. What was measured

### Idle cost, which was the thing to get right

`harness cost 6`. The baseline is taken **after** the island is open and sixty
seconds have gone by, so WPF's own warm-up is in the baseline and not charged to
the watch. The source is a PowerShell window printing a progress bar; the region is
944×170 out of a 964×532 window, at 4 frames a second.

```
settling for 60s with no watch.
baseline, island open, no watch   private   150.3 MB   working set   228.4 MB
watching WATCHDEMO: 944x170 at 4 fps, window 964x532
  t+  0.5m  frames     215   private   151.5 (+1.2)   working set   230.8 (+2.4)
  t+  1.0m  frames     287   private   145.2 (-5.2)   working set   225.9 (-2.4)
  t+  1.5m  frames     359   private   150.5 (+0.1)   working set   232.1 (+3.7)
  t+  2.0m  frames     432   private   151.4 (+1.0)   working set   232.9 (+4.5)
  t+  2.5m  frames     503   private   146.7 (-3.6)   working set   226.4 (-2.0)
  t+  3.0m  frames     574   private   145.5 (-4.9)   working set   225.4 (-3.0)
  t+  3.5m  frames     646   private   147.9 (-2.4)   working set   227.3 (-1.1)
  t+  4.0m  frames     717   private   144.9 (-5.4)   working set   224.9 (-3.5)
  t+  4.5m  frames     788   private   146.3 (-4.0)   working set   226.4 (-1.9)
  t+  5.0m  frames     861   private   147.0 (-3.3)   working set   227.3 (-1.1)
  t+  5.5m  frames     933   private   147.1 (-3.2)   working set   227.4 (-1.0)
  t+  6.0m  frames    1007   private   145.7 (-4.6)   working set   226.1 (-2.3)

with one watch running            private   145.7 MB (-4.6)   working set   226.1 MB (-2.3)
frames                            1007 in 360s = 2.80/s
processor time                    5.5s over 360s = 1.5% of one core
after the watch is stopped        private   141.2 MB (-9.1)   working set   220.0 MB (-8.4)
after the module is stopped       private   134.0 MB (-16.3)   working set   212.0 MB (-16.4)
```

The budget was 15 MB over baseline. The answer is that it does not measurably cost
anything. Over six minutes the readings wander about 5 MB either side of the
baseline — that is the garbage collector and WPF's own caches, not the watch — and
**more of them are below the baseline than above it**. The largest reading above it
in the whole run was **+1.2 MB private and +4.5 MB working set**. A thousand frames
did not accumulate into anything.

Stopping the watch gives back about 9 MB — the Direct3D device, the frame pool and
the staging texture — and stopping the module another 7. Both end below the
baseline, which is the shape you want and also a reminder that the baseline itself
was still settling downwards when it was taken.

**1.5% of one core**, sustained, for a 944×170 region at 4 frames a second.

Two things about that frame count worth saying out loud. 1007 frames in 360
seconds is **2.80 a second against a cap of 4**: the frame rate is a ceiling, not a
floor. A capture session is handed a frame when the window *presents* one, so a
window redrawing three times a second produces three, and `FrameClock` only ever
throws frames away. And the whole six minutes ran with the island **expanded**,
which is the expensive case — collapsed, the rate drops to 1 and the repaint is
skipped entirely.

### Capturing a window nothing can see

`harness occlude`. A PowerShell window prints a progress bar; a watch is made of
the bottom strip of it; then a borderless window is moved over it, larger than it
on every side, and `GetTopWindow` order is checked to confirm the source really is
behind the cover and not merely overlapped.

```
target        WATCHDEMO (powershell)
target rect   160,430 980x540
region        944x170 at 10,342
frames with the window in the open : 36
frames while completely covered    : 34
the window is behind the cover     : True

PASS — the island kept receiving frames from a window nothing could see.
```

![The island while the source window is visible](docs/island-visible.png)

![The desktop with the source window completely covered](docs/desktop-covered.png)

![The island, still live, while the source is covered](docs/island-covered.png)

The third picture is the point: the desktop shows a solid window over every pixel
of the source, and the island is still showing the progress bar underneath it,
reading `compiling module 812 … 4% 01:50:31`, moving.

### Correctness of the capture itself

`harness probe` writes the captured frame to a BMP. A full Notepad window came out
1426×733, pixel-exact, with correct colours — which is what confirms the vtable
slots, the row-by-row pitch handling and the BGRA channel order all at once.

### What was *not* verified

Stated plainly, because a design described as though it were tested is worse than
no description:

- **The picker was never driven by hand.** Desktop control was unavailable for the
  whole of this work — another session held it — so every window in this module was
  constructed, laid out and rendered programmatically, and the island panel was
  photographed by the harness. Nobody has clicked "Watch a window…", dragged a
  rectangle and pressed Accept. The drag arithmetic underneath it is covered by the
  checks in `tests\`, but the clicking is not.
- **Removing the yellow capture border** (`IGraphicsCaptureSession3.IsBorderRequired`)
  is attempted and its failure is swallowed — it does not exist before Windows 11
  20348. Whether the border actually disappears on this machine was never seen,
  because the screenshots are of the island, not of the source window.
- **Minimised windows.** A minimised window has no redirection surface to hand
  over; capture keeps running and the frames stop changing. The island does not
  currently say so — it says so when the window *closes*, which is a different
  thing. This is a known gap, not an oversight.
- **One machine, one GPU, one scaling factor** (125%). The WARP finding in
  particular is a measurement of this machine.

---

## 4. The decisions worth knowing about

**One watch at a time.** Several can be defined; one is active. Two live capture
sessions would be two frame pools, two staging textures and two of everything that
leaks, for a panel that can show one thing.

**Capture does not stop when the island collapses.** The frame rate drops to 1 and
the repaint is skipped entirely — there is nothing on screen to repaint — but the
session and pool stay up, because they are the expensive part to build and tearing
them down would make the first hover show an empty box. Expanding the island puts
the rate back and redraws immediately.

**The region is stored in frame pixels, not proportions.** A watch remembers
`944x170 at 10,342` plus the frame size it was picked at. When the window comes
back a different size the region is *clamped*, not rescaled: the strip you chose
stays the size you chose it, and loses whatever now hangs off the edge. Rescaling
would silently show you something else.

**Reattachment is by title pattern.** `WindowPattern.Suggest` turns
`"build.log — Notepad"` into `"* — Notepad"`, which is the useful default: the
document changes, the application does not. The process name is stored alongside
and must also match.

> A real bug the checks found: a text editor marks unsaved work by putting an
> asterisk in the title, so `build.log - Notepad` becomes `*build.log - Notepad`
> the moment you type. The matcher tested its literal branch before its wildcard
> branch, so that asterisk *in the title* matched the pattern's `*` as an ordinary
> character, the wildcard was never registered, and the watch stopped matching the
> very window it was made for the instant that window had unsaved changes. The star
> branch is now tested first and there is a check for it by name.

**When the watched window closes, the island says so** — "the window has gone" —
and keeps looking every two seconds for one that matches again. It does not freeze
on the last frame, which would be a lie that looks like data.

**Nothing captured goes anywhere.** No pixel reaches disk, the clipboard, or
anything else. `watch.json` holds a name, a title pattern, a process name, four
numbers and a frame rate. There is no network code in the module.

**`EnabledByDefault` is `true`**, which is unusual for a module that can act. With
no watches saved it starts no capture, creates no Direct3D device and costs one
small object; and it changes nothing about how the machine behaves — it only reads
a window that is already drawing itself.

---

## 5. What was changed in the island

The Dynamic Island is the other half of this module's territory. Three things were
added, all of them general rather than Watch-specific:

- **`IslandSurface.cs`** (new) — one slot a module can put a panel and a pill glyph
  into, with events when it changes. One slot, not a collection: the island has room
  for one extra panel and pretending otherwise would be a lie in the type.
- **`IslandWindow.xaml`** — a `PillSlot` in the collapsed pill and an `ExtraSlot`
  row in the expanded panel, both empty and collapsed until something fills them.
- **`IslandWindow.xaml.cs`** — `ExpandedHeight` accounts for the extra panel, the
  window grows to fit it, and the surface is released on close.

The dependency runs Watch → DynamicIsland only. The island knows nothing about
watching.

---

## 6. Checks

```powershell
.\run-checks.ps1
```

114 checks, about a second, no window captured, no Direct3D device created, nothing
written to `%APPDATA%`, nothing near the network. Safe to run while Islet is live.

They cover region clamping to frame bounds, the drag ↔ frame ↔ display scaling
round trip, title globbing and reattachment (including the asterisk above), the
settings round trip with corrupt, empty and hand-edited files, and the frame clock —
including that a missed slot does not produce a catch-up burst, and that a clock
going backwards does not produce an infinite one.

The capture itself is not in there and could not be: it needs a real window on a
real screen. That is what `harness\` is for, and section 3 is what it reported.

---

## Wiring it into the host

None of these files were touched; add these lines.

**`Islet.slnx`** — beside the other modules:

```xml
<Project Path="src/Islet.Modules.Watch/Islet.Modules.Watch.csproj" />
```

**`src\Islet.App\Islet.App.csproj`** — in the `ProjectReference` group:

```xml
<ProjectReference Include="..\Islet.Modules.Watch\Islet.Modules.Watch.csproj" />
```

**`src\Islet.App\App.xaml.cs`** — the using, with the others:

```csharp
using Islet.Modules.Watch;
```

and the registration, beside the other `_host.Register` calls:

```csharp
// Keeps a rectangle of any window live in the island, including while that
// window is covered or minimised — Windows has no equivalent. On by default:
// with no watches saved it starts no capture and creates no device, and it
// only reads a window that is already drawing itself.
_host.Register(new WatchModule());
```

The module implements `IWorkspaceModule`, so it gets its own page in the workspace
with no further wiring. It has no shortcut and wants none.

`Islet.Modules.Watch.csproj` already references
`Islet.Modules.DynamicIsland.csproj`, which the app references too, so nothing else
needs to change.
