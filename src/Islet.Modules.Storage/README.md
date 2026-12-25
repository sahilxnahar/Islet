# Storage and memory

What is using the disk, and what is using the memory, each as a map you can click into and as a list beside
it. Off by default, because it can move files away, and because Upkeep already covers clearing out.

Switched on, it does nothing by itself: no watcher, no index, no timer. A drive is looked at when a button is
pressed, and the memory page reads only while it can be seen.

**Not the same as Upkeep's Disk space page.** That one measures a fixed list of known places, such as caches, build
output and what removed apps left behind, and can clear some of them. This one answers "where did it all go?" for any drive or
folder, knows nothing about what is safe to clear, and points there for that. The two figures for one folder can
differ: Upkeep adds up how long the files are, and this what they take on the disk, with hard links counted once.

---

## The disk

Choose a drive or a folder and press **Look at it**. The map and the list fill while it works, it can be
stopped, and what was found until then stays. Five ways to look at the result: folder by folder, the largest
files, the largest folders, files not touched for long, and by kind.

**Nothing about your files is kept.** The result is in memory only, and is let go of when the window is
closed or the feature is switched off. There is no data file, and the log never has a name in it.

### What it counts

What a file *takes on the disk*, not how long it is.

| | What happens |
| --- | --- |
| Links and junctions | Counted as links and never followed. What they point to is counted where it really is, so nothing is counted twice and nothing goes round in a circle. A folder that *you* choose may be a link: that one is followed |
| Files with more than one name (hard links) | Counted once, in the folder where it was met first. The page says how much more it would seem to be otherwise: in Windows' own folder, nine gigabytes |
| Compressed files, and files with empty stretches | What they take. For Windows' newer compression a listing says zero, so those are asked for one by one |
| Files kept only in OneDrive | Nothing here, and said separately. Every size is in the folder's listing, so no file is ever opened, and nothing can be downloaded. A folder whose *list* is only online is left alone |
| Folders Windows does not let Islet into | Counted, marked "not known" and never shown as empty. A folder with one inside says so |
| Very long paths, odd names | Read as they are |

**It will not agree with Windows to the byte**, and says by how much and why. In no folder are: the table NTFS
keeps of all files (asked for, and shown), restore points and other folders only Windows may open, second streams of
files, and the lists of folders themselves. For a file with several names, Windows only corrects the listing
of the name that was used last, so the size there may be an old one.

Only the biggest files keep their name in memory, up to 30,000. The rest are a sum in their folder.
"Largest", "not touched" and "by kind" choose from the named ones; the sums by kind have all of them.

"Not touched" is the latest of made, changed and opened. Windows notes the opening of a file only roughly,
and on some PCs not at all, so a file may have been used more recently than it says, and the page says "as far as Windows
noted it".

### Moving something to the Recycle Bin

It is looked through again first, and the question has its name, its size, how many files are in it and that
the room only comes back when the bin is emptied. After the answer it is looked through once more, since
minutes may lie between. If it has grown by then, nothing is moved.

There is no way to delete in this module. The checks fail if somebody adds one. Before it goes, Windows
says whether it is about to recycle or to delete, and the second is refused.

It refuses:

- Windows' folders, Program Files, ProgramData, AppData, and whatever is marked as the system's;
- a whole drive, the whole user folder and what that is in, and Desktop, Documents, Downloads and the like themselves
  (not what is in them);
- other accounts' folders;
- where a program says it is installed, and any folder above that;
- links, and anything whose path leads somewhere else than when it was looked at;
- anything with files in it that are only online: deleting them here deletes them there, and frees nothing;
- a folder with parts nobody could look at, since nobody could say what would go;
- what is too big for the Recycle Bin, or would push older things out of it, or has names too long for it;
- drives with no Recycle Bin, or with one that is set to delete at once.

---

## The memory

Every program with all its processes as one, and everything else as well, so that **the map is all of the
memory and its parts add up to the whole**.

**The figure** is each process's *private working set*: memory that is in use now and by that process
alone. It is what Task Manager shows. The other usual figure, the working set, has shared memory in it, and
adding that up over a browser's thirty processes counts the same memory thirty times. On the PC this was
written on, it adds up to more than there is.

| Part | What it is |
| --- | --- |
| Programs | The sum of the above |
| Windows itself, and what is shared | **The rest**: all that is in use, less the other parts. Windows does not let an ordinary program list it bit by bit, and the page says that it is the rest |
| Compressed memory | What Windows has squeezed together instead of writing it to the disk. It belongs to programs, but Windows does not say to which |
| Files kept ready | The cache. Given up the moment something needs the room |
| Free | Not used for anything |

Processes that run the same file are one program. Two kinds only ever work for another and count with it: the
browser parts apps show their pages with, and the window behind a command line. A parent must be older than
its child for that, because Windows uses process numbers again.

**Ask it to close** is what the X on its windows does, so the program can still ask about unsaved work. A
program with a question open is not asked, since that would go past the question. There is nothing here that
ends a process, and **no button to free memory**: see *Why there is no RAM cleaner* in
[Upkeep](../Islet.Modules.Upkeep/README.md). The page gives the same reason.

---

## The map

The division is the "squarified" one of Bruls, Huizing and van Wijk, which keeps the pieces near square so
that they can be compared and labelled. It is one drawing and holds no controls.

It is for the eye and the mouse. The keyboard and a screen reader have the list, which has the same things in
it and can do the same: arrow keys, Enter to go in, Backspace to go back out. Colour carries no meaning that
the words do not: folders and programs are in the theme's colour, and the rest is plain.

## What it costs

Measured on one laptop with an SSD, 16 GB and twelve threads, with two threads looking.

| | |
| --- | --- |
| Windows' own folder, 146,000 names in 41,000 folders | 1.2 s, once Windows has it in memory; 3 to 7 s the first time |
| The whole drive, 526,000 names in 115,000 folders | 5.5 s |
| Memory while looking, at the highest | 55 to 70 MB more than before |
| Memory with the result of the whole drive | 19 MB |
| After closing the window | Back to within a few megabytes, and no more after the fourth time than after the first |
| The memory page while it is looked at | About 60 ms of processor every two seconds, 3% of one thread. Nothing when it is not |

More than two threads is a little faster and takes more of the PC from whoever is using it.

## Checks

`run-checks.ps1`. The parts only a real PC can answer are in `harness\` and are run by hand:

    dotnet run --project harness -c Release -- scan C:\Windows
    dotnet run --project harness -c Release -- page C:\Windows
    dotnet run --project harness -c Release -- memory
    dotnet run --project harness -c Release -- cost
    dotnet run --project harness -c Release -- bin
    dotnet run --project harness -c Release -- cloud
    dotnet run --project harness -c Release -- pictures FOLDER

They print sizes and counts, and never a name.
