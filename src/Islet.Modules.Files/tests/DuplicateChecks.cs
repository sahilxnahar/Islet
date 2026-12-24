// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using static Islet.Modules.Files.Tests.Checks;

namespace Islet.Modules.Files.Tests;

internal static class DuplicateChecks
{
    internal static void Run()
    {
        Finding();
        LinksAreNotCopies();
        CloudFiles();
        Protected();
        Stopping();
        Removing();
        BinRules();
        Wording();
    }

    private static readonly byte[] Big = Pattern(300_000);

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        return bytes;
    }

    private static byte[] With(byte[] bytes, int at, byte value)
    {
        var copy = (byte[])bytes.Clone();
        copy[at] = value;
        return copy;
    }

    internal static DuplicateOptions Options(params string[] folders) => new()
    {
        Folders = folders,
        // The test files are in AppData, so here only the names that are protected anywhere count.
        IsProtected = path => path.Split('\\').Contains(".git") || path.Contains("\\protected", StringComparison.Ordinal),
    };

    internal static DuplicateReport Scan(params string[] folders) =>
        DuplicateScan.RunAsync(Options(folders), null, CancellationToken.None).GetAwaiter().GetResult();

    private static string Names(DuplicateGroup group) => string.Join(",", group.Copies.Select(c => Path.GetFileName(c.Path)));

    private static void Finding()
    {
        Section("Finding files with the same contents");
        using var box = new Sandbox();
        box.Bytes("a\\one.bin", Big); box.Bytes("b\\two.bin", Big); box.Bytes("three.bin", Big);
        box.Bytes("middle.bin", With(Big, 150_000, (byte)(Big[150_000] ^ 1)));
        box.Bytes("start.bin", With(Big, 0, (byte)(Big[0] ^ 1)));
        box.Bytes("end.bin", With(Big, Big.Length - 1, (byte)(Big[^1] ^ 1)));
        box.File("small1.txt", "hello"); box.File("small2.txt", "hello"); box.File("small3.txt", "hullo");
        box.File("empty1", ""); box.File("empty2", "");
        File.SetAttributes(box.File("system.txt", "hello"), FileAttributes.System);

        var report = Scan(box.Root);
        Eq("two sets", 2, report.Groups.Count);
        Eq("the big ones, not the one that differs by a bit in the middle, at the start or at the end", "one.bin,two.bin,three.bin", Names(report.Groups[0]));
        Eq("the small ones, not the same length with one other letter", "small1.txt,small2.txt", Names(report.Groups[1]));
        Ok("empty files are not duplicates", report.Groups.All(g => g.Length > 0));
        Ok("Windows' own files are passed over", report.Skipped.Protected == 1);
        Ok("what would come back is two of the three", report.Groups[0].CouldFree is >= 600_000 and < 700_000, $"{report.Groups[0].CouldFree}");
        Eq("only over a size", 1, DuplicateScan.RunAsync(Options(box.Root) with { SmallestBytes = 1000 }, null, CancellationToken.None).GetAwaiter().GetResult().Groups.Count);
        Eq("a folder and one inside it are searched once", 3, Scan(box.Root, box.At("a"), box.Root + "\\").Groups[0].Copies.Count);

        using (new FileStream(box.At("three.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var locked = Scan(box.Root);
            Ok("a file nobody may read is counted, not guessed at", locked.Skipped.Unreadable == 1 && Names(locked.Groups[0]) == "one.bin,two.bin");
        }

        try { DuplicateScan.RealFolders(Options(box.At("nowhere"))); Ok("a folder that is gone is said", false); }
        catch (DuplicateFolderException) { Ok("a folder that is gone is said", true); }
    }

    private static void LinksAreNotCopies()
    {
        Section("Links");
        using var box = new Sandbox();
        using var other = new Sandbox();
        box.Bytes("one.bin", Big);
        other.Bytes("outside.bin", Big);
        Sandbox.Junction(box.At("junction"), other.Root);
        Ok("the junction was made", File.Exists(box.At("junction\\outside.bin")));

        var report = Scan(box.Root);
        Ok("a junction is not gone through", report.Groups.Count == 0 && report.Skipped.Links == 1);

        Sandbox.Junction(box.At("loop"), box.Root);
        Ok("one that leads back up does not go round", Scan(box.Root).Skipped.Links == 2);

        try { Scan(box.At("junction")); Ok("picking a junction is refused", false); }
        catch (DuplicateFolderException) { Ok("picking a junction is refused", true); }

        // Picked through a junction further up: the real place is what counts.
        other.File("deep\\x.txt", "x"); other.File("deep\\y.txt", "x");
        Eq("a folder reached through one is known by where it is", other.At("deep"), Scan(box.At("junction\\deep")).Folders[0]);

        Ok("the hard link was made", Sandbox.HardLink(box.At("second-name.bin"), box.At("one.bin")));
        Ok("two hard links to one file are one file", Scan(box.Root).Groups.Count == 0);

        box.Bytes("copy.bin", Big);
        report = Scan(box.Root);
        var group = report.Groups.Single();
        Eq("with a real copy there are two, not three", 2, group.Copies.Count);
        var linked = group.Copies.Single(c => c.HasOtherNames);
        Ok("the other name is kept beside it", linked.AlsoAt.Count == 1 && linked.Frees == 0);
        Eq("only the real copy would give anything back", group.Copies.Single(c => !c.HasOtherNames).Frees, group.CouldFree);

        try
        {
            File.CreateSymbolicLink(box.At("symbolic.bin"), box.At("copy.bin"));
            Eq("a symbolic link is not a copy", 2, Scan(box.Root).Groups.Single().Copies.Count);
        }
        catch (IOException) { Skip("a symbolic link (this account may not make one)"); }
    }

    private static void CloudFiles()
    {
        Section("Files that are only in the cloud");
        Ok("contents fetched when read", Disk.IsCloudOnly((FileAttributes)0x00400000));
        Ok("contents fetched when opened", Disk.IsCloudOnly((FileAttributes)0x00040000));
        Ok("offline", Disk.IsCloudOnly(FileAttributes.Offline));
        Ok("a OneDrive file that is here", !Disk.IsCloudOnly(FileAttributes.Archive | FileAttributes.ReparsePoint | (FileAttributes)0x00080000));
        Ok("a folder that can be listed without fetching", !Disk.IsCloudOnlyFolder(FileAttributes.Directory | (FileAttributes)0x00400000));

        using var box = new Sandbox();
        box.Bytes("here.bin", Big);
        File.SetAttributes(box.Bytes("away.bin", Big), FileAttributes.Offline);
        var report = Scan(box.Root);
        Ok("one is left out, and counted", report.Groups.Count == 0 && report.Skipped.CloudOnly == 1);
        Ok("and its photo date is not read", PhotoDate.Read(box.At("away.bin")) is null);
    }

    private static void Protected()
    {
        Section("Places left alone");
        static string In(Environment.SpecialFolder folder, string rest) => Path.Combine(Environment.GetFolderPath(folder), rest);
        Ok("Windows", ProtectedPlaces.Covers(In(Environment.SpecialFolder.Windows, "System32\\a.dll")));
        Ok("Program Files", ProtectedPlaces.Covers(In(Environment.SpecialFolder.ProgramFiles, "x")));
        Ok("AppData", ProtectedPlaces.Covers(In(Environment.SpecialFolder.LocalApplicationData, "x")));
        Ok("AppData itself", ProtectedPlaces.Covers(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))!));
        Ok("Git's own files, anywhere", ProtectedPlaces.Covers(@"D:\code\thing\.git\objects\aa"));
        Ok("the Recycle Bin", ProtectedPlaces.Covers(@"D:\$RECYCLE.BIN\S-1\x"));
        Ok("not Documents", !ProtectedPlaces.Covers(In(Environment.SpecialFolder.UserProfile, "Documents\\x")));
        Ok("not a name that only starts the same", !ProtectedPlaces.Covers(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + " photos\\x"));

        using var box = new Sandbox();
        box.File("a.txt", "same"); box.File(".git\\b.txt", "same");
        Ok("not searched", Scan(box.Root).Groups.Count == 0);
        try { Scan(box.At(".git")); Ok("and not picked", false); }
        catch (DuplicateFolderException) { Ok("and not picked", true); }

        try
        {
            DuplicateScan.RealFolders(new DuplicateOptions { Folders = [box.Root] });
            Ok("the real rules refuse AppData, where this folder is", false);
        }
        catch (DuplicateFolderException) { Ok("the real rules refuse AppData, where this folder is", true); }
    }

    private static void Stopping()
    {
        Section("Progress and Cancel");
        using var box = new Sandbox();
        var large = Pattern(40_000_000);
        for (var i = 0; i < 6; i++) box.Bytes($"{i}.bin", large);

        var seen = new List<ScanProgress>();
        var progress = new Direct(p => { lock (seen) seen.Add(p); });
        DuplicateScan.RunAsync(Options(box.Root), progress, CancellationToken.None).GetAwaiter().GetResult();
        Ok($"it says how far it is ({seen.Count} times)", seen.Any(p => p.Stage == ScanStage.Contents && p.Bytes > 0 && p.OfBytes == 240_000_000));
        Ok("and only goes forwards", seen.Where(p => p.Stage == ScanStage.Contents).Select(p => p.Bytes).ToList() is var b && b.SequenceEqual(b.Order()));

        using var stop = new CancellationTokenSource();
        var reached = new Direct(p => { if (p.Stage == ScanStage.Contents) stop.Cancel(); });
        var watch = Stopwatch.StartNew();
        try
        {
            DuplicateScan.RunAsync(Options(box.Root), reached, stop.Token).GetAwaiter().GetResult();
            Ok("Cancel stops it in the middle of a file", false);
        }
        catch (OperationCanceledException) { Ok($"Cancel stops it in the middle of a file ({watch.ElapsedMilliseconds} ms in all)", true); }
    }

    private sealed class Direct(Action<ScanProgress> report) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => report(value);
    }

    // ---- removing ----------------------------------------------------------

    private static readonly BinState Roomy = new(true, false, long.MaxValue, 0);

    /// <summary>Stands in for the Recycle Bin: the file is moved into a folder of the check's own, which is as undoable.</summary>
    private static DuplicateRemoval Remover(Sandbox box, DuplicateReport report, BinState? bin = null) =>
        new(report, Options().IsProtected)
        {
            Bin = _ => bin ?? Roomy,
            Send = (paths, _) =>
            {
                Directory.CreateDirectory(box.At("bin"));
                return [.. paths.Select(string? (p) =>
                {
                    var to = box.At($"bin\\{Guid.NewGuid():N}");
                    return Disk.Move(p, to) == 0 ? to : null;
                })];
            },
        };

    private static RemovalResult Remove(DuplicateRemoval removal, params string[] paths) =>
        removal.Remove(paths.ToHashSet(StringComparer.OrdinalIgnoreCase), IntPtr.Zero, null, CancellationToken.None);

    private static void Refused(string what, RemovalResult result, string path) =>
        Ok(what, result.Removed.Count == 0 && File.Exists(path), string.Join(" ", result.Kept.Select(k => k.Why)));

    private static void Removing()
    {
        Section("What may be removed");
        using var box = new Sandbox();
        string A() => box.Bytes("in\\a.bin", Big);
        string B() => box.Bytes("in\\b.bin", Big);
        var a = A(); var b = B();
        var c = box.Bytes("in\\c.bin", Big);

        var result = Remove(Remover(box, Scan(box.At("in"))), a, b);
        Ok("two of three go", result.Removed.Count == 2 && !File.Exists(a) && !File.Exists(b) && File.Exists(c), string.Join(" ", result.Kept));
        Ok("and what came back is counted", result.Freed >= 600_000);

        A(); B();
        var report = Scan(box.At("in"));
        result = Remove(Remover(box, report), a, b, c);
        Ok("all three do not, whatever was ticked", result.Removed.Count == 0 && result.Kept.Count == 3 && File.Exists(a) && File.Exists(b) && File.Exists(c));

        File.WriteAllBytes(a, With(Big, 5, (byte)(Big[5] ^ 1)));
        Refused("one that has changed since the scan", Remove(Remover(box, report), a), a);

        // Same size, and the time put back: only the disk's own note of the change is left to notice.
        A();
        report = Scan(box.At("in"));
        var time = File.GetLastWriteTimeUtc(a);
        using (var file = new FileStream(a, FileMode.Open, FileAccess.Write)) { file.Position = 150_000; file.WriteByte((byte)(Big[150_000] ^ 1)); }
        File.SetLastWriteTimeUtc(a, time);
        Refused("one that has changed and had its time put back", Remove(Remover(box, report), a), a);

        A();
        report = Scan(box.At("in"));
        File.SetAttributes(a, FileAttributes.Archive | FileAttributes.NotContentIndexed);
        Ok("one whose contents have not changed, only its attributes, is read again and goes", Remove(Remover(box, report), a).Removed.Count == 1);

        A();
        report = Scan(box.At("in"));
        File.Delete(a); A();
        Refused("another file under the same name", Remove(Remover(box, report), a), a);

        report = Scan(box.At("in"));
        File.WriteAllText(b, "no longer a copy"); File.Delete(c);
        Refused("the last one, when the others have changed or gone", Remove(Remover(box, report), a), a);

        B(); box.Bytes("in\\c.bin", Big);
        report = Scan(box.At("in"));
        using (new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Refused("one another program is writing to", Remove(Remover(box, report), a), a);

        report = Scan(box.At("in"));
        Sandbox.HardLink(box.At("in\\other-name.bin"), a);
        Refused("one that has been given a second name since", Remove(Remover(box, report), a), a);
        report = Scan(box.At("in"));
        Refused("one that had two names all along", Remove(Remover(box, report), a), a);
        File.Delete(box.At("in\\other-name.bin"));

        report = Scan(box.At("in"));
        var stray = box.File("elsewhere.txt");
        Refused("a file the scan did not find", Remove(Remover(box, report), stray), stray);
        Refused("one outside the folders that were picked", Remove(Remover(box, report with { Folders = [box.At("other")] }), a), a);

        // The folder is swapped for a junction to one with the same names in it.
        report = Scan(box.At("in"));
        Directory.Move(box.At("in"), box.At("moved"));
        Sandbox.Junction(box.At("in"), box.At("moved"));
        Refused("one whose folder has become a junction", Remove(Remover(box, report), a), a);
        Directory.Delete(box.At("in"));
        Directory.Move(box.At("moved"), box.At("in"));

        // While the shell has the files, the copy that stays cannot be touched.
        report = Scan(box.At("in"));
        var held = false;
        var watching = new DuplicateRemoval(report, _ => false)
        {
            Bin = _ => Roomy,
            Send = (paths, _) =>
            {
                held = Disk.Move(b, b + "x") != 0 && Disk.Move(c, c + "x") == 0 | Disk.Move(c + "x", c) == 0;
                return [.. paths.Select(_ => (string?)null)];
            },
        };
        result = Remove(watching, a);
        Ok("the copy that stays is held until the others have gone", held);
        Ok("a shell that did nothing is not believed", result.Removed.Count == 0 && File.Exists(a));

        using var stop = new CancellationTokenSource();
        stop.Cancel();
        result = Remover(box, report).Remove(new HashSet<string> { a }, IntPtr.Zero, null, stop.Token);
        Refused("nothing more after Cancel", result, a);
    }

    private static void BinRules()
    {
        Section("Only ever the Recycle Bin");
        Ok("room", new BinState(true, false, 1000, 100).Refusal(900) is null);
        Ok("not enough, which would push older things out", new BinState(true, false, 1000, 100).Refusal(901) is not null);
        Ok("more in it already than it holds", new BinState(true, false, 1000, 2000).Refusal(1) is not null);
        Ok("a drive with no bin", default(BinState).Refusal(1) is not null);
        Ok("a bin set to delete at once", new BinState(true, true, 1000, 0).Refusal(1) is not null);

        var sink = new DeleteSink();
        Eq("Windows about to delete for good is told no", DeleteSink.Abort, sink.PreDeleteItem(0x100, null!));
        Eq("Windows about to recycle is told yes", 0, sink.PreDeleteItem(0x100 | DeleteSink.WillRecycle, null!));
        Ok("the folder beside a web page does not go with it", (Recycler.Flags & 0x2000) != 0);

        using var box = new Sandbox();
        var a = box.File("in\\a", "same"); box.File("in\\b", "same");
        Refused("and nothing goes when the bin would not keep it", Remove(Remover(box, Scan(box.At("in")), default(BinState)), a), a);

        // Reading only, on the drive TEMP is on.
        var volume = Recycler.VolumeOf(a)!;
        var state = Recycler.StateOf(volume);
        Ok($"this drive's bin can be read ({volume})", !state.Works || state.Capacity > 0);
        var other = DriveInfo.GetDrives().FirstOrDefault(d => d.DriveType is DriveType.Removable or DriveType.Network or DriveType.CDRom);
        if (other is not null) Ok($"a {other.DriveType} drive is refused", Recycler.StateOf(other.Name).Refusal(1) is not null);
    }

    private static void Wording()
    {
        Section("Sizes");
        foreach (var (bytes, text) in new (long, string)[]
        {
            (0, "0 bytes"), (1, "1 byte"), (1023, "1023 bytes"), (1024, "1 KB"), (1536, "1.5 KB"), (10_240, "10 KB"),
            (1_048_575, "1 MB"), (1_073_741_824, "1 GB"), (5_368_709_120, "5 GB"),
        })
        {
            Eq($"{bytes}", text, FileWording.Size(bytes));
        }
    }
}
