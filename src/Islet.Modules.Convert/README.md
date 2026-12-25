# Islet.Modules.Convert

Turn a file into another kind of file, or do the same small jobs to a whole folder of
pictures, without a website.

This module began with one small daily indignity: on a Mac, converting a HEIC screenshot to
JPEG is a right-click. On Windows it usually means uploading your photograph to a stranger's
advertising-funded server. Everything here runs on what the machine already has. Nothing is
downloaded, nothing is uploaded, no account, no administrator.

## What it does

Drop files or a folder in (one level deep), pick a format, press Convert. That is still all
somebody with one file has to see. Under "Also do this" there are five ticks, and each one
shows its settings only when it is ticked:

- **Change the size**: longest side, width, height, a box to fit inside, or a percentage. The
  shape is kept. Nothing is enlarged unless you ask.
- **Keep each file under a size**: 500 KB, say. The best quality that fits is searched for,
  picture by picture. If quality alone is not enough it uses fewer pixels, which can be turned
  off. A picture that cannot be made small enough is not saved, and its line says what the
  least was. A KB is 1000 bytes, the stricter of the two meanings.
- **Turn or crop**: quarter turns, and square, 4:3 or 16:9 from the middle. A tall picture
  gets the shape standing up.
- **Put a watermark on**: words or a picture, in nine places, with its size and how solid it
  is. Words get a soft edge in the opposite tone, so they can be read on snow and on night.
- **Take out private details**: shows what is stored in the pictures first (place, dates,
  camera, names, the hidden small copy, a phone's short film), and says on every line what was
  removed.

A card shows how one of the pictures will look, and Previous and Next go through the rest. Besides that:

- **Same as now** keeps each picture's own format. Ticking a step chooses it, unless you had
  already chosen a format.
- **One PDF** joins the pictures, one to a page, in the order of the list, with a page size and
  margins.
- **A PDF dropped in** becomes one picture for each page, at 96, 150 or 300 dots to the inch.
- **Names**: a pattern such as `[name] [number]` or `[date] [name]`, with the first few new
  names shown before anything is made.
- **Audio and video** through `ffmpeg.exe`, but only if it is already on your PATH. If it is
  not, the page says so and offers nothing. Islet will not fetch it.

It offers five commands to the palette (convert, make smaller, join into a PDF, take out private
details, watermark). They open the page with the right thing ticked. None has a shortcut.

## Promises

- **The originals are never changed or overwritten.** A new file is written under a passing
  name, `~islet-….tmp`, and gets its real one when it is whole. If that name is taken it gets
  `(1)`, `(2)` and so on, by a move that refuses to replace, not by looking first.
- **Stop leaves nothing half done.** What was finished stays, what was not is gone. Only
  killing Islet in the middle of a write can leave a `~islet-….tmp`.
- **One bad picture does not stop the others.** Its line says why, and the last line counts.
- **One picture at a time**, so a long batch takes no more memory than a short one.

## The order, and why it cannot be changed

Upright, turned, cropped, resized, watermarked, saved.

Each picture is opened once and saved once, whatever is ticked, because every time a JPEG is
saved it loses a little. The turn comes first so that "square" and "bottom right" mean what you
see. The crop comes before the size so that "1920 wide" is the width you get. The watermark
comes after the size so that it is sharp and equally large on every picture. Trying several
qualities to fit under a size happens in memory, from the same dots, and only the winner is
written.

When nothing about the dots has to change, they are not touched: with "Same as now", a picture
that is small enough already is copied, and private details are cut out of the file around the
picture, byte for byte the same picture as before.

## What is removed, and what stays

For JPEG, PNG, WebP, GIF and TIFF the module reads the file itself, because Windows only tells
of the notes it knows. Exif, XMP, IPTC, comments, the small copy, and whatever is hung on behind
the picture go. The colour profile stays, or the colours would change. The camera's rotation
stays, as a note that says nothing else. After that the new file is read again, and if any
private detail is still in it, it is not kept, and the line says what it was. Any other kind,
such as HEIC, is written afresh without its notes.

It cannot take out what can be seen in the picture, or what is written in the name of the file.
The page says so.

Without this tick the notes are carried along from JPEG to JPEG and from TIFF to TIFF, put right
for the new size and rotation, with the old small copy taken out. Other changes of format lose
them, and so does a PDF, always.

## The format list is measured, not assumed

`Formats.cs` asks Windows, through `WicComponents.cs`, a small read-only COM interop, which
codecs this machine has, and builds the page from the answer:

- HEIC needs the free **HEIF Image Extensions** from the Microsoft Store.
- WebP can be read, but Windows has nothing to write it with, so it is never offered.
- A camera maker's plug-in can add formats nobody anticipated.

A format is offered only after a small picture was really saved in it. Some say they can and
then cannot: JPEG XL does on the machine this was written on. With "Same as now", a kind that
Windows cannot write (WebP, camera raw) becomes a PNG or a JPEG, and its line says so.

## Files

| File | What it is |
| --- | --- |
| `ConvertModule.cs`, `ConvertCommands.cs` | The module, id `convert`, off by default, and what it offers the palette. |
| `ConvertView.xaml(.cs)`, `ConvertView.Steps.cs` | The page. The second is the steps, the preview, the details and the names. |
| `ConvertWindow.xaml(.cs)`, `FileRow.cs`, `Wording.cs` | A window round the page, one line of the list, and the sentences on it. |
| `ConvertJob.cs` | Runs a batch away from the page, and tells of each file as it lands. |
| `PictureJob.cs`, `PictureSteps.cs` | One picture from file to file, and what was asked for. |
| `Picture.cs`, `PictureMaker.cs`, `Pixels.cs`, `Orientation.cs`, `Colours.cs` | Opening it, the steps on its dots, colour. |
| `Marker.cs`, `SizeSearch.cs` | The watermark, and the search for a quality that fits. |
| `PictureParts.cs`, `TiffReader.cs`, `PictureDetails.cs`, `DetailRemover.cs`, `KeptNotes.cs` | What a picture file is made of, what it says, taking that out, or carrying it along. |
| `PdfJoin.cs`, `PdfWriter.cs`, `PdfSource.cs` | Pictures to a PDF, written by hand, and pages to pictures. |
| `OutputFile.cs`, `NamePattern.cs` | Never overwriting, and the names. |
| `Formats.cs`, `WicComponents.cs`, `ImageConversion.cs`, `MediaConversion.cs` | What this machine can do, and ffmpeg. |

`PdfPainter.cs` belongs to the preview and is linked from there. It draws a page without the
graphics card, because the usual way can hang Islet when it closes; the file says why.

The csproj adds `<Using Include="System.IO" />`. The WPF SDK drops it, because
`System.IO.Path` collides with `System.Windows.Shapes.Path`, and this module is about files.

## Checks

`run-checks.ps1` makes its own pictures and reads every result back: 417 checks on the machine
this was written on (Windows 11 build 26300). HEIC, WebP, audio and video are tried only where
the computer can, and it says when it did not.

- All eight camera rotations, each into every kind of file, compared corner by corner.
- See-through, grey, 16-bit, CMYK, animated, one dot across, 300 million dots (refused, or made
  smaller, without taking the memory), cut short, empty, and not pictures at all.
- Notes of every kind put into JPEG, PNG, WebP, GIF, TIFF and HEIC, then looked for in the bytes
  of the result. The dots are compared too. A colour profile that swaps red and green shows at
  once if it is lost or used twice.
- HEIC with a phone's own turn in it comes out upright, and is not turned twice.
- Every PDF is opened with Windows' own reader, and its pages are drawn and looked at.
- Stopping in the middle, a folder that cannot be written to, names that are taken, very long,
  Hindi, Japanese and emoji names.
- The page itself: ticks, preview, reading aloud, a batch from beginning to end.

**Memory**, 200 photos of 2 to 12 million dots, 2.5 MB each on average, by `--memory 200`:

| | Time each | In use at each quarter, MB | Most over the start, MB |
| --- | --- | --- | --- |
| To 1920, watermark, no details | 79 ms | 59, 62, 52, 51 | 0 |
| Square, under 500 KB | 237 ms | 60, 48, 41, 32 | 73 |
| Details only | 43 ms | 27, 30, 31, 23 | 4 |
| One PDF | 25 ms | 23, 32, 32, 32 | 8 |
| One PDF, resized | 49 ms | 32, 35, 32, 33 | 20 |

It does not grow with the batch. The largest the whole program ever was is 273 MB.

**Not tried:**

- **Photos from real phones and cameras.** Every picture was made by the checks, the "phone's"
  HEIC too: one that Windows wrote, with a turn and notes put in by hand. Camera raw has not been
  tried at all.
- **A computer without the Store extensions, or without ffmpeg.** The page for them is built and
  its words are checked, but both are there on this one.
- **Dragging with the mouse from Explorer.** The page was given the files directly.
- **Printing from the PDFs, and readers other than Windows' own.**
- **The Hindi**, by somebody whose language it is.

**Known limits:**

- A few wrong bytes in the middle of a picture that Windows does not notice are not noticed here.
- An animated picture that has to be changed keeps its first frame, and its line says so. If only
  its details are removed it stays whole.
- A photo that says it is Adobe RGB only in its notes, with no profile in the file, is not
  converted when it changes format.
- Windows' JPEG writer jumps in size around quality 75, so a result can come out well under the
  size you asked for.
- Making the pixels fewer to fit under a size after a resize shrinks the picture twice.

---

Islet — Copyright (c) 2026 Sahil Nahar. Released under the MIT licence.
