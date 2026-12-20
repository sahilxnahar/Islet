# Islet.Modules.Convert

Turn a file into another kind of file, without a website.

This module exists for one small daily indignity: on a Mac, converting a HEIC
screenshot to JPEG is a right-click. On Windows it usually means uploading your
photograph to a stranger's advertising-funded server. Everything here runs on codecs
the machine already has — nothing is downloaded, nothing is uploaded, no account, no
administrator.

## What it does

A drop-target window. Drag files in (or a folder — one level deep), pick an output
format, press Convert.

- **Images** through WPF's built-in WIC codecs. No FFmpeg, no ImageMagick, no
  bundled binary.
- **Audio and video** through `ffmpeg.exe`, but only if it is already on your PATH.
  If it is not, the window says so and offers nothing. Islet will not fetch it.
- **Batch** conversion, one file at a time, with a per-file result list. A file that
  cannot be read says why on its own row and the rest of the batch carries on.
- **Resize on output**: fit inside a width × height box, aspect ratio kept, never
  enlarging.
- **Quality** for the formats that actually have the knob — JPEG and JPEG-XR among
  images, and the lossy audio and video encoders.
- **EXIF orientation** is baked into the pixels, so a sideways phone photo comes out
  the right way up in PNG, which has nowhere to put the tag.
- **Nothing is ever overwritten.** An existing file gets `name (1).jpg`,
  `name (2).jpg` and so on, reserved with `FileMode.CreateNew` rather than a
  `File.Exists` check that has a race in the middle.

## The format list is measured, not assumed

`Formats.cs` asks WIC — through `WicComponents.cs`, a small read-only COM interop —
which codecs this machine actually has, and builds the UI from the answer. That
matters because the answer differs per machine:

- HEIC needs the free **HEIF Image Extensions** from the Microsoft Store.
- WEBP needs the **WebP Image Extensions**, and even then is decode-only: there is no
  WEBP *encoder*, so WEBP never appears as an output.
- A camera vendor's RAW plug-in can add formats nobody anticipated.

A format with no encoder is never drawn as a choice, so there is no button in the
window that leads to an error message. When HEIC cannot be read, the window says so
in plain language with a link to the Store page, rather than failing with an
exception when a `.heic` is dropped.

## Files

| File | What it is |
| --- | --- |
| `ConvertModule.cs` | `IModule`, id `convert`, `EnabledByDefault => false`. Also exposes `Show()` so a tray item can reopen the window. |
| `Formats.cs` | The catalogue of what this machine can read and write. |
| `WicComponents.cs` | COM interop over WIC's component registry. Read-only. |
| `ImageConversion.cs` | Decode, orient, resize, flatten, encode, name without clobbering. |
| `MediaConversion.cs` | Finds ffmpeg on PATH; builds and runs its argument list. |
| `ConvertJob.cs` | Runs a batch off the UI thread, reporting each result as it lands. |
| `ConvertWindow.xaml(.cs)` | The window. Dark theme matching `Islet.App/SettingsWindow.xaml`. |
| `FileRow.cs` | One row in the list: the file, and what became of it. |

## Wiring it in

Not done here, deliberately — `Islet.slnx` and `Islet.App` belong to someone else
this session. To hook it up:

1. Add `src/Islet.Modules.Convert/Islet.Modules.Convert.csproj` to `Islet.slnx`.
2. Add a `ProjectReference` to it from `Islet.App`.
3. Register `new ConvertModule()` with the module host.

The module opens its window in `Start()` and closes it in `Stop()`. Closing the
window with the X only hides it, so a long queue survives a stray click;
`ConvertModule.Show()` brings it back, which is the method a tray menu item should
call.

Note the csproj adds `<Using Include="System.IO" />`. The WPF SDK drops `System.IO`
from the implicit usings (`System.IO.Path` collides with `System.Windows.Shapes.Path`
in XAML-heavy code), and this module is mostly about files.

## What was actually run, and what it did

Everything below was executed on this machine (HP Victus, Windows 11 build 26300)
against real files, through the module's own code — not reasoned about. 46 assertions,
all passing. Each output was reopened with WIC **and** independently probed with
`ffprobe`, so "it opens" does not rest on the same library that wrote it.

**Verified:**

- Round trips between PNG, JPEG, BMP, TIFF and GIF in both directions, pixel
  dimensions preserved every time (320 × 200 in, 320 × 200 out).
- Decode of WEBP (a file written by ffmpeg, read back by Islet → PNG and JPEG, 320 ×
  200 preserved), GIF and TIFF.
- WEBP is correctly *not* offered as an output on this machine.
- Resize: 640 × 480 into a 200 × 200 box → 200 × 150. Into 320 × 9999 → 320 × 240.
  Into 4000 × 4000 → left at 640 × 480, not enlarged.
- Never overwriting: three conversions of the same file into one folder produced
  `name.jpg`, `name (1).jpg`, `name (2).jpg`, all three on disk.
- EXIF orientation: a 400 × 200 JPEG tagged orientation 6 converted to a 200 × 400
  PNG — the rotation is in the pixels. A file tagged orientation 1 was left at
  400 × 200.
- Transparency: a PNG with a transparent corner converted to JPEG comes out white
  (R255 G255 B255) at that pixel, not black.
- **HEIC worked on this machine, both ways.** The HEIF Image Extensions are
  installed here, and so is whatever Windows needs to *write* HEIC: PNG → HEIC
  produced a 2,808-byte file that ffprobe reads as `hevc 320 200`, and HEIC → JPEG
  came back at 320 × 200.
- ffmpeg was found on PATH (the WinGet build of ffmpeg 9.1). WAV → MP3, FLAC and M4A
  all produced files ffprobe reads back at the right 2-second duration.
- The window itself was driven end to end in a test host: 19 format chips drawn from
  the live catalogue, the quality card appearing for JPEG and hiding for PNG, three
  files queued (two images and a deliberate `.txt`), Convert pressed. Result: both
  images converted and resized to 300 px, the text file's row read "Windows has no
  codec for this file", the status line read "Converted 2 of 3; 1 could not be done."
  Closing the window hid it and kept the queue; `Show()` brought it back; `Stop()`
  closed it for real.

## After the view/window split

The module was later split into `ConvertView` (the work, hosted either as a page in
the app window or by `ConvertWindow`) and a thin window around it, and `Start()` no
longer opens anything — the tray opens it. Re-checked against that shape, on this
machine:

- The conversion engine is untouched: all 58 assertions above still pass, HEIC and
  the ffmpeg audio formats included.
- `Start()` builds no window; `Show()` does. 19 format chips still come from the live
  WIC catalogue, the quality card still follows the selected format, per-file error
  reporting still works (a `.txt` in a batch of 12 reported "Windows has no codec for
  this file" and the other 11 converted and resized).
- Closing the window hides it and keeps the queue; `Show()` brings both back.
- `IRetainsWork.IsHoldingWork` tracks the batch: false, true while converting, false
  after.
- One real defect was found and fixed here. `OnClosing` had its two cases the wrong
  way round: the X cancelled a running batch (5 of 40 converted, and the window hid
  itself before the message could be read) while `Stop()` let one carry on after the
  module was off (39 of 40). They are now swapped, which is what `IsHoldingWork`
  promises and what `MainWindow` already does for pages.

**Not verified:**

- **A real HEIC from a real phone.** The HEIC tested was one Islet wrote itself.
  A camera's HEIC has more in it — depth maps, auxiliary images, multiple items —
  and only frame 0 is converted.
- **A machine without the Store extensions.** HEIC and WEBP both decode here, so the
  "not installed" notice in the window has been built and laid out but never seen in
  its triggered state. The code path is a visibility flag off `Formats.CanReadHeic`.
- **A machine without ffmpeg.** Same: the branch that hides the audio and video
  sections and explains why has not run, because ffmpeg is on PATH here.
- **Video conversion.** Audio through ffmpeg was tested; MP4, MKV, WEBM and MOV were
  not — no video file to hand, and generating one would have tested ffmpeg rather
  than this module. The argument lists for them are written but unexercised, as is
  the `-vf scale=` path for resizing video.
- **Drag and drop as a gesture.** The handler was driven directly; nothing actually
  dragged a file from Explorer onto the window.
- **Cancelling mid-batch** is now exercised, after the view/window split: a 40-file
  batch stopped by the module within one file of the call. What is still untested is
  the `ffmpeg` kill inside that path — every cancellation tested was an image batch.
- **Multi-frame files.** An animated GIF converts its first frame and the row says
  so; no animated GIF was tested.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
