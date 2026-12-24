# Quick preview

Select a file in File Explorer or on the desktop, press Space, and there it is. Space or Escape closes it,
the arrow keys go to the next one. Off by default, because it listens for a key everybody types.

> **If PowerToys Peek, QuickLook or Seer is running, it answers Space as well,** and two windows open.
> Islet cannot switch those off, and does not try. Its page says which of them it sees.

---

## What it shows

| | How | Limits |
| --- | --- | --- |
| Pictures | The decoders Windows has, turned the way the camera was held | HEIC, AVIF and WebP need the free extensions from the Microsoft Store. A moving picture shows its first moment |
| PDF | `Windows.Data.Pdf`, a page when it comes into view | A locked one says so |
| Text, code, web pages | As text, with colours | The first 2 MB. A web page is never drawn as one |
| Markdown | Headings, lists, tables, code | No pictures: `[picture: name]` stands where one would be |
| CSV | A table | The first columns and rows |
| Sound and film | Media Foundation, with a play button. Never starts by itself | What Windows has a codec for |
| Zip, and what is a zip inside | Names, sizes, dates | Nothing is unpacked |
| Folders | What is in it, and what it adds up to, counted while you look | Stops at half a million things, or after half a minute, and says "more than" |
| Anything else | Icon, kind, size, dates, version, where it came from | |

## Space is still Space

Islet **never takes the key away**. File Explorer gets every one, whatever happens here, and does nothing
with it on a selected file. So the worst a mistake can do is open a preview. It opens only when:

- the window in front is File Explorer or the desktop, and the keyboard is in its list of files itself;
- no box to type in has the keyboard, no menu is open and nothing is being dragged;
- no other key has been typed for two seconds. "my n" jumps to "my notes", and the space in it is part of
  the name. File Explorer forgets what was typed after one second; two is on the safe side;
- no Ctrl, Alt, Shift or Windows key is down, and the key is not being held.

Anything that cannot be told for certain counts as no. The hook exists only while the module is on, and
only looks: what is selected is asked afterwards, on another thread, because File Explorer may take its time.

## What it never does

- **Run anything from a file.** No scripts, no macros, no pictures from the internet, no preview handlers from
  other programs. Opening is a button, and what can run something or change a setting asks first.
- **Download.** A file that is only online shows its details and stays online.
- **Hold on to a file.** It is opened so that it can be renamed, moved or deleted meanwhile, also while it plays.
- **Wait.** Everything is read on another thread, and given up when the selection moves on. After a fifth
  of a second without an answer the window says it is reading.

## PDF, and why `PdfPainter.cs` exists

The usual way to draw a page, `RenderToStreamAsync`, makes a device on the graphics card and keeps it until
the process ends. With the Intel driver here, letting go of it at that moment never finishes: the process
stays, using a processor, and not even Task Manager can end it. Islet would have done that at every exit after
one PDF. So pages are drawn with a device of our own that uses only the processor and goes with the document.
The checks fail if anybody writes the usual way again.

## Measured

Windows 11 build 26300, on a laptop short of memory, drawing without the graphics card as Islet does. From being asked to being
drawn; the first of each kind also loads what Windows needs for it.

| | First | After that |
| --- | --- | --- |
| Text, code, Markdown | 140–250 ms | 60–190 ms |
| Picture | 75–190 ms | 60–210 ms |
| Photo of 24 megapixels | 300–380 ms | 210–350 ms |
| Table, zip | 270–490 ms | 180–360 ms |
| Folder | 130–200 ms | 80–250 ms |
| PDF | 330–900 ms | 80–390 ms |
| Sound, film | 110–1100 ms | 60–350 ms |

With real keys in File Explorer, from an arrow key to the next text file: 42–143 ms. The hook held a key up
for 2.3 ms at most, in 152 keys.

Switched on and doing nothing: 2 threads, 2 MB, 16 ms of processor time in twenty seconds, measuring included.

After closing, over what it was before the first file: about 10 MB after pictures and text, 10–20 MB after sound
or film, about 30 MB after a PDF. That is code Windows keeps loaded; it does not grow with more files.

## Checks

`run-checks.ps1` needs no Explorer and touches only a temporary folder. `harness` has the rest:

| | |
| --- | --- |
| `live` | Presses real keys in an Explorer window of its own, on a folder of its own. Leave the keyboard alone for a minute |
| `kinds [.pdf,.mp4]` | How long each kind takes, and the memory afterwards |
| `play` | Plays sound and film, silently |
| `idle` | What it costs to leave on |
| `pictures FOLDER` | Draws every kind and the page, dark and light |

**Not tested:** a HEIC picture (there was none to try, only that a missing decoder is said), a real OneDrive file
(the attributes were pretended), more than one monitor, an elevated Explorer, a touch screen.
