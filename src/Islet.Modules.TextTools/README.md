# Text Tools

Select text in any program, press a shortcut, and a small bar appears beside it with what can be
done to that text. The same module reads text aloud. **Off by default.**

---

## What it does

Select some text and press **Ctrl+Alt+J**. The arrow keys and Tab choose, Enter does it, Escape
closes. The mouse works too.

| Action | When it is offered |
|---|---|
| Open the link | the text is, or holds, one web address |
| Write an email | the text is, or holds, one email address |
| Search the web | always. Google, Bing, DuckDuckGo or Wikipedia |
| Copy as plain text | always |
| Read aloud | always |
| UPPER, lower, Title and Sentence case | it would change something |
| Tidy the spaces, join broken lines | it would change something |
| Count words and characters | always |
| Put in quotes, in brackets | always |

Which of them the bar has, and in what order, is chosen on the module's page. Every one is also a
command, so the palette and automations can use it.

**A changed text goes back where it was, and one Undo in that program brings the old text back.** It
is put there only if the same window and the same field are in front and the same text is still
selected. Where text cannot be changed, such as on a web page, the bar shows the new text to copy.

The bar can also come **by itself** when text is selected with the mouse. That is a separate choice,
off to begin with. It then takes no key but Escape and goes away after six seconds.

## Reading aloud

With the voices that are installed in Windows, without the internet. Islet looks at each sentence and
uses a voice for its language, so a page in Hindi and English is read by two. You choose the voice for
each language and the speed. A small control in the corner shows the sentence, and has pause, stop,
one sentence back or on, and speed.

If Windows has no voice for the language, it says so and says where one is added: *Settings > Time &
language > Speech > Manage voices*. Islet downloads nothing. Narrator's natural voices are kept by
Windows for Narrator.

It pauses when the computer is locked or goes to sleep, and does not go on by itself.

## Where it does not work

- Password boxes. Always refused, and nothing is copied to find out.
- Programs that run as administrator. Windows keeps every ordinary program out of those.
- Terminals that do not say what is selected. Islet does not press a copy key in a terminal, because
  there it can stop the program that is running.
- Most games, remote desktops, virtual machines, and text in pictures or scans.
- By itself, the bar cannot come for text selected with the keyboard, or in a program that does not say
  what is selected.
- In a word processor, text that is changed may lose its bold and its links: plain text goes back.

## How it reads the selection

1. **It asks the program**, through UI Automation, the way a screen reader does. The clipboard is not
   touched. Whether it is a password box is the first question.
2. **Only if the program does not say**, it presses Ctrl+Insert, reads what was copied, and puts back
   everything that was on the clipboard, every format of it. Ctrl+Insert and not Ctrl+C, because in a
   terminal Ctrl+C stops things. Reading and putting back are one visit to the clipboard, so no other
   program can look in between. If the clipboard holds something that could not be put back whole (files
   from an archive, or more than 64 MB), it is left alone and the bar says so.

A replacement is a paste, since that is what makes one Undo enough. The clipboard is put back afterwards
unless somebody has copied something in the meantime.

While this goes on, Islet tells its own clipboard history to look away, and what it puts on the
clipboard carries the marks that ask Windows and other histories to leave it out. A program that ignores
those marks can still see it.

## Privacy

Selected text is in memory while the bar is open or it is being read, and nowhere else. It is never in a
file, the log, a backup or the title of a window. Searching and opening a link hand it to your browser,
because you asked. Nothing else leaves the computer, and nothing here needs administrator.

## What it costs

Switched on and waiting, it is one entry in Islet's list of shortcuts: no thread, no timer, no hook. The
mouse and keyboard are listened to only while the bar is up. The bar by itself adds one listener for
the end of a drag. The speech engine is loaded when reading starts and let go when it ends. Measured in
the harness, in private memory:

| | Threads | Memory |
|---|---|---|
| Before | 11 | 9.7 MB |
| Switched on | 11 | 10.1 MB |
| With the bar by itself | 11 | 11.8 MB |
| While reading aloud (measured separately, from 8.6 MB) | | 16.2 MB |

## Files

`text-tools.json`: the choices. It goes in a backup. No text is ever in it.

## Why it is made like this

- **The bar never takes the keyboard from your program**, so your selection stays as it was. While it is
  up, a hook hands it the few keys it needs. Any other key closes it and goes to your program.
- **No units or sums yet.** The palette can do both, but its calculator is inside that module, and
  modules do not depend on each other. It should move to Islet.Core first.
- **SAPI, and not the newer speech interface,** which adds a 24 MB file to the download for the same
  voices.
- **Reading and pausing have no shortcut to begin with.** The comfortable ones are taken. Choose them on
  the Shortcuts page.

## Checks

`run-checks.ps1` uses pretend programs, a pretend clipboard and pretend voices. The part that needs a
real clipboard does it on a hidden desktop with one of its own.

`harness` is for trying it on real windows, which it opens itself: `reading`, `whole`, `mouse`, `edge`
(Microsoft Edge with a throwaway profile), `order` and `order-edge` (pasting in order, which is part of
Clipboard history), `speech`, `idle`, `order-idle` and `pictures FOLDER`. The first six press
keys, so leave the keyboard alone while they run. They wait until you do, and put the clipboard back.
