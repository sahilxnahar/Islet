// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Storage.Tests;

/// <summary>The scanner, on pretend trees with everything in them that is easy to count wrong.</summary>
internal static partial class Checks
{
    private static void SumChecks()
    {
        var box = Box();
        Make(box, "top.txt", 3);
        Make(box, @"a\one.mp4", 5);
        Make(box, @"a\b\two.zip", 7);
        Make(box, @"a\b\three.zip", 1);
        Make(box, @"c\four.jpg", 2);
        Directory.CreateDirectory(Path.Combine(box, "empty"));
        foreach (var workers in new[] { 1, 2, 4 })
        {
            using var scan = Scan(box, workers);
            var tally = scan.Tree.Tally;
            Is($"with {workers} at work: how much, how many files, how many folders", (scan.State, tally.Size, tally.Files, tally.Folders), (ScanState.Done, 18L * Block, 5, 4));
        }

        using var again = Scan(box);
        var tree = again.Tree;
        Is("a folder has what is below it as well", (In(tree, "a").Size, In(tree, "a").Files), (13L * Block, 3));
        var here = tree.Look(0);
        Is("the biggest first", string.Join(" ", here.Folders.Select(static f => f.Name)), "a c empty");
        Is("its own files by name", (here.Files.Single().Name, here.Files.Single().Size, here.RestCount, here.Rest), ("top.txt", 3L * Block, 0, 0L));
        Is("an empty folder is empty and was looked at", (In(tree, "empty").Size, In(tree, "empty").State), (0L, FolderState.Read));
        var b = tree.FoldersIn(In(tree, "a").Id).Single();
        Is("the way there and its path", (string.Join(">", tree.WayTo(b.Id).Skip(1).Select(static w => w.Name)), tree.PathOf(b.Id)), ("a>b", Path.Combine(box, "a", "b")));
        Is("nothing was made up", (tree.Tally.Links, tree.Tally.Refused, tree.Tally.SecondNames, tree.Tally.OnlineFiles, tree.Tally.SqueezedBy), (0, 0, 0, 0, 0L));

        using var gone = Scan(Path.Combine(box, "never was"));
        Is("one that is not there is nothing, and not a refusal", (gone.State, gone.Tree.Tally.Size, gone.Tree.Tally.Refused), (ScanState.Done, 0L, 0));
    }

    private static void LinkChecks()
    {
        var (box, elsewhere) = (Box(), Box());
        Make(elsewhere, @"big\film.mp4", 20);
        Make(box, @"real\one.bin", 2);
        Junction(Path.Combine(box, "out"), elsewhere);
        Junction(Path.Combine(box, @"real\round"), box);
        Check("the junctions were made", Directory.Exists(Path.Combine(box, @"out\big")) && Directory.Exists(Path.Combine(box, @"real\round\real")));

        using var scan = Scan(box);
        var tally = scan.Tree.Tally;
        Is("a junction out and one in a circle are counted and not followed", (scan.State, tally.Links, tally.Size, tally.Files, tally.Folders), (ScanState.Done, 2, 2L * Block, 1, 1));
        Is("and are not in the list as folders", string.Join(" ", scan.Tree.FoldersIn(0).Select(static f => f.Name)), "real");

        using var both = Scan(Folder);
        Is("with the other place in the same scan it is counted there, once", (Below(both.Tree, box).Size, Below(both.Tree, elsewhere).Size), (2L * Block, 20L * Block));

        Is("a link somebody chose leads where it goes", Disk.RealPath(Path.Combine(box, "out")), elsewhere);
        Check("Windows' other links are links, and OneDrive's and compression's marks are not",
            Disk.IsLinkTag(0xA000000C) && Disk.IsLinkTag(0xA0000003) && !Disk.IsLinkTag(0x9000601A) && !Disk.IsLinkTag(0x80000017) && !Disk.IsLinkTag(0x80000013));

        try
        {
            File.CreateSymbolicLink(Path.Combine(box, "shortcut.bin"), Path.Combine(elsewhere, @"big\film.mp4"));
            Directory.CreateSymbolicLink(Path.Combine(box, "sideways"), elsewhere);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Skip("symbolic links, which Windows lets only an administrator or a developer make");
            return;
        }

        using var more = Scan(box);
        Is("symbolic links to a file and to a folder, the same", (more.Tree.Tally.Links, more.Tree.Tally.Size, more.Tree.Tally.Files), (4, 2L * Block, 1));
    }

    private static FolderLine Below(DiskTree tree, string path)
    {
        var at = 0;
        FolderLine found = default;
        foreach (var name in Path.GetRelativePath(tree.Root, path).Split('\\'))
        {
            found = tree.FoldersIn(at).Single(f => f.Name == name);
            at = found.Id;
        }

        return found;
    }

    private static void SecondNameChecks()
    {
        var box = Box();
        var first = Make(box, @"a\one.bin", 4);
        Make(box, @"a\other.bin", 1);
        Directory.CreateDirectory(Path.Combine(box, "b"));
        Check("two more names were made", CreateHardLink(Path.Combine(box, @"b\again.bin"), first, IntPtr.Zero) && CreateHardLink(Path.Combine(box, @"a\third.bin"), first, IntPtr.Zero));
        foreach (var workers in new[] { 1, 4 })
        {
            using var scan = Scan(box, workers);
            var tally = scan.Tree.Tally;
            Is($"with {workers} at work: once, and the others said", (tally.Size, tally.Files, tally.SecondNames, tally.SecondNamesSize), (5L * Block, 2, 2, 8L * Block));
            Is("the folders add up to the same", scan.Tree.FoldersIn(0).Sum(static f => f.Size), 5L * Block);
        }
    }

    private static void SqueezedChecks()
    {
        var box = Box();
        var sparse = Path.Combine(box, "sparse.vhdx");
        using (var file = new FileStream(sparse, FileMode.Create, FileAccess.ReadWrite))
        {
            Check("a file with empty stretches", DeviceIoControl(file.SafeFileHandle, 0x000900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero));
            file.SetLength(400L * Block);
            file.Write([.. Enumerable.Repeat((byte)7, Block)]);

            // Until then it takes nothing yet, and Windows says so.
            file.Flush(flushToDisk: true);
        }

        using (var scan = Scan(box))
        {
            var tally = scan.Tree.Tally;
            Is("counts for what it takes and not for how long it is", (tally.Size, tally.Length, tally.Squeezed, tally.SqueezedBy), ((long)Block, 400L * Block, 1, 399L * Block));
        }

        foreach (var (how, arguments) in new[] { ("the old way", new[] { "/c" }), ("the new way", ["/c", "/exe:xpress4k"]) })
        {
            box = Box();
            var path = Path.Combine(box, "log.txt");
            File.WriteAllText(path, new string('a', 16 * Block));
            Tool("compact.exe", [.. arguments, path]);
            using var scan = Scan(box);
            var tally = scan.Tree.Tally;
            var windows = Disk.TakenBy(path) ?? -1;
            if (windows >= 16 * Block)
            {
                Skip($"compressed {how}, which this drive does not do");
                continue;
            }

            Is($"compressed {how}, it takes what Windows says it does", (tally.Size, tally.Length, tally.Squeezed), (windows, 16L * Block, 1));
            Check("and that is something", tally.Size > 0);
        }
    }

    private static void LockedChecks()
    {
        var box = Box();
        Make(box, @"open\one.bin", 2);
        Make(box, @"open\shut\secret.bin", 9);
        var shut = new DirectoryInfo(Path.Combine(box, @"open\shut"));
        var no = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.ListDirectory, AccessControlType.Deny);
        var rules = shut.GetAccessControl();
        rules.AddAccessRule(no);
        shut.SetAccessControl(rules);
        try
        {
            using var scan = Scan(box);
            var tally = scan.Tree.Tally;
            Is("one that may not be opened is counted as that", (scan.State, tally.Refused, tally.Size), (ScanState.Done, 1, 2L * Block));
            var open = In(scan.Tree, "open");
            var locked = scan.Tree.FoldersIn(open.Id).Single();
            Is("it says so itself, and so does the folder it is in", (locked.State, locked.HoldsRefused, open.State, open.HoldsRefused), (FolderState.Refused, true, FolderState.Read, true));

            var seen = new Remover(Anywhere, new PretendBin()).Examine(Path.Combine(box, "open"));
            Check("a folder with one in it stays", seen.Refusal is { } why && why.StartsWith("Windows does not let Islet look at all of it", StringComparison.Ordinal), seen.Refusal);
        }
        finally
        {
            rules.RemoveAccessRule(no);
            shut.SetAccessControl(rules);
        }
    }

    private static void LongPathChecks()
    {
        var box = Box();
        var deep = box;
        for (var i = 0; i < 12; i++) deep = Path.Combine(deep, new string((char)('a' + i), 60));
        Directory.CreateDirectory(deep);
        Make(deep, "at the bottom.bin", 3);
        Check("it is long", deep.Length > 700);
        using var scan = Scan(box);
        var file = scan.Tree.Biggest(1).Single();
        Is("the file at the bottom is found", (scan.Tree.Tally.Size, scan.Tree.PathOf(file)), (3L * Block, Path.Combine(deep, "at the bottom.bin")));
        Is("and how long the way is", scan.Tree.Tally.LongestPath, Path.Combine(deep, "at the bottom.bin").Length - box.Length);

        // Names a path cannot normally have: File Explorer would trim the one and think the other a device.
        Directory.CreateDirectory(@"\\?\" + Path.Combine(box, "ends with a dot."));
        File.WriteAllBytes(@"\\?\" + Path.Combine(box, @"ends with a dot.\nul"), new byte[Block]);
        using var odd = Scan(box);
        Is("odd names are taken as they are", (In(odd.Tree, "ends with a dot.").Size, odd.Tree.Tally.Refused), ((long)Block, 0));
        Directory.Delete(@"\\?\" + Path.Combine(box, "ends with a dot."), recursive: true);
    }

    private static void OnlineChecks()
    {
        var box = Box();
        Make(box, "here.bin", 2);
        var away = Path.Combine(box, "away.bin");
        using (var file = new FileStream(away, FileMode.Create, FileAccess.ReadWrite))
        {
            DeviceIoControl(file.SafeFileHandle, 0x000900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
            file.SetLength(50L * Block);
        }

        // The mark of a file whose contents are somewhere else. The harness does it with a real cloud folder.
        File.SetAttributes(away, FileAttributes.Offline);
        using var scan = Scan(box);
        var tally = scan.Tree.Tally;
        Is("one kept online takes nothing here, and is said by itself", (tally.Size, tally.OnlineFiles, tally.OnlineSize, tally.SqueezedBy), (2L * Block, 1, 50L * Block, 0L));

        var remover = new Remover(Anywhere, new PretendBin());
        Check("it is not moved away, and neither is a folder with it in", new[] { away, box }.All(p => remover.Examine(p).Refusal?.StartsWith("Some of it is kept only online", StringComparison.Ordinal) == true));
        Is("the file beside it may be", remover.Examine(Path.Combine(box, "here.bin")).Refusal, null);
        Is("a folder whose list is online is told by its mark", (new Entry("x", 0x00040010, 0x9000601A, 0, 0, 0, 0, 0).IsOnlineOnly, new Entry("x", 0x00400410, 0x9000601A, 0, 0, 0, 0, 0).IsOnlineOnly), (true, false));
        Check("and only OneDrive's kind of mark is taken for OneDrive's", Disk.IsCloudTag(0x9000601A) && Disk.IsCloudTag(0x9000001A) && !Disk.IsCloudTag(0xA0000003));
    }

    private static void StopChecks()
    {
        var box = Box();
        for (var i = 0; i < 400; i++) Directory.CreateDirectory(Path.Combine(box, $"{i / 20}", $"{i}", "x"));
        // On a busy PC it can be done before it is told, so more than once if need be.
        for (var attempt = 1; ; attempt++)
        {
            using var scan = new DiskScan(box);
            scan.Stop();
            if (!scan.Finished.Wait(TimeSpan.FromSeconds(60))) throw new TimeoutException("it did not stop");
            if (scan.State == ScanState.Done && attempt < 50) continue;
            Is("told to stop it does, and says that it is not all", scan.State, ScanState.Stopped);
            Check("what was not looked at says that too", scan.Tree.Look(0).State == FolderState.Waiting || Waits(scan.Tree, 0));
            break;
        }

        static bool Waits(DiskTree tree, int id) => tree.FoldersIn(id).Any(f => f.State == FolderState.Waiting || Waits(tree, f.Id));

        using var whole = Scan(box);
        Is("told after the end, it is still whole", (whole.State, whole.Tree.Tally.Folders), (ScanState.Done, 820));
        whole.Stop();
        Is("the same", whole.State, ScanState.Done);
    }

    // ---- the tree, filled by hand ----

    private static ulong _number = 1;

    private static DiskTree.Batch.Found AFile(string? name, long size, int daysAgo = 0) =>
        new(name, size, size, DateTime.UtcNow.AddDays(-daysAgo).ToFileTimeUtc(), _number++, 0, Kinds.Of(name), false);

    private static List<int> Take(DiskTree tree, int id, string[] folders, params DiskTree.Batch.Found[] files)
    {
        var batch = new DiskTree.Batch();
        foreach (var name in folders) batch.Folders.Add((name, false));
        batch.Files.AddRange(files);
        var next = new List<int>();
        tree.Take(id, FolderState.Read, batch, 10, next);
        return next;
    }

    private static void FloorChecks()
    {
        var tree = new DiskTree(@"Z:\", numberIsPlace: false);
        const int Many = DiskTree.MostFiles + 10_000;
        var files = Enumerable.Range(1, Many).Select(static i => AFile($"{i}.bin", i)).ToArray();
        Take(tree, 0, [], files);
        Check("the small half of too many is let go of", tree.Floor > 0 && tree.Biggest(int.MaxValue).Count <= DiskTree.MostFiles, $"{tree.Floor}");
        var look = tree.Look(0);
        Is("nothing is lost from the sum", (look.Size, look.Files.Sum(static f => f.Size) + look.Rest, look.Files.Count + look.RestCount), ((long)Many * (Many + 1) / 2, (long)Many * (Many + 1) / 2, Many));
        Check("every one that is left is bigger than every one that went", look.Files.Min(static f => f.Size) > tree.Floor);
        Is("the biggest are there", string.Join(" ", tree.Biggest(2).Select(static f => f.Name)), $"{Many}.bin {Many - 1}.bin");

        // More folders than fit in one block.
        var wide = new DiskTree(@"Z:\", numberIsPlace: false);
        var ids = Take(wide, 0, [.. Enumerable.Range(0, 10_000).Select(static i => $"{i}")]);
        Take(wide, ids[9_999], ["deep"], AFile("a", 7));
        Is("ten thousand folders in one", (wide.FoldersIn(0).Count, wide.FoldersIn(0)[0].Name, wide.PathOf(wide.FoldersIn(ids[9_999])[0].Id)), (10_000, "9999", @"Z:\9999\deep"));
    }

    private static void SeenChecks()
    {
        foreach (var ntfs in new[] { true, false })
        {
            var seen = new SeenFiles(ntfs);
            Check($"{(ntfs ? "NTFS" : "another")}: new, then not new", seen.Add(77, 0) && !seen.Add(77, 0) && seen.Add(78, 0) && seen.Add(9_000_000_000, 0) && !seen.Add(9_000_000_000, 0));
            Check("a file with no number is always new", seen.Add(0, 0) && seen.Add(0, 0));
        }

        Check("on NTFS a place that was used again is the same place", new SeenFiles(true) is var place && place.Add(0x0001_0000_0000_0005, 0) && !place.Add(0x0002_0000_0000_0005, 0));
        Check("elsewhere both halves of the number count", new SeenFiles(false) is var both && both.Add(5, 1) && both.Add(5, 2));
        Check("this drive says what it is", Disk.IsNtfs(Folder) == new DriveInfo(Path.GetPathRoot(Folder)!).DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase));
    }

    private static void KindChecks()
    {
        foreach (var (name, kind) in new[]
        {
            ("Film.MKV", Kind.Video), ("a.b.jpeg", Kind.Pictures), ("song.flac", Kind.Sound), ("report.pdf", Kind.Documents), ("tool.msi", Kind.Installers), ("ToolSetup-1.2.exe", Kind.Installers),
            ("unins000.exe", Kind.Programs), ("uninstall.exe", Kind.Programs), ("tool.exe", Kind.Programs), ("setup.dll", Kind.Programs), ("x.zip", Kind.Archives), ("disk.vhdx", Kind.DiskImages), ("README", Kind.Other), ("x.", Kind.Other), (".gitignore", Kind.Other), ("", Kind.Other),
        }) Is($"“{name}”", Kinds.Of(name), kind);
    }

    private static void ListChecks()
    {
        var tree = new DiskTree(@"Z:\", numberIsPlace: false);
        var top = Take(tree, 0, ["films", "photos", "nearly all"], AFile("old.zip", 300, 900), AFile("new.zip", 500, 3));
        Take(tree, top[0], [], AFile("a.mkv", 900, 400), AFile("b.mkv", 100, 10));
        Take(tree, top[1], [], AFile("c.jpg", 700, 200), AFile("empty.jpg", 0, 5000));
        var inside = Take(tree, top[2], ["the one"], AFile("d.txt", 10, 10));
        Take(tree, inside[0], [], AFile("e.iso", 2000, 10));

        string Names(IEnumerable<BigFile> files) => string.Join(" ", files.Select(static f => f.Name));
        Is("the biggest files, wherever they are", Names(tree.Biggest(3)), "e.iso a.mkv c.jpg");
        Is("of one kind", Names(tree.Biggest(10, Kind.Archives)), "new.zip old.zip");
        Is("not touched for a year, and none with nothing in it", Names(tree.Biggest(10, untouchedSince: DateTime.UtcNow.AddYears(-1).ToFileTimeUtc())), "a.mkv old.zip");
        Is("folders: not the one whose only big thing is another folder", string.Join(" ", tree.BiggestFolders(10).Select(static f => f.Name)), "the one films photos");
        Is("no more than was asked for, and the right ones", string.Join(" ", tree.BiggestFolders(2).Select(static f => f.Name)), "the one films");
        var kinds = tree.Tally.ByKind;
        Is("by kind", (kinds[(int)Kind.Video], kinds[(int)Kind.Archives], kinds[(int)Kind.DiskImages].Size), ((1000L, 2), (800L, 2), 2000L));
        Is("the kinds add up to the whole", (kinds.Sum(static k => k.Size), kinds.Sum(static k => k.Files)), (tree.Tally.Size, tree.Tally.Files));
    }

    private static void RemovedChecks()
    {
        var tree = new DiskTree(@"Z:\", numberIsPlace: false);
        var top = Take(tree, 0, ["a", "b", "c"], AFile("x.zip", 10));
        var inside = Take(tree, top[1], ["deep"], AFile("y.zip", 20), AFile("z.jpg", 5));
        Take(tree, inside[0], [], AFile("w.jpg", 40));

        tree.Remove(tree.Biggest(9).Single(static f => f.Name == "y.zip"));
        Is("a file is out of every sum above it", (tree.Tally.Size, tree.Tally.Files, In(tree, "b").Size, tree.Look(top[1]).RestCount, tree.Tally.ByKind[(int)Kind.Archives].Size), (55L, 3, 45L, 0, 10L));

        var kinds = new (long, int)[Kinds.Count];
        kinds[(int)Kind.Pictures] = (45, 2);
        tree.Remove(top[1], kinds);
        Is("a folder too, with what is in it", (tree.Tally.Size, tree.Tally.Files, tree.Tally.ByKind[(int)Kind.Pictures], string.Join(" ", tree.FoldersIn(0).Select(static f => f.Name)), tree.Biggest(9).Count), (10L, 1, (0L, 0), "a c", 1));
        tree.Remove(top[0], kinds);
        tree.Remove(top[2], kinds);
        tree.Remove(0, kinds);
        Is("the first, the last and never the top", (tree.FoldersIn(0).Count, tree.Tally.Size), (0, 10L));
    }

    private static void CompareChecks()
    {
        const long Giga = 1L << 30;
        var drive = new DriveUse(500 * Giga, 200 * Giga, 2 * Giga);
        Is("what nobody has accounted for", drive.Missing(190 * Giga), 8 * Giga);
        var said = DiskView.Compared(drive, 190 * Giga);
        Check("said with all four figures", said.Contains("200 GB", StringComparison.Ordinal) && said.Contains("190 GB", StringComparison.Ordinal) && said.Contains("2.0 GB", StringComparison.Ordinal) && said.Contains("8.0 GB", StringComparison.Ordinal), said);
        Check("without a table it is not mentioned", !DiskView.Compared(drive with { Table = 0 }, 190 * Giga).Contains("list Windows keeps", StringComparison.Ordinal));
        Check("more found than is used is no negative figure", DiskView.Compared(drive, 201 * Giga) is var more && more.Contains("That is more", StringComparison.Ordinal) && !more.Contains('−', StringComparison.Ordinal));

        var real = DriveUse.Of(Path.GetPathRoot(Folder)!);
        Check("this drive answers", real is { Size: > 0, Used: > 0 } r && r.Used < r.Size && r.Table < r.Used);
        Is("a drive that is not there does not", DriveUse.Of("not a drive"), null);
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string name, string existing, IntPtr security);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle file, uint code, IntPtr input, int inputSize, IntPtr output, int outputSize, out int got, IntPtr overlapped);
}
