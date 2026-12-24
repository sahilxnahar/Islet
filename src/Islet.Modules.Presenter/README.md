# Presenter tools

For lessons, calls and demos: draw on the screen, zoom in, dim everything but the window in use, and
show where the pointer is, what is clicked and which shortcuts are pressed. Off by default.

---

## What it does

- **Draw** over whatever is there: pen, highlighter, arrow, box and text, six colours, three widths,
  undo and clear. With a mouse, a pen or a finger. Choose the mouse on the toolbar, and the drawing
  stays while clicks go to the program underneath.
- **Zoom in** where the pointer is, and look around by moving it. The wheel makes it more or less,
  and the right button goes back. One can draw on it: it stands still for that.
- **Dim everything but the window in use**, and it follows from window to window.
- **Pointer and keys:** a ring round the pointer, a ring on each click, and shortcuts as they are
  pressed.

All of it is on one small toolbar at the bottom of the screen, which can be moved and hidden.
`Ctrl+Alt+Shift+P` shows it, the same again brings the keyboard to it, and once more takes the
keyboard back. Everything on it is also a command in the palette and for automations, and can be
given a shortcut.

## Escape ends everything

Always, whatever is on. Escape is borrowed from the whole of Windows for as long as anything at all
is on, so the program underneath does not get that one press. "It depends on what is on" is not
something to work out with a covered screen and people watching. If another program has taken Escape,
it is looked at twenty times a second instead.

So does Islet closing, however it closes. Every part of this is a window, and Windows takes away the
windows of a program that has ended. Nothing about the screen itself is changed, so there is nothing
to put back. The harness proves it by killing a program with all of it on: every window was gone
17 ms later, and Escape was free.

The tools have a thread of their own, there only while one of them is on. Everything else Islet shows
shares one thread, and a pen that waits for thirty-five modules would stutter. Escape would wait too.
If something goes wrong on it, everything is switched off.

## The zoom: a still picture, not the Magnification API

Both were measured on a laptop with Intel UHD graphics, 1920 × 1080 at 125 % and 144 Hz:

| How | A full screen | Seen in a shared screen |
|---|---|---|
| Magnification API, whole screen | 144 pictures a second | **No** by programs that use Windows.Graphics.Capture |
| Magnification API, in a window | 52 pictures a second, 8 ms of ours for each | yes |
| WPF scaling a picture itself | 177 to 266 ms a picture | yes |
| GDI scaling a picture itself | 7 ms, or 90 ms with smooth edges | yes |
| **A picture scaled by Windows' compositor** | **144 a second, 0.07 ms of ours for each** | **yes** |

The first is the magnifier Windows itself has. It is smooth and shows what moves, but
Windows.Graphics.Capture, which programs that share or record a screen use today, takes its picture
before the magnifying. The people a demo is for would see no zoom. It also acts on every screen at
once.

So the screen is copied once (72 to 96 ms from asking to seeing it), shown at its real size by one
window, and `DwmRegisterThumbnail` shows a part of that window, larger, in another on top. The
graphics card does the scaling without its driver being loaded into Islet. What it costs: **the
zoomed picture stands still.** A film does not go on in it, and what is typed goes to the window
underneath and is seen after zooming out. The page says so.

## Dimming

One black, see-through sheet *right behind* the window in use, and in front of all the others. Not a
sheet over everything with a hole in it, which would chase a window as it is dragged, always a moment
late, and would cover its menus. Behind it there is nothing to follow; only another window coming to
the front moves it. Clicks go through.

- A window and a question it asks are both bright.
- The Start menu, the taskbar and Islet's own notices change nothing. With the desktop in front,
  nothing is dimmed.
- What is always on top stays bright, the taskbar too.
- If Windows will not put the sheet behind a window, there is no sheet. Rather nothing dimmed than
  the window in use.
- The Display module's own dimming is a sheet on top of everything. The two do not know of each other
  and do not have to: both can be on, and what this one leaves alone gets exactly as dark as that one
  makes it.

## Keys

Showing keys could show a password to a room, so the rule is narrow and errs on the side of nothing:

- Only a key together with Ctrl, Alt or Windows. Never one alone, and never one with Shift alone.
- Never with the right Alt key, or with Ctrl and Alt where that writes a character: half the world's
  keyboards write `@`, `€` and `ż` that way. Nor Alt with the number pad.
- A Ctrl that was let go while a program run as administrator was in front is not believed.
- Nothing while the keyboard is in a password box. Windows is asked before each one is shown, and **if
  nobody says within 0.3 s, nothing is shown**.

Windows is only asked for the keys while this is on. Nothing is kept, counted or written to the log.
It is not a keyboard hook, so it cannot slow typing down.

## What others see

Shared as a whole screen, or recorded, all of it is seen. Shared as one window, none of it. The
toolbar and the names of its buttons are left out of every copy of the screen
(`WDA_EXCLUDEFROMCAPTURE`, Windows 10 version 2004 and later) unless that is switched off.

## What it costs

| | |
|---|---|
| Switched on, nothing used | no window, hook, timer or thread; 0.2 MB; no processor time measured in 4 s |
| Any of it on, nobody moving | no processor time measured in 4 s |
| A point of a line, until it can be read back from the screen | 7 ms, 99 of 100 under 12 ms, which is one or two pictures at 144 Hz |
| The same line after 600 points | as quick as at the start |
| Zoomed, one picture to the next | 6.9 ms, 99 of 100 under 14 ms |
| Memory | about 45 MB more with all of it on; after 40 times on and off between 5 and 19 MB more than before the first, going up and down and not climbing |

## Files

`presenter.json`: the colour, the width, how far to zoom, how dark, which rings, and whether the
toolbar is in captures. What is drawn is never written anywhere.

## Limits

- The zoom stands still, as said above.
- While zoomed in with the mouse, the program underneath cannot be clicked. Zoom out first.
- Drawing on top of a game in exclusive full screen is not possible.
- A window run as administrator cannot have the sheet right behind it if Windows refuses; then nothing
  is dimmed while it is in use. Shortcuts pressed in one are not shown.
- Pressure of a pen is not used.

## Checks

`run-checks.ps1` uses a pretend Windows and pretend keys, on screens at 100, 125, 150 and 200 %.
The live half is `harness`, run by hand: `draw`, `zoom`, `dim`, `focus`, `touch`, `kill`, `idle`,
`memory` and `pictures FOLDER`. It uses small windows of its own, waits until nobody is using the
computer before it touches the mouse or the keyboard, and ends by itself.
