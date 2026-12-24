# Dictation

Hold a shortcut and speak, or press it once to start and once more to finish. The words are
typed where the cursor is. The speech is turned into text on this computer.

Off until it is switched on, and it has no shortcut until somebody chooses one.

## Which engine, and why

Measured on 24 December 2026 on an i5-13420H with 15.6 GB of memory and Windows 11, on the
processor alone, four threads, one engine at a time. The English was read by Windows' own
voices and by a volunteer for LibriVox. The Hindi is Premchand, read by a volunteer for
LibriVox. Three to seven clips an engine is enough to rule one out and is not a benchmark.
"Memory" is the most private memory the process had.

| Engine | Offline | Licence | Download | 10.5 s of English | 14 s of Hindi | Memory | What came out |
|---|---|---|---|---|---|---|---|
| **Nemotron 3.5 ASR 0.6B, Q4, on transcribe.cpp 0.6.0** | yes | model OpenMDW 1.1, engine MIT | 496 + 18 MB | **0.8 s** | **1.1 to 1.2 s** | 0.65 GB | English right to the word. Hindi: one wrong word in three clips. Commas and question marks; a full stop is sometimes missing |
| The same model, int8, on sherpa-onnx 2.0.4 | yes | OpenMDW 1.1, Apache 2.0 | 682 + 24 MB | 1.2 s | 1.8 s | 0.80 GB | The same words, fewer commas |
| Qwen3-ASR 0.6B, Q4, on transcribe.cpp | yes | Apache 2.0, MIT | 590 + 18 MB | 1.7 s | 3.9 to 4.1 s | 0.92 GB | English very good, with the best punctuation. Several wrong words in Hindi |
| whisper.cpp, large-v3-turbo, Q5 | yes | MIT | 574 MB | 17.0 s | 21.3 s | 1.3 GB | Good in both. Far too slow without a graphics card |
| whisper.cpp, small, Q5 | yes | MIT | 190 MB | 3.8 s | 6.8 to 7.0 s | 0.98 GB | English good. Hindi with many misspelt words |
| whisper.cpp, base, Q5 | yes | MIT | 60 MB | 1.2 s | 1.8 s | 0.71 GB | English good. Hindi came out in Urdu letters |
| Windows' own desktop recogniser (SAPI 5) | yes | part of Windows | none | 0.4 to 1.1 s | cannot | 0.07 GB | Not usable: "second fiddle", and nonsense for an Indian voice and for a real one. No Hindi |

Looked at, and not measured:

- **`Windows.Media.SpeechRecognition`**. Its dictation is a web service of Microsoft's. It
  needs the network and the "Online speech recognition" switch, so it is not private.
- **Windows' new AI speech API**. Still experimental and not meant for released programs, only
  for programs with a package identity, which Islet does not have, and it names no languages.
- **Whisper.net**. The same whisper.cpp with a .NET wrapper, so the same speed and the same text.
- **Parakeet v3**. European languages only, so no Hindi.

**Nemotron on transcribe.cpp won.** It is the only one that was both quick and right in both
languages, and one clip that changes from English to Hindi in the middle came out right too.

What there is against it: transcribe.cpp is a young project (first published in April 2026,
99 open issues in December). So one exact release is used, by checksum, in a process of its
own. Only `worker/Engine.cs` knows its name, and changing to another is a change to that file
and to `EngineStore.cs`.

## How it works

`Dictation.cs` is the whole flow, from the shortcut to the text.

1. The shortcut remembers the window in front, puts the notice in the corner, and **then**
   opens the microphone. Opening takes about 0.2 s, and the notice does not say "Listening"
   until the first sound has arrived.
2. `Islet.Dictation.exe` starts at the same moment and loads the model while you speak.
3. When you finish, the microphone closes first. Nothing else happens before that.
4. The text goes to the window from step 1. If another window is in front, that one is
   brought back; if it cannot be, or it has closed, or it runs as administrator, the text is
   kept in the notice for you to copy.
5. The speech process ends 20 seconds after the last answer.

| File | What it does |
|---|---|
| `Microphone.cs` | The only file that opens the microphone |
| `Speech.cs` | The other end of the speech process: starts it, ends it, tries once more after a crash |
| `Desk.cs`, `PasswordCheck.cs` | Finding the window, bringing it back, typing, copying |
| `Fetch.cs`, `EngineStore.cs` | The only files that use the network, and where the files are kept |
| `worker/` | `Islet.Dictation.exe`: reads sound, writes text. No window, no settings, no network code |

Speech longer than 40 seconds is cut into pieces, in a pause, while you go on speaking.
Without that the engine took 1.65 GB for four minutes; with it, 0.78 GB.

### What it is careful about

- **What was said** is in memory only, in Islet and in the speech process. It is in no file,
  not in the log (lengths only) and not in a backup. The speech process asks
  Windows not to make a crash report of it, because one would hold a copy of its memory. The last text can be
  copied for ten minutes and is then forgotten. A copy is marked so that Windows' clipboard
  history and Islet's own leave it out.
- **The microphone** closes on Escape, on the button, when the computer is locked or goes to
  sleep, when the feature is switched off, and after five minutes.
- **The wrong window.** The window in front is looked at again before every 32 characters, and
  typing stops when it is another one.
- **Enter is never pressed.** A new line or a tab in the text becomes a space.
- **Passwords.** Before anything is typed, the box is asked whether it is a password box, both
  the old way and through UI Automation. It is also asked when dictation starts, and listening
  stops if it is. A program that answers neither cannot be known about.
- **The engine's programs** are in a folder that any program of yours can write to. So their
  SHA-256 is checked each time, with the files held open so that they cannot be changed
  before they are loaded, and a program that does not belong beside them stops it.

### The download

Nothing is downloaded until the button on the page is pressed. The page names both hosts, the
sizes and the licences first. HTTPS only, at the last address as well as the first. It goes on
where it stopped, or starts again if the server cannot do that. A file is kept only if it
matches the SHA-256 in `EngineStore.cs`. Remove deletes all of it.

GitHub and Hugging Face both pass the request on to download servers of their own
(`release-assets.githubusercontent.com` and `us.aws.cdn.hf.co` in December 2026).

The engine needs Microsoft's Visual C++ runtime. Most computers have it, .NET does not bring
it, and Islet does not install it. The page says so when it is missing.

## What it costs

| | |
|---|---|
| Switched on and not in use | no process, no timer, no microphone, and about 1 MB of Islet's own memory |
| While it works | a second process: 0.41 GB private, 0.63 to 0.78 GB at most. Its working set, which counts the model's file, is 0.9 GB |
| 20 seconds after | nothing |
| 10.5 s of English, process already there | 0.83 to 0.86 s |
| 14 s of Hindi, process already there | 1.1 to 1.2 s |
| One minute / four minutes, handed over all at once | 4.5 s / 19 s. Less in use, because the pieces are done while you speak |
| Loading the model | 0.3 s when Windows still has the file in memory, 5.3 s the first time after a start |
| The whole way, 13.8 s of Hindi from the last word to the text in a window | 1.3 s |
| Typing | about 300 to 650 characters a second, depending on the program |
| On disk | 510 MB |

## Checks

`.\run-checks.ps1` runs 165 checks in a few seconds against a pretend microphone, desk and
internet. It listens to nobody, types nowhere and downloads nothing. It uses real processes for
the speech process, some of which crash, hang or talk nonsense on purpose.

Each of 22 deliberate mistakes was put into a copy of the source, and the checks failed for all
of them. Among them: the microphone opened before the notice, or left open; the text written to
the log; a checksum not compared; a changed engine loaded; a name in the archive used as a path.

`harness/` is the live half, run by hand:

| Command | What it does |
|---|---|
| `speech FOLDER CLIP...` | The real engine with recordings, its time, its memory, and whether a network library was ever loaded (none was) |
| `download FOLDER` | The real download, stopped once on the way |
| `typing` | Types into windows of its own, once nobody has touched the computer for four seconds |
| `whole FOLDER CLIP` | Module, notice, engine and typing together, with a recording for a microphone |
| `sound CLIP` | The code that listens, fed with the harness's own, inaudible sound |
| `idle`, `pictures FOLDER` | What it costs to have it on; the page and the notice drawn off screen |

## Not proved

- **Nobody has spoken into it.** The real microphone was opened as far as Windows allows
  without it listening, and never started. The code that listens was tried on sound that the
  harness itself was making.
- Hindi and English mixed inside one sentence, your voice, a noisy room, a headset.
- The other thirty languages on the list.
- Password boxes in browsers. UI Automation answers for them as a rule, and only Windows' own
  kinds were tried.
- A window that really runs as administrator. Only the question whether one does was tried.
- The Copy button on a real clipboard, and that no clipboard history keeps the copy. The marks
  are the ones that Islet's text replacement uses.
- That Windows really makes no report when the speech process crashes.
- Locking the computer and sleep in the middle of a dictation.
- A computer without the Visual C++ runtime, and one with an older processor.
