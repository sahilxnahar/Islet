# Wallpaper

A picture per screen, a folder to rotate through, and `Ctrl+Alt+W` for the next one.

## Why it exists when Settings already sets a wallpaper

Two things Windows makes hard. A **different picture on each screen** — Settings
can do it only by right-clicking a thumbnail and picking "Set for monitor 2",
which is undiscoverable and forgets itself. And a **rotation interval you
choose**: Windows offers a fixed list, not a number.

It uses `IDesktopWallpaper` (Windows 8 and later), not the old
`SystemParametersInfo` / `SPI_SETDESKWALLPAPER`. The old call cannot name a
screen, so it sets all of them alike — which is exactly the thing Settings
already does well, and the only thing this module would otherwise add.

## Checks

`dotnet run --project src/Islet.Modules.Wallpaper/tests` — 29 checks.

The desktop ones are real: they enumerate the attached screens, read the
wallpaper that is on them, set one screen **to the picture already on it**, and
read it back. The call and the COM round trip are genuine; the desktop does not
change. Writing a test picture would have proved the same thing and left a
flicker on someone's actual screen to do it.

## Formats

JPEG, PNG, BMP, GIF, TIFF. Not WebP and not HEIC, even though Explorer shows
both: the desktop will not set them, so offering them would mean a rotation that
skips pictures with no error anywhere.

## Not tested

A second screen — this machine has one, so per-screen placement and `Span` are
reasoned, not observed. A folder on a network path. A picture the user lacks
permission to read. And the rotation timer has never been left to fire on its
own interval; it is checked only for being scheduled and unscheduled.
