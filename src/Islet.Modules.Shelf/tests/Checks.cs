// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Text;
using Islet.Modules.Shelf;

namespace Islet.Modules.Shelf.Tests;

/// <summary>
/// Headless checks for the shelf and the scratchpad.
///
/// Same shape as tests\Checks.cs in Islet.Core and in the Display module: a console
/// program, no framework, no packages. No window is opened, nothing is written to
/// %APPDATA% and nothing goes near the network — every file these checks touch is
/// inside a throwaway folder under %TEMP%, which is deleted again. Safe to run
/// while Islet is live.
///
/// Two of them are worth more than the rest.
///
/// <list type="bullet">
/// <item><description>
/// <b>Clearing the shelf must not touch a single file.</b> It is the one bug in
/// this module that would cost somebody their work rather than their time, so it is
/// checked against real files on disk with real contents, not against a mock.
/// </description></item>
/// <item><description>
/// <b>A scratchpad write killed half way must leave the previous note whole.</b>
/// That is checked by actually killing a process: this program re-runs itself with
/// an argument that makes the child write the temporary file and then shoot itself
/// before the move. Nothing short of a real kill proves it.
/// </description></item>
/// </list>
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    /// <summary>The argument that turns this program into the victim of its own check.</summary>
    private const string KillSwitch = "--die-mid-write";

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        // The child half of the atomic-write check. It writes the temporary file
        // and then kills itself before the move, which is the worst moment a crash
        // could possibly pick.
        if (args is [KillSwitch, var victimPath, var victimText]) return DieMidWrite(victimPath, victimText);

        var root = Path.Combine(Path.GetTempPath(), "islet-shelf-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        // Opt in, because unlike everything else here it reaches into the live
        // shell, really moves files about and can put a progress window up.
        var shellDrop = args.Contains("--shell-drop", StringComparer.Ordinal);

        try
        {
            if (shellDrop) ShellDropChecks(root);

            NormalisationChecks();
            PersistenceChecks(root);
            MissingFileChecks(root);
            DropEffectChecks();
            DuplicateChecks(root);
            ClearTouchesNothingChecks(root);
            DebounceChecks(root);
            AtomicWriteChecks(root);
            KilledMidWriteCheck(root);
            LongLineChecks(root);
            WordCountChecks();
        }
        finally
        {
            TryDelete(root);
        }

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    private static void NormalisationChecks()
    {
        Section("Turning a dropped path into the one form the shelf stores");

        Eq("a plain path is left alone", @"C:\work\a.txt", ShelfItem.Normalise(@"C:\work\a.txt"));
        Eq("quotes come off", @"C:\work\a.txt", ShelfItem.Normalise("\"C:\\work\\a.txt\""));
        Eq("whitespace comes off", @"C:\work\a.txt", ShelfItem.Normalise("  C:\\work\\a.txt  "));
        Eq("a trailing separator comes off", @"C:\work", ShelfItem.Normalise(@"C:\work\"));
        Eq("a forward separator is normalised", @"C:\work\a.txt", ShelfItem.Normalise("C:/work/a.txt"));
        Eq("dot segments are resolved", @"C:\work\a.txt", ShelfItem.Normalise(@"C:\work\sub\..\a.txt"));

        // A drive root keeps its separator: "C:" alone means the current directory
        // on C: to Windows, which is somewhere else entirely.
        Eq("a drive root keeps its separator", @"C:\", ShelfItem.Normalise(@"C:\"));

        Check("null is not a path", ShelfItem.Normalise(null) is null);
        Check("empty is not a path", ShelfItem.Normalise("") is null);
        Check("whitespace is not a path", ShelfItem.Normalise("   ") is null);
        Check("a name with an illegal character is not a path",
            ShelfItem.Normalise("C:\\work\\a\0b.txt") is null);

        var item = new ShelfItem(@"C:\work\reports\q3.pdf", DateTime.UnixEpoch);
        Eq("the name is the file name", "q3.pdf", item.Name);
        Eq("the folder is where it came from", @"C:\work\reports", item.Folder);
    }

    private static void PersistenceChecks(string root)
    {
        Section("Surviving a restart");

        var dir = Fresh(root, "persist");
        var a = Write(dir, "one.txt", "one");
        var b = Write(dir, "two.txt", "two");

        var store = new ShelfStore(dir);
        store.Load();
        Eq("a shelf with no file starts empty", 0, store.Count);

        store.Add([a, b]);
        store.Save();

        Check("shelf.json was written", File.Exists(Path.Combine(dir, "shelf.json")));
        Check("no temporary file was left behind", !File.Exists(Path.Combine(dir, "shelf.json.tmp")));

        // The restart: a second store, reading the same folder, knowing nothing.
        var reopened = new ShelfStore(dir);
        reopened.Load();

        Eq("both items came back", 2, reopened.Count);
        Eq("in the order they were dropped on", a, reopened.Items[0].Path);
        Eq("and the second as well", b, reopened.Items[1].Path);
        Check("both still exist", reopened.Items.All(i => i.Exists));

        // Paths, not copies. Nothing the shelf wrote may be big, and nothing may
        // have appeared beside the files it points at.
        var json = File.ReadAllText(Path.Combine(dir, "shelf.json"));
        Check("the saved file holds paths, not contents", json.Contains("one.txt", StringComparison.Ordinal));
        Check("and not the file's contents", !json.Contains("\"one\"", StringComparison.Ordinal));
        Eq("no copies were made", 2, Directory.GetFiles(dir).Length - 1);

        // A corrupt, empty or absent file must leave an empty shelf, not an
        // exception on the way to drawing a window.
        File.WriteAllText(Path.Combine(dir, "shelf.json"), "{ this is not json");
        var corrupt = new ShelfStore(dir);
        corrupt.Load();
        Eq("a corrupt file leaves an empty shelf", 0, corrupt.Count);

        File.WriteAllText(Path.Combine(dir, "shelf.json"), "");
        var empty = new ShelfStore(dir);
        empty.Load();
        Eq("an empty file leaves an empty shelf", 0, empty.Count);

        File.WriteAllText(Path.Combine(dir, "shelf.json"),
            """{"version":99,"items":[{"path":"C:\\x\\y.txt","addedUtc":"2026-01-01T00:00:00Z","somethingNew":1}]}""");
        var newer = new ShelfStore(dir);
        newer.Load();
        Eq("a newer file is read as far as it can be", 1, newer.Count);
    }

    private static void MissingFileChecks(string root)
    {
        Section("A file deleted or renamed while it sat on the shelf");

        var dir = Fresh(root, "missing");
        var kept = Write(dir, "kept.txt", "still here");
        var doomed = Write(dir, "doomed.txt", "not for long");
        var renamed = Write(dir, "before.txt", "same bytes, new name");

        var store = new ShelfStore(dir);
        store.Add([kept, doomed, renamed]);
        store.Save();

        File.Delete(doomed);
        File.Move(renamed, Path.Combine(dir, "after.txt"));

        var reopened = new ShelfStore(dir);
        reopened.Load();

        Eq("all three are still listed", 3, reopened.Count);
        Check("the one still there reads as present", reopened.Items[0].Exists);
        Check("the deleted one reads as missing", !reopened.Items[1].Exists);
        Check("the renamed one reads as missing", !reopened.Items[2].Exists);

        // Asking about a path that cannot even be looked at must answer, not throw.
        var unreachable = new ShelfItem(@"Z:\no-such-drive\nothing.txt", DateTime.UnixEpoch);
        Check("a path on a drive that is not there reads as missing", !unreachable.Exists);
        Check("and does not claim to be a folder", !unreachable.IsDirectory);

        var longName = new ShelfItem(@"C:\" + new string('x', 400) + @"\y.txt", DateTime.UnixEpoch);
        Check("an absurdly long path reads as missing rather than throwing", !longName.Exists);

        // RemoveMissing is only for after a move out, and only takes what has
        // genuinely gone: a file still on disk is never dropped by it.
        var removed = reopened.RemoveMissing([kept, doomed]);
        Eq("only the gone one is taken off", 1, removed);
        Eq("two are left", 2, reopened.Count);
        Check("the one still on disk stayed", reopened.Contains(kept));
        Check("the file itself is untouched", File.Exists(kept));

        // A folder counts as a thing the shelf can hold.
        var folder = Path.Combine(dir, "a folder");
        Directory.CreateDirectory(folder);
        var withFolder = new ShelfStore(dir);
        withFolder.Add([folder]);
        Check("a folder can go on the shelf", withFolder.Items[0].Exists);
        Check("and knows it is one", withFolder.Items[0].IsDirectory);
    }

    /// <summary>
    /// What the shelf tells the source of a drag hovering over it.
    ///
    /// The one rule with teeth: never Move. A source told Move deletes its
    /// originals once the drop is done, and the shelf has only taken a note of
    /// where they were.
    /// </summary>
    private static void DropEffectChecks()
    {
        Section("What a drag over the shelf is told");

        const DragDropEffects all = DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;

        Eq("a drag from Explorer is offered Link", DragDropEffects.Link,
            ShelfWindow.EffectForDrop(true, all));

        Eq("a source that will not link is offered Copy", DragDropEffects.Copy,
            ShelfWindow.EffectForDrop(true, DragDropEffects.Copy | DragDropEffects.Move));

        Eq("a source offering only Link gets Link", DragDropEffects.Link,
            ShelfWindow.EffectForDrop(true, DragDropEffects.Link));

        // The whole point. However the source phrases it, the answer is never the
        // one that makes it delete anything.
        Eq("a source offering only Move is refused", DragDropEffects.None,
            ShelfWindow.EffectForDrop(true, DragDropEffects.Move));

        Eq("a source offering nothing is refused", DragDropEffects.None,
            ShelfWindow.EffectForDrop(true, DragDropEffects.None));

        Eq("a drag carrying no files is refused", DragDropEffects.None,
            ShelfWindow.EffectForDrop(false, all));

        var everyCombination = new[]
        {
            DragDropEffects.None, DragDropEffects.Copy, DragDropEffects.Move, DragDropEffects.Link,
            DragDropEffects.Copy | DragDropEffects.Move,
            DragDropEffects.Copy | DragDropEffects.Link,
            DragDropEffects.Move | DragDropEffects.Link,
            all, DragDropEffects.All, DragDropEffects.Scroll,
        };

        var everSaysMove = everyCombination.Any(allowed =>
            ShelfWindow.EffectForDrop(true, allowed).HasFlag(DragDropEffects.Move) ||
            ShelfWindow.EffectForDrop(false, allowed).HasFlag(DragDropEffects.Move));

        Check("no combination of allowed effects ever gets Move back", !everSaysMove);

        // The payload a drag out hands over is a plain file drop and nothing else.
        var payload = ShelfWindow.BuildDropData([@"C:\work\a.txt", @"C:\work\b.txt"]);
        Check("the drag-out payload is a FileDrop", payload.GetDataPresent(DataFormats.FileDrop));
        Eq("carrying both paths", 2, (payload.GetData(DataFormats.FileDrop) as string[])?.Length ?? 0);
    }

    private static void DuplicateChecks(string root)
    {
        Section("The same path added twice");

        var dir = Fresh(root, "duplicates");
        var file = Write(dir, "once.txt", "once");

        var store = new ShelfStore(dir);

        Eq("the first add takes it", 1, store.Add([file]));
        Eq("the second add takes nothing", 0, store.Add([file]));
        Eq("one entry", 1, store.Count);

        // Windows paths are case-insensitive, and the same file reached by a
        // different spelling is the same file.
        Eq("a different case is the same path", 0, store.Add([file.ToUpperInvariant()]));
        Eq("a trailing separator is the same path", 0, store.Add([file + Path.DirectorySeparatorChar]));
        Eq("a forward separator is the same path", 0, store.Add([file.Replace('\\', '/')]));
        Eq("a dot segment is the same path", 0,
            store.Add([Path.Combine(dir, "sub", "..", "once.txt")]));
        Eq("still one entry", 1, store.Count);

        // A drop that is partly new: the new ones land, the duplicates do not.
        var second = Write(dir, "twice.txt", "twice");
        Eq("one of two is new", 1, store.Add([file, second]));
        Eq("two entries", 2, store.Count);

        // A duplicate written into the file by hand is collapsed on load rather
        // than coming back as two rows.
        File.WriteAllText(Path.Combine(dir, "shelf.json"),
            $$"""
            {"version":1,"items":[
              {"path":{{Quote(file)}},"addedUtc":"2026-01-01T00:00:00Z"},
              {"path":{{Quote(file.ToUpperInvariant())}},"addedUtc":"2026-01-02T00:00:00Z"}]}
            """);

        var reopened = new ShelfStore(dir);
        reopened.Load();
        Eq("a duplicate in the file is collapsed on load", 1, reopened.Count);
    }

    private static void ClearTouchesNothingChecks(string root)
    {
        Section("Clearing the shelf must never touch the files");

        var dir = Fresh(root, "clear");

        // Real files with real contents, and a folder with a file inside it. If
        // Clear ever grows a File.Delete, this is what catches it.
        var paths = new List<string>();
        var contents = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < 5; i++)
        {
            var text = $"file {i} contents, {Guid.NewGuid()}";
            var path = Write(dir, $"keep-{i}.txt", text);
            paths.Add(path);
            contents[path] = text;
        }

        var folder = Path.Combine(dir, "keep-folder");
        Directory.CreateDirectory(folder);
        var inside = Path.Combine(folder, "inside.txt");
        File.WriteAllText(inside, "inside the folder");
        paths.Add(folder);

        var store = new ShelfStore(dir);
        Eq("everything went on the shelf", 6, store.Add(paths));
        store.Save();

        store.Clear();
        store.Save();

        Eq("the shelf is empty", 0, store.Count);

        var allThere = true;
        var allUnchanged = true;
        foreach (var (path, text) in contents)
        {
            if (!File.Exists(path)) allThere = false;
            else if (!string.Equals(File.ReadAllText(path), text, StringComparison.Ordinal)) allUnchanged = false;
        }

        Check("every file is still on disk", allThere);
        Check("every file still has its contents", allUnchanged);
        Check("the folder is still there", Directory.Exists(folder));
        Check("and what was inside it", File.Exists(inside));
        Eq("nothing was added or removed from the folder", 1, Directory.GetFileSystemEntries(folder).Length);

        // Removing one row, and reloading an emptied shelf, are the other two ways
        // in and neither may touch a file either.
        var again = new ShelfStore(dir);
        again.Add(paths);
        again.Remove(paths[0]);
        Check("removing a row leaves the file alone", File.Exists(paths[0]));

        var reopened = new ShelfStore(dir);
        reopened.Load();
        Eq("the emptied shelf stayed empty across a restart", 0, reopened.Count);
        Eq("and the files are all still there", 5, Directory.GetFiles(dir, "keep-*.txt").Length);
    }

    private static void DebounceChecks(string root)
    {
        Section("The scratchpad debounce");

        var dir = Fresh(root, "debounce");
        var pad = new ScratchpadBuffer(dir);
        pad.Load();

        Eq("a scratchpad with no file starts empty", "", pad.Text);
        Check("and is not waiting to write anything", !pad.IsDirty);
        Check("a tick on a clean buffer writes nothing", !pad.Tick(At(0)));

        pad.Set("h", At(0));
        Check("typing makes it dirty", pad.IsDirty);
        Check("nothing is written straight away", !pad.Tick(At(0)));
        Check("nor a second later", !pad.Tick(At(1.0)));

        // Typing again pushes the write out: the delay is since the last keystroke,
        // not since the first.
        pad.Set("he", At(1.0));
        Check("still nothing at 2.0s, because typing restarted the clock", !pad.Tick(At(2.0)));
        Check("still nothing at 2.4s", !pad.Tick(At(2.4)));
        Check("written at 2.5s, a second and a half after the last keystroke", pad.Tick(At(2.5)));
        Check("and it is clean afterwards", !pad.IsDirty);
        Eq("one write, not one per keystroke", 1, pad.Writes);
        Eq("what reached the disk is what was typed", "he",
            File.ReadAllText(Path.Combine(dir, "scratchpad.txt")));

        Check("a tick after the write does nothing", !pad.Tick(At(9)));
        Eq("still one write", 1, pad.Writes);

        // Text that did not change is not a change. WPF raises TextChanged for
        // things that leave the text alone, and each one would otherwise push the
        // write further away for ever.
        pad.Set("he", At(10));
        Check("setting the same text does not make it dirty", !pad.IsDirty);

        // Someone typing steadily never stops for a second and a half. The ceiling
        // is what stops their note never being written at all.
        var steady = new ScratchpadBuffer(Fresh(root, "steady"));
        steady.Load();
        for (var i = 0; i < 100; i++)
        {
            steady.Set(new string('x', i + 1), At(i * 0.2));
            steady.Tick(At(i * 0.2));
        }

        Check("a steady typist's note is written despite never pausing", steady.Writes > 0);
        Check("but not once per keystroke", steady.Writes < 10);

        // Closing the window writes whatever is left, debounce or no debounce.
        var closing = new ScratchpadBuffer(Fresh(root, "closing"));
        closing.Load();
        closing.Set("half a thought", At(0));
        Check("flush writes immediately", closing.Flush());
        Check("and leaves nothing dirty", !closing.IsDirty);
        Check("a second flush does nothing", !closing.Flush());

        // A restart brings the note back.
        var reopened = new ScratchpadBuffer(dir);
        reopened.Load();
        Eq("the note survived a restart", "he", reopened.Text);
    }

    private static void AtomicWriteChecks(string root)
    {
        Section("The scratchpad write");

        var dir = Fresh(root, "atomic");
        var path = Path.Combine(dir, "scratchpad.txt");

        Check("a first write succeeds", ScratchpadFile.Write(path, "first"));
        Eq("and reads back", "first", ScratchpadFile.Read(path));
        Check("no temporary file is left behind", !File.Exists(path + ".tmp"));

        Check("a second write succeeds", ScratchpadFile.Write(path, "second"));
        Eq("and replaced the first", "second", ScratchpadFile.Read(path));

        Eq("an empty note is a legitimate note", true, ScratchpadFile.Write(path, ""));
        Eq("and reads back empty", "", ScratchpadFile.Read(path));

        Check("reading a file that is not there gives empty, not an exception",
            ScratchpadFile.Read(Path.Combine(dir, "nothing-here.txt")).Length == 0);

        // No byte-order mark: the file is meant to be readable by everything.
        ScratchpadFile.Write(path, "plain");
        var bytes = File.ReadAllBytes(path);
        Check("the file has no byte-order mark",
            bytes.Length >= 3 && !(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF));

        // Text that would be mangled by a careless encoding choice.
        const string awkward = "em—dash, café, ✓, 日本語, and a tab\there\r\nplus a CRLF";
        ScratchpadFile.Write(path, awkward);
        Eq("awkward text survives the round trip", awkward, ScratchpadFile.Read(path));

        // A leftover temporary file from an earlier crash must not be mistaken for
        // the note, and must not stop the next write.
        File.WriteAllText(path + ".tmp", "garbage from a crash");
        Eq("a leftover temp file is not the note", awkward, ScratchpadFile.Read(path));
        Check("and the next write still succeeds", ScratchpadFile.Write(path, "after the crash"));
        Eq("replacing it", "after the crash", ScratchpadFile.Read(path));
        Check("and clearing it away", !File.Exists(path + ".tmp"));
    }

    private static void KilledMidWriteCheck(string root)
    {
        Section("A write killed half way through");

        var dir = Fresh(root, "killed");
        var path = Path.Combine(dir, "scratchpad.txt");

        const string before = "the note the user would be very cross to lose";
        const string during = "the half-written replacement";

        ScratchpadFile.Write(path, before);

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            Check("the checks can re-run themselves (skipped: no process path)", false);
            return;
        }

        using var child = Process.Start(new ProcessStartInfo(exe)
        {
            ArgumentList = { KillSwitch, path, during },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });

        if (child is null)
        {
            Check("the child process started", false);
            return;
        }

        child.WaitForExit(30_000);

        Check("the child really did die", child.HasExited && child.ExitCode != 0);

        // The point of the whole exercise.
        Eq("the previous note is intact", before, File.ReadAllText(path));
        Check("it is not empty", File.ReadAllText(path).Length > 0);
        Check("it is not the half-written text",
            !File.ReadAllText(path).Contains(during, StringComparison.Ordinal));

        // The child got as far as writing the temp file, which is what makes this a
        // check of the atomic write rather than of a process that died early.
        Check("the child had written the temporary file before it died", File.Exists(path + ".tmp"));
        Eq("and the temporary file holds the new text", during, File.ReadAllText(path + ".tmp"));

        // Recovery: the next write succeeds and clears the wreckage.
        Check("the next write succeeds", ScratchpadFile.Write(path, "recovered"));
        Eq("with the new text", "recovered", ScratchpadFile.Read(path));
        Check("and no temporary file left", !File.Exists(path + ".tmp"));
    }

    /// <summary>
    /// The child half. Writes the temporary file, then kills this process before
    /// the move. Nothing returns from here.
    /// </summary>
    private static int DieMidWrite(string path, string text)
    {
        ScratchpadFile.Write(path, text, () =>
        {
            using var self = Process.GetCurrentProcess();
            self.Kill();

            // Kill is asynchronous. Without this the move can happen anyway, which
            // would make the check pass for the wrong reason.
            Thread.Sleep(30_000);
        });

        return 0;
    }

    /// <summary>
    /// The drag out, against Explorer's own drop handler for a folder.
    ///
    /// Not a simulation: <c>SHBindToObject</c> asking a folder for IDropTarget
    /// hands back the object the shell uses for a real drop into one of its
    /// windows, and the payload is the one <c>ShelfWindow.BuildDropData</c> builds
    /// for a real drag. So this is the whole claim in one place — that what the
    /// shelf hands out is an ordinary file drop, moved or copied by Windows
    /// according to what the target asks for, with no file operation of the
    /// shelf's own anywhere in it.
    /// </summary>
    private static void ShellDropChecks(string root)
    {
        Section("Dragging out, through Explorer's own drop handler");

        // A move, which is what dropping into a folder on the same volume does.
        var from = Fresh(root, "drag-out-move");
        var to = Fresh(root, "drag-out-move-dest");

        var a = Write(from, "quarterly-report.txt", "report contents");
        var b = Write(from, "budget.csv", "budget,contents");

        // The shelf holds them, and holding them costs nothing on disk.
        var store = new ShelfStore(from);
        store.Add([a, b]);
        store.Save();

        var moved = ShellDrop.Drop([a, b], to, 2);
        if (moved.Note.Length > 0) Console.WriteLine($"  note: {moved.Note}");

        Check("the files arrived in the destination", moved.Arrived);
        Check("and left the folders they came from", moved.SourceGone);
        Eq("the first file's contents came with it", "report contents",
            SafeRead(Path.Combine(to, "quarterly-report.txt")));
        Eq("and the second's", "budget,contents", SafeRead(Path.Combine(to, "budget.csv")));
        Check("nothing was left behind in the source", !File.Exists(a) && !File.Exists(b));

        // Exactly one of each file exists afterwards — a move, not a copy.
        Eq("one copy of each file exists, not two", 2,
            Directory.GetFiles(from).Length + Directory.GetFiles(to).Length - 1);

        // The shelf then shows them as missing, and only a Move takes them off.
        var afterMove = new ShelfStore(from);
        afterMove.Load();
        Eq("both are still listed until the drag reports a move", 2, afterMove.Count);
        Check("and both read as missing", afterMove.Items.All(i => !i.Exists));
        Eq("a move takes both off", 2, afterMove.RemoveMissing([a, b]));

        // A copy, which is what dropping across a volume or holding Ctrl does.
        var copyFrom = Fresh(root, "drag-out-copy");
        var copyTo = Fresh(root, "drag-out-copy-dest");
        var c = Write(copyFrom, "notes.txt", "meeting notes");

        var copied = ShellDrop.Drop([c], copyTo, 1);
        if (copied.Note.Length > 0) Console.WriteLine($"  note: {copied.Note}");

        Check("the copy arrived", copied.Arrived);
        Check("and the original is still where it was", File.Exists(c));
        Eq("with its contents", "meeting notes", SafeRead(Path.Combine(copyTo, "notes.txt")));

        // A copy leaves the shelf alone, because nothing went missing.
        var afterCopy = new ShelfStore(copyFrom);
        afterCopy.Add([c]);
        Eq("a copy takes nothing off the shelf", 0, afterCopy.RemoveMissing([c]));
        Eq("the row is still there", 1, afterCopy.Count);
    }

    private static string SafeRead(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : "<not there>";
        }
        catch (IOException ex)
        {
            return "<" + ex.Message + ">";
        }
    }

    private static void LongLineChecks(string root)
    {
        Section("A buffer with a very long line");

        var dir = Fresh(root, "longline");
        var path = Path.Combine(dir, "scratchpad.txt");

        // Two million characters on one line, with no newline anywhere in it.
        var line = string.Create(2_000_000, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = (char)('a' + (i % 26));
        });

        var started = Stopwatch.StartNew();
        Check("a two-million-character line writes", ScratchpadFile.Write(path, line));
        var back = ScratchpadFile.Read(path);
        started.Stop();

        Eq("it reads back the same length", line.Length, back.Length);
        Check("and the same text", string.Equals(line, back, StringComparison.Ordinal));
        Check($"in a reasonable time ({started.ElapsedMilliseconds} ms)", started.ElapsedMilliseconds < 10_000);

        Eq("the longest line is the whole thing", line.Length, ScratchpadBuffer.LongestLine(line));
        Eq("one unbroken run of letters is one word", 1, ScratchpadBuffer.CountWords(line));

        // The buffer handles it too, debounce and all.
        var pad = new ScratchpadBuffer(dir);
        pad.Load();
        Eq("the buffer loaded the long line", line.Length, pad.Text.Length);

        pad.Set(line + "\nand a short second line", At(0));
        Check("it is written on the next due tick", pad.Tick(At(2)));
        Eq("the longest line is still the long one", line.Length,
            ScratchpadBuffer.LongestLine(pad.Text));

        var reopened = new ScratchpadBuffer(dir);
        reopened.Load();
        Eq("and it survived the restart", line.Length + 24, reopened.Text.Length);

        // Mixed line endings, which is what a paste from anywhere gives you.
        Eq("CRLF does not count towards a line's length", 3,
            ScratchpadBuffer.LongestLine("ab\r\nabc\r\na"));
        Eq("a trailing line counts", 5, ScratchpadBuffer.LongestLine("ab\nabcde"));
        Eq("an empty buffer has no lines", 0, ScratchpadBuffer.LongestLine(""));
    }

    private static void WordCountChecks()
    {
        Section("Counting words");

        Eq("nothing is no words", 0, ScratchpadBuffer.CountWords(""));
        Eq("null is no words", 0, ScratchpadBuffer.CountWords(null));
        Eq("whitespace alone is no words", 0, ScratchpadBuffer.CountWords("  \t\r\n  "));
        Eq("one word", 1, ScratchpadBuffer.CountWords("hello"));
        Eq("one word with space around it", 1, ScratchpadBuffer.CountWords("   hello   "));
        Eq("two words", 2, ScratchpadBuffer.CountWords("hello there"));
        Eq("double spaces are not words", 2, ScratchpadBuffer.CountWords("hello    there"));
        Eq("newlines separate words", 3, ScratchpadBuffer.CountWords("one\ntwo\r\nthree"));
        Eq("tabs separate words", 2, ScratchpadBuffer.CountWords("one\ttwo"));
        Eq("punctuation does not", 3, ScratchpadBuffer.CountWords("one, two; three."));
        Eq("a hyphenated word is one", 1, ScratchpadBuffer.CountWords("well-meaning"));
    }

    // ---- helpers ------------------------------------------------------

    /// <summary>A fixed clock, so the debounce checks have no timing in them at all.</summary>
    private static DateTime At(double seconds) =>
        new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);

    private static string Fresh(string root, string name)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string Write(string directory, string name, string text)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Quote(string path) =>
        "\"" + path.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"";

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"  (could not delete {path}: {ex.Message})");
        }
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {Short(expected)}, got {Short(actual)}");
        }
    }

    /// <summary>
    /// Keeps a failure readable when the value under test is two million
    /// characters long.
    /// </summary>
    private static string Short<T>(T value)
    {
        var text = value?.ToString() ?? "null";
        return text.Length <= 80 ? text : text[..77] + "...";
    }
}
