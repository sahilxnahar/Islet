# Screenshots, screen recording and screen text

Off until somebody switches it on. Then it holds eleven names on the Shortcuts page and nothing
else: no window, no timer, no thread. If a recordings folder has been chosen, it is looked in
once, for a recording that was cut short.

| | |
|---|---|
| **Screenshot** | Of an area, a window, or a screen. The screen freezes and dims, and the size shows while you drag. Arrow keys move the area, Shift with them resizes it, Ctrl makes it ten pixels at a time, Escape leaves. |
| **Then** | Copy it, save it as PNG or JPEG in a folder you choose, or first draw arrows, lines, boxes, text and numbered steps, or hide a part. |
| **Delay** | 3, 5 or 10 seconds, so that a menu can be opened first. |
| **Recording** | An area, a window or a whole screen, to MP4, with the computer's sound and the microphone if asked for. |
| **Then** | Cut off the ends, or save up to 30 seconds as a GIF. |
| **Copy text** | Windows reads the area on this computer. The text is copied, and shown for correction. |
| **Colour picker** | A magnifier follows the pointer. A click copies HEX, RGB or HSL. The last eight are kept. |
| **QR code** | The whole text or address is shown and copied. It is never opened. |

---

## Hiding is not blurring

Text that was blurred or turned into blocks can sometimes be worked out again. Hide fills the
pixels with black in the picture itself, before anything is drawn, copied or saved. The file
gets no thumbnail and no layers.

The check for it makes two pictures that differ only in what is hidden, saves both, and
compares the files byte for byte. They are the same, as PNG and as JPEG, with the hidden part
alone, drawn over, and laid over a drawing. The same two pictures with nothing hidden differ,
so the check is able to fail.

## How the screen is copied

A screenshot is made with `BitBlt`, not `Windows.Graphics.Capture` as in Watch and the recorder. Watch follows one window that may
be covered. This wants every screen once, at one instant, and the older way needs neither WinRT
nor Direct3D and draws no border.

- **Whole pixels only.** Everything is kept in desktop pixels, which are negative on a screen
  left of or above the main one. Each screen has an overlay window of its own, because WPF gives
  a window one scaling. `OverlayMap` is the only place that converts.
- **A window is cut out of the frozen screen.** If something covers it, that is in the picture.
- **Protected windows come out black.** Films, banking and password programs can ask Windows not
  to let their contents be copied. Islet warns when it can tell, and does not work around it. A
  window can ask to be black or to be left out; with `BitBlt` on build 26300 both came out black.
  Protected video inside an ordinary window cannot be known in advance.
- On an HDR or wide-gamut screen the colours are the ones Windows gives, which may not be the
  ones seen.

## Text

Recognition is `Windows.Media.Ocr`, which works offline. The languages are the ones Windows has
installed, and the settings page says how to add one.

**Hindi: not available.** On the laptop this was written on, only British and American English
are installed, and `OcrEngine.IsLanguageSupported` is false for `hi`, `hi-IN`, `mr-IN`, `sa-IN`
and `ne-NP`. A [full list of Windows' recognition packs](https://github.com/microsoft/PowerToys/issues/33242)
from June 2024 has 35, none of them for Hindi or another language in that script.

**Joining lines.** A line is joined to the next if the first word of the next would not have
fitted on it. Lists, bullets, new paragraphs and columns keep their breaks. This is a guess, and
separate sentences that happen to fill their lines are joined. "Keep the line breaks" turns it off.

**The picture is enlarged three times first.** Letters wrong, per cent, in five made-up lines
(`harness ocr`):

| | as it is | x2 | **x3** | x4 |
|---|---|---|---|---|
| Segoe UI, 10 px | 52.9 | 3.2 | **2.9** | 4.6 |
| Segoe UI, 12 px | 1.1 | 2.1 | **2.5** | 1.4 |
| Segoe UI, 15 px | 1.4 | 0.7 | **0.4** | 0.4 |
| Consolas, 10 px | 73.6 | 6.1 | **2.5** | 1.8 |
| Consolas, 12 px | 5.4 | 1.1 | **0.7** | 0.4 |
| Georgia, 10 px | 53.6 | 11.8 | **2.1** | 2.1 |

A whole 1920 x 1080 page took 0.4 s.

## QR codes

Windows has no reader for a still picture, so there is one here, in `Qr/`, instead of a package.
It was compared with ZXing's encoder: 480 codes, covering all 40 sizes, all four levels of
correction and three kinds of content, were all read from their modules. Drawn as pictures, in
three pairs of colours and eight angles, all were read at 2.5 pixels to a module and above. At 2
pixels, 15 of 27 were missed when turned by 7 degrees. Leaning by 10 degrees, 5 of 6 were missed.
Photographs were not tried. The checks keep five of ZXing's codes.

## Recording the screen

`Windows.Graphics.Capture` hands over the picture, and Media Foundation's sink writer makes H.264
and AAC of it. Both work here without a package and without an administrator. Nothing was bundled.
The encoder on the graphics card is tried first, and Windows' own in software if that is refused.

**It is always plain that it is recording.** A bar shows the time, Pause and Stop, and which sound
is being recorded. A line is drawn round an area, just outside it. Windows' own border is left
alone. The bar, the line and the countdown are kept out of the picture by
`WDA_EXCLUDEFROMCAPTURE`. With this way of capturing, what is behind them is recorded, not a
black hole. Windows 10 before version 2004 does not have that, and there the bar is in the picture.

It is stopped from the bar, the palette, "Stop recording", or the shortcut that began it. No
shortcut is set.

### What it costs

1920 x 1080, 13 seconds each, everything in it moving, drawn by another process
(`harness cost 12`), on an i5-13420H with an RTX 2050:

| | Processor, of one core | Private memory | Missed | Size |
|---|---|---|---|---|
| Before | 0 % | 82 MB | | |
| 30 a second | **10.5 %** | 213 MB | 1 of 390 | 6.5 Mbit/s |
| 60 a second | 16 % | 206 MB | 0 of 780 | 9.8 Mbit/s |
| 30 a second, encoder in software | 73 % | 245 MB | 0 of 390 | 6.4 Mbit/s |

Afterwards 158 MB stay with the graphics card's encoder, and 99 MB without it. Opening that
encoder took from 1.2 to 6.4 seconds. The bar says "Getting ready" until it is, and nothing
is recorded before.

### Picture and sound in step

Everything is stamped by one clock, the performance counter, and sound is put where its stamp says,
stretched by a hair if the device's clock is wrong. Nothing playing is recorded as silence.

Ten minutes, with a clock drawn in the picture and a faint tone every two seconds whose exact time of
playing Windows gives (`harness sound 600`):

| | At the beginning | At the end | Drift |
|---|---|---|---|
| Tones really played, 300 of 300 found | -36.8 ms | -36.2 ms | **0.6 ms** |
| A made-up microphone whose clock is 0.03 % fast, which would be 180 ms out | -49.9 ms | -49.9 ms | **0.0 ms** |
| The drawn clock against the film's | | | 6.3 ms, and 1.3 ms in another run |

18,006 pictures, 4 missed. Memory went from 326 to 349 MB, the test window and the tones included.

The steady 37 to 50 ms is the sound ahead of the clock in the picture. Most of it is the time from when the
test window reads its clock to when Windows shows it: the recorder's own pictures were 8 ms old.

### When it stops by itself

| | |
|---|---|
| The disk has less than 500 MB left | Stopped, saved, and said. It does not begin with less than 1 GB. |
| The window closes | The same. A minimised window goes on, with its last picture. |
| The screen locks, or somebody signs out | The same |
| The laptop sleeps | The same, within the two seconds that Windows gives |
| Islet closes, or the module is switched off | Saved. Closing it took 0.2 s |
| **Islet is killed, or the power goes** | See below |

While it is recorded the file is called `….mp4.unfinished`, and is written in pieces that can each
be played. When Islet next starts it is given the name `… (interrupted).mp4`, and a notice says so.
Killed at 1.2, 5.4 and 9.8 seconds, it had lost between 0.1 and 0.4. Power going was not tried:
Windows may not have put the last seconds on the disk.

At the end it is copied, without encoding it again, into an ordinary MP4, because Windows says the
wrong length for one in pieces. That needs room for a second copy for a moment. Without the room,
or without the time, as when the laptop goes to sleep, the one in pieces is kept. It plays.

### Trim and GIF

**Trim** encodes the pictures again and copies the sound. Without encoding, a film can only be cut
at every sixtieth picture. The first picture is the one that was asked for, and the pictures are
counted afterwards. Three seconds at 1920 x 1080 took 1.4 s.

**GIF** has an encoder of its own, `GifWriter`. Windows' writes the pictures but not how long each is
shown. 12.5 pictures a second, 255 colours to each, and only what changed. Three seconds, 720 wide,
took 0.8 s and 1.2 MB. A GIF is large for what it is, so 30 seconds is the most.

### Found on the way

- **Short films come out in the wrong colours.** Up to 576 lines high, Windows converts with the
  rule for old television, whatever it is told, and says the other one in the file. `Nv12` does it
  for those, and for the encoder in software.
- **An MP4 in pieces says that the first picture of each piece can be jumped to**, and it is not so.
  Windows' own `MediaTranscoder` failed on it or kept 2 pictures of 97. `FilmCopy` looks at each
  picture and puts the marks right.
- **`Finalize` returns before the file is closed.** Two of about 180 test recordings lost their last half second in
  the copy. It now waits for the file, and a copy with fewer pictures than were recorded is
  thrown away. `harness endings` has another thread hold the files, and nothing is lost.
- `GraphicsCaptureItem.Closed` never comes to a thread without a message loop, so the window is asked
  after five times a second.
- .NET has one wrapper for `MMDeviceEnumerator` in the whole process, and Core has cast it already.
  `SoundSource` goes by pointer.

### Left out

- **Drawing on the screen, a webcam, zooming, and editing** beyond the two ends.
- **HDR.** It is recorded as an ordinary picture.
- **More than one screen at once.** An area across two is on the one that has most of it.

## Memory

Private memory, 1920 x 1080, in a process with one other window (`harness memory`):

| | MB |
|---|---|
| Before | 101 |
| Module switched on | 101 |
| Taking a screenshot | 176 to 200 |
| After it | 162 to 184 |
| Reading a whole screen of text, afterwards | 156 to 188 |
| Sixteen seconds after the last | 151 |

It does not go back to where it began: WPF keeps what it loaded for a large window, and WinRT
stays once it is in. It does not grow either. Twenty screenshots in a row stayed between 166 and
178 MB, and none of their windows was still held.

WinRT is loaded when text is first read and not before, the settings page included: that lists
languages by the folders in `C:\Windows\OCR`. Ten idle seconds used 0 ms of processor time.

`Tidy` asks the runtime to collect once a capture is over. An idle application never collects by
itself, and three readings left 486 MB behind without it.

## Shortcuts

**None is set.** `Print Screen`, `Win+Shift+S`, `Win+Shift+C` and `Win+Shift+T` belong to
Windows, ShareX and PowerToys. Each tool can be given one on the Shortcuts page, and all of them
are in the command palette.

After a delay another program is in front, and Windows does not let Islet take the keyboard from
it. The mouse works regardless, and Escape is borrowed until the first click.

## Left out: a screenshot that scrolls

It could not be made dependable, for reasons that come from how it works and were not measured:

- **Something has to scroll the other program.** That means sending it wheel or key messages,
  which this must not do, or UI Automation, which only some programs offer for the part in
  question, and which makes browsers build an accessibility tree for as long as they run.
- **The pieces have to be matched.** Tables with repeated rows match in several places. Headers
  that stay put, animation, and pages that load as they scroll all break the join.

When it goes wrong the picture has a row missing or twice, and looks perfectly all right.

---

## Checks

`.\run-checks.ps1` runs 243 headless checks. They draw what they look at. They do not copy the
screen, show a window or use the clipboard, and their settings go in a throwaway folder. Without
an English recogniser the ones that read text are skipped, and say so.

They include made-up arrangements of screens: left of, above and below the main one, at seven
scalings, with every pixel of a picture across three screens compared.

`harness\` is the live half, run by hand:

| | |
|---|---|
| `live` | Its own windows on the real screen: copied pixel for pixel, protected ones, the overlay's place and sharpness at 125 % |
| `memory`, `repeat`, `ocr` | The figures above |
| `endings` | The bar, the line and the overlay, pausing, a window that changes size, and every way that a recording ends, being killed among them |
| `cost [SECONDS]` | Processor, memory and missed pictures, and the pointer in the film or not |
| `sound [SECONDS]` | Faint tones, and how far they are from the picture. It does nothing if something is playing |
| `film [SECONDS] [FPS] [software] [size=WxH] [after]` | A clock in the picture, read back out of the film. `after` trims it and makes a GIF |
| `many FILMS`, `copies FILMS COPIES` | Every picture of many recordings counted |
| `looks FOLDER ..\Islet.App` | Every window as a picture, light and dark |

They record small windows of their own, in the corner of the screen or almost off it, and delete
the films.

**Not tested, of recording:** the real microphone, which was somebody's: only a made-up device in its
place; really locking the screen, sleeping, signing out or filling the disk, for which the
handlers were called directly; a whole screen, for that would be somebody's screen, though an area is
cut out of the same picture; a computer whose only encoder is in software; AMD graphics;
taller than 1080 lines; longer than ten minutes; a sound device unplugged in the middle.

**Not tested, of the rest:** a second real screen, with only one here; a capture begun by a real key press, the
palette or the countdown; Escape after a delay; saving through the real folder dialog; the real
clipboard; a screen reader; high contrast; HDR; text in anything but English, so joining lines
read from the right is checked only on made-up positions.

Drawing needs a mouse. Choosing an area, a window or a colour, and everything on the bar, work
from the keyboard.

## Wiring it in

`Islet.slnx`

```xml
<Project Path="src/Islet.Modules.Capture/Islet.Modules.Capture.csproj" />
```

`src/Islet.App/Islet.App.csproj`

```xml
<ProjectReference Include="..\Islet.Modules.Capture\Islet.Modules.Capture.csproj" />
```

`src/Islet.App/App.xaml.cs`

```csharp
using Islet.Modules.Capture;

// Screenshots, text and colours from the screen. Off until asked for: ShareX and
// PowerToys do the same, and somebody may have them already.
_host.Register(new CaptureModule());
```

`src/Islet.Core/DataFiles.cs`, in `InBackup`. The backup checks fail without it.

```csharp
Keep("capture.json", "Screenshots and screen recording") with
{
    // Colours picked from this computer's screen: a record, not a choice.
    StaysHere = ["RecentColours"],
    Paths = ["Folder", "RecordingFolder"],
},
```
