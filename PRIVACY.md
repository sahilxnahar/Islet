# Privacy

Islet has no account, no advertising and no tracking. Nothing you do in it is reported to
anybody, Sahil Nahar included.

## What leaves your computer

Nothing, unless you ask for one of these:

| When you | Islet talks to |
|---|---|
| look for a new version, or switch on the daily check | GitHub |
| run a speed test | `speed.cloudflare.com` |
| download dictation, once | GitHub and Hugging Face |
| download the translator for selected text, once | GitHub and Hugging Face |
| choose a town for the weather | `open-meteo.com`, which gets the town's position when you open the island |
| switch on the words of a song | `lrclib.net`, which gets the song, the artist, the album and the length |
| add a live calendar to the planner | the server that calendar is on, every 30 minutes unless you change it |
| press Join on a meeting | nothing by itself: your browser or the meeting app opens that link |
| share a to-do list | nothing by itself: Islet writes a file in the folder you chose, and OneDrive, Google Drive or your network takes it to everybody who has that folder |
| look for app updates, or install an app | the sources Windows' own `winget` uses |
| use the phone deck | phones you allowed, on your own network. While its page shows them, a phone gets how the PC is doing (processor, memory, drives, network, battery, heat) and what is playing, with its cover. The names of the busiest programs go only if you switch that on. Islet remembers, until it closes, at what time a phone last called and how far it got, and writes only the kind of trouble in its log, never an address or a name. The camera button turns Windows' own camera permission for your account off or on, and reads from Windows whether a program is using the camera. Islet does not open the camera for it and keeps nothing. The page your phone opens comes from GitHub |
| tick "May connect from anywhere" for a phone | a small go-between of Islet's at Cloudflare. While a phone has that tick, your PC keeps one line open to it. When the phone rings, each leaves the other a sealed note there, which the go-between cannot read, and asks a Cloudflare server which internet address it has. Then the two talk directly, or, on networks that do not allow that, through Cloudflare, encrypted so that only the two can read it. Cloudflare sees both internet addresses, when, and how much. The go-between writes down only how many passes for that detour it gave out that day, with a scrambled mark for each PC and each internet address so that nobody takes them all, and deletes it when the day is over. A phone with the tick also asks there when it is at home and your PC does not answer |
| send something to another PC, or fetch it | that PC, on your own network, each time you press the button |

Whichever site you contact sees your internet address, as with any website. What you type,
copy, say or record is never sent to a website. Copied text goes to a phone or another
PC of yours only if you switch that on, over your own network unless you also allow it from anywhere, and only when somebody presses the
button for it, unless you also tick "by itself" for that phone. What a password manager marks as secret stays. If you ask Islet to search the web for some text, it opens
that search in your own browser.

## What stays on your computer

Islet keeps your settings and your lists in the folder `%APPDATA%\Islet`.

- **Recorded clicks and keys** are kept only when you start a recording, with whatever you typed
  while it ran. They are encrypted for your Windows account and left out of backups.
- **Songs you listened to** are kept only once you switch that on. The list is encrypted for your
  Windows account, and a song is deleted after half a year.
- **Clipboard history** is off until you switch it on. It is encrypted for your Windows
  account. You can leave programs out, and you can delete it all from its page. Windows reads the
  words in copied pictures on this computer, so that you can search them. They are kept with the
  picture, encrypted, and a switch turns that off. Copied files are kept only if you switch that on, and
  then only where they are. If you drag a picture into another program that wants a file, Islet
  writes one in your temporary folder, not encrypted, and deletes it ten minutes later.
- **What you use in the command palette** is counted on this computer, so that it comes first. It
  is not in a backup, and a button forgets it. What you type is not kept. The titles of open
  windows are read when the palette opens, and not kept.
- **The webcam in a recording** is off until you switch it on. It is open only from the window where
  you see yourself until the recording stops, and its picture is on the screen all that time.
- **Finished focus blocks** of the last seven days are counted on this computer, and a button forgets them.
- **Time in apps** is off until you switch it on. It notes which app is in front and for how
  long, and never what is in the window. It is encrypted, and deleted after 30 days unless
  you choose otherwise.
- **Text replacements** are an ordinary file that you can open and edit. Do not keep passwords
  in it. Suggesting triggers for phrases you type often is off until you ask: those phrases are
  kept in memory only, never written down, and forgotten when Islet closes.
- **Same settings on every PC** is off until you choose a folder. Your settings, your text
  replacements and the names of your PCs are then in that folder, and are not encrypted. If the
  folder belongs to OneDrive or Google Drive, that company has them as well. Islet itself sends
  nothing. Clipboard history, notes and to-dos are never shared this way.
- **Accessibility tools** ask the window in front what can be pressed in it, or what is selected,
  at the moment you use their shortcut. Neither is kept or written down. The flash for sounds hears
  nothing: Windows only says that it played one.
- **Commands by voice** open the microphone while you hold the shortcut, or after one press until you
  pause, for eight seconds at most, and only if you switched them on. A notice is there while it is
  open. Dictation's engine turns it into text on this computer. What was heard is shown for five
  seconds and kept nowhere; the log has the command and not the words.
- **Text from a recording** is made on this computer. The recording is only read. The text is kept in
  memory until you clear it, choose another recording or close Islet, and is in a file only if you
  save it. The log has how long the recording was and how many words, never its name or the text.
- **Live calendars** are kept with their private address and their last copy, encrypted for your
  Windows account. They are never in a backup, the log or a problem report.
- **A shared to-do list** is not encrypted. Everybody who can open the shared folder can read it
  and change it. Your own to-do list is not in it.
- **Folder backup** copies the folders you choose to the drive or network folder you choose, and
  nowhere else. The copies are not encrypted: anyone who has the drive can open them.
- **The PC's screen on a phone** is off until you tick it for that one phone. It sees whatever is open,
  over your own network unless you also allow it from anywhere, and your PC shows it while it lasts, with a button that stops it. The
  pictures are made when the phone asks and kept nowhere. Which phone pressed what is kept in memory only.
- **Where you left your apps** is off until you switch it on. It keeps which program it was, a
  rectangle and a screen, for at most 150 programs, and never a title or a file name. It is an
  ordinary file and not in a backup. A button forgets it all, and so does switching it off.
- **What your monitors can do**, and the names you give their inputs, are kept with your settings.
- **File Explorer's right-click menu** gets an entry from Islet only if you switch that on. Switching
  it off or uninstalling Islet takes it out again.
- **How your battery is holding up** is worked out from one note a day of what a full charge holds.
  Those notes stay on this computer and are not in a backup.
- **What changed on your computer** is read from Windows when you open that list. If you tick "Keep a
  diary", Islet notes once a day which programs were installed, updated or removed and what starts at
  sign-in. The diary stays on this computer, goes back one year, is not in a backup, and a button deletes it.
- **The prompter's script** is an ordinary text file in Islet's folder, not encrypted. It is not in a
  backup, the log or a problem report. Deleting the text deletes the file. Windows is asked to leave the
  panel out of screen sharing and recordings, and the panel says so when Windows does not. A camera
  pointed at the screen still sees it, and the page where you write the script is not hidden.
- **The microphone and camera dot** on the Dynamic Island reads the names of the apps using
  them from Windows' own list. It does not listen, look or keep anything.
- **The log** is there to help with problems. It stays on your computer. If you report a
  problem, you see the report before you copy it, and you decide whether to send it.

Screenshots and recordings are saved only in the folder you choose.

If you use "Find a screenshot by its text", Islet reads the pictures in your screenshot folders on
this computer, only while that window is open. What they say is kept encrypted for your Windows
account, is not in a backup, and one button in that window deletes it.

## Deleting it

Uninstalling Islet leaves your settings and lists in place, so that they are still there if
you install it again. To remove them too, delete the folder `%APPDATA%\Islet`.

## More detail

[What Islet does with your network and your data](docs/PRIVACY-AND-NETWORK.md) says exactly
what is sent, when and by which part. The code is public, so anybody can check it.
