# Making a plug-in for Islet's command palette

A plug-in adds commands to the palette. It is a folder with two things in it: a
`plugin.json` that says what it is, and a program or a PowerShell script. Somebody types
your keyword and a colon, Islet starts your program, hands it what was typed after the
colon, and shows what it answers.

Two small ones are here to copy from. Neither needs anything installed.

| | Written in | Shows how to |
|---|---|---|
| [`jotter`](jotter) | PowerShell | do something when Enter is pressed; copy text |
| [`letter-case`](letter-case) | C# | copy text; open a web page; show a line that is only to be read |

## Trying a sample

1. In Islet, open **Command palette** and tick **Let plug-ins add commands**.
2. Press **Open the plug-ins folder** and copy the `jotter` folder into it. For
   `letter-case`, run `build.ps1` first and copy the folder it makes, `bin\letter-case`.
3. Press **Look again**, then **Look at it, to turn it on…**, read what it says, and turn it on.
4. Open the palette and type `jot: buy milk`.

## plugin.json

```json
{
  "format": 1,
  "name": "Jotter",
  "author": "Your name",
  "description": "What it does, in a sentence.",
  "run": "jotter.ps1",
  "commands": [
    { "keyword": "jot", "title": "Jot something down", "description": "For example, jot: buy milk" }
  ]
}
```

| | |
|---|---|
| `format` | `1`. |
| `name` | Up to 40 characters. Not one that could be taken for Islet's or Microsoft's. |
| `author`, `description` | Up to 60 and 300 characters. |
| `run` | An `.exe` or a `.ps1` in this folder, or in a folder inside it. Nothing outside it. |
| `commands` | One to ten. |
| `keyword` | 2 to 20 small letters, digits or hyphens, beginning with a letter. `clip`, `port`, `http` and a few others are taken. |
| `title` | Up to 60 characters. Somebody who does not know the keyword finds the command by it. |
| `description` | Optional, up to 120 characters. |

Everything but a command's `description` has to be there. A property Islet does not know is
an error and not passed over, so that a misspelt one does not cost you an evening. The page
in Islet says what is wrong.

A `.ps1` is run by the Windows PowerShell 5.1 that comes with Windows. For Python, Node or
anything else, let a script of three lines start it.

## What you are told

Your program is started, given **one line of JSON** on standard input, and that is all.

```json
{"format":1,"ask":"results","keyword":"jot","text":"buy milk"}
```

`text` is what was typed after the colon, without the spaces around it. It may be empty, and
it is at most 1,000 characters. The line is plain ASCII; anything else is written like
`\u00e9`, which every JSON reader turns back.

This happens each time somebody stops typing for a quarter of a second. So **do nothing yet
but answer**: change, send and delete nothing.

## What you answer

**One JSON object** on standard output, in UTF-8.

```json
{
  "results": [
    { "title": "BUY MILK", "detail": "Capitals", "copy": "BUY MILK" },
    { "title": "Look it up", "open": "https://en.wikipedia.org/w/index.php?search=buy%20milk" },
    { "title": "Write down: buy milk", "run": "buy milk" },
    { "title": "2 words" }
  ]
}
```

`title` is needed. `detail` is the smaller line below it. Then one of these, or none:

| | What Enter does |
|---|---|
| `copy` | Puts the text on the clipboard. Up to 20,000 characters. |
| `open` | Opens the address in the browser. `http` or `https` only. The palette shows which site it is. |
| `run` | Starts your program again and hands you back this text, so that you can do whatever it is. |
| none | Closes the palette. It is a line to be read. |

That is the whole list. No result can have Islet start a program, open a file, paste, press
keys or change a setting. Your program may do what it likes when it is told to `run`, under
its own name.

No results is `{"results":[]}`. Up to 20 are read, and as many shown as the person has chosen,
which is usually nine.

### After "run"

```json
{"format":1,"ask":"run","keyword":"jot","run":"buy milk"}
```

Do it, and say how it went if there is anything to say: `{"message":"Written down."}`. Saying
nothing is fine too.

## Rules

- **Be quick.** An answer has 5 seconds, a `run` has 10. After that you are stopped and what
  you said is not used.
- **End when you have answered.** Your program is started anew each time. When it ends,
  everything it started is ended as well.
- **Say no more than 64 KB.**
- **Up to 16 programs at once and 512 MB of memory**, for you and what you start, together.
- **No administrator.** A program that asks for one is not started, and while Islet itself runs as administrator, no plug-in is.
- **Keep your files somewhere else.** A file that appears or changes in the plug-in's own folder
  switches the plug-in off until its owner has looked at it again. Use
  `%LOCALAPPDATA%\YourPlugin`, or `%TEMP%`.
- **No links** (junctions or symbolic links) in the folder, and at most 500 files and 100 MB.
- **Your text is shown as plain text**, on one line, with "Plug-in" and its name beside it.
  Control characters, icons out of Windows' font and characters that turn text round are
  taken out.

You are never told what is on the clipboard, what is in the clipboard history, which window
is open, or what somebody types for anything else.

## Trying it without Islet

In PowerShell, in the plug-in's folder:

```powershell
'{"format":1,"ask":"results","keyword":"jot","text":"buy milk"}' | powershell -NoProfile -ExecutionPolicy Bypass -File .\jotter.ps1
```

Errors show there. In Islet they do not: what goes to standard error is thrown away.

## Things that go wrong in PowerShell

- Begin with `[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false`, or
  anything but plain letters comes out wrong.
- Give `ConvertTo-Json` a `-Depth 4`. It stops at 2 otherwise.
- Put a line from `Get-Content` in quotes, `"$line"`, before you hand it to `ConvertTo-Json`. It
  has the file's name tied to it, and becomes an object instead of text.
- Save a script with letters that are not English as UTF-8 **with** a byte order mark.
- Anything a command prints is part of your answer. Send what you do not want to `Out-Null`.

## Giving it to other people

Give them the folder. Islet has no shop and does not download or update plug-ins. Whoever uses
yours puts it in the plug-ins folder, is shown exactly what will run, is told that it can do
anything they can, and turns it on. A new version is a change, so they are asked again.

People are right to be careful. Say where the source is, and put nothing in the folder that the
plug-in does not need.
