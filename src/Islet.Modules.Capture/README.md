# Screenshots and screen text

Off until somebody switches it on. Then it holds six names on the Shortcuts page and nothing
else: no window, no timer, no thread.

| | |
|---|---|
| **Screenshot** | Of an area, a window, or a screen. The screen freezes and dims, and the size shows while you drag. Arrow keys move the area, Shift with them resizes it, Ctrl makes it ten pixels at a time, Escape leaves. |
| **Then** | Copy it, save it as PNG or JPEG in a folder you choose, or first draw arrows, lines, boxes, text and numbered steps, or hide a part. |
| **Delay** | 3, 5 or 10 seconds, so that a menu can be opened first. |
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

With `BitBlt`, not `Windows.Graphics.Capture` as in Watch. Watch follows one window that may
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

Recording the screen is another module's.

---

## Checks

`.\run-checks.ps1` runs 184 headless checks. They draw what they look at. They do not copy the
screen, show a window or use the clipboard, and their settings go in a throwaway folder. Without
an English recogniser the ones that read text are skipped, and say so.

They include made-up arrangements of screens: left of, above and below the main one, at seven
scalings, with every pixel of a picture across three screens compared.

`harness\` is the live half, run by hand:

| | |
|---|---|
| `live` | Its own windows on the real screen: copied pixel for pixel, protected ones, the overlay's place and sharpness at 125 % |
| `memory`, `repeat`, `ocr` | The figures above |
| `looks FOLDER ..\Islet.App` | Every window as a picture, light and dark |

**Not tested:** a second real screen, with only one here; a capture begun by a real key press, the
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
Keep("capture.json", "Screenshots and screen text") with
{
    // Colours picked from this computer's screen: a record, not a choice.
    StaysHere = ["RecentColours"],
    Paths = ["Folder"],
},
```
