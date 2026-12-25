// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.RegularExpressions;

namespace Islet.Modules.Storage.Tests;

/// <summary>Everything that may not be moved away, and that nothing is ever deleted.</summary>
internal static partial class Checks
{
    /// <summary>Rules that close nothing here.</summary>
    private static Places Anywhere() => new([], Path.Combine(Folder, "people", "nobody"), [], static () => []);

    /// <summary>A folder beside the others, and what it was asked.</summary>
    private sealed class PretendBin : IRecycler
    {
        internal string? Full { get; set; }
        internal bool Fails { get; set; }
        internal List<string> Sent { get; } = [];
        internal (long Length, int Longest) Asked { get; private set; }

        public string? Refusal(string path, long length, int longest)
        {
            Asked = (length, longest);
            return Full;
        }

        public string? Send(string path)
        {
            if (Fails) return null;
            Sent.Add(path);
            var to = Path.Combine(Box(), Path.GetFileName(path));
            Directory.Move(path, to);
            return to;
        }
    }

    private static void PlaceChecks()
    {
        var box = Box();
        string Dir(string name) => Directory.CreateDirectory(Path.Combine(box, name)).FullName;
        var (windows, me, other) = (Dir("Win"), Dir(@"people\me"), Dir(@"people\other"));
        var (documents, moved) = (Dir(@"people\me\Documents"), Dir(@"elsewhere\Music"));
        Dir(@"people\me\AppData\Local\Tool");
        Dir(@"Win\Fonts");
        Dir(@"people\Public\Films");
        Dir(@"people\other\Films");
        Dir(@"games\Farm\data");
        Dir(@"people\me\Documents\Old");
        var film = Make(box, @"people\me\film.mp4");
        var places = new Places([windows, Path.Combine(me, "AppData")], me, [documents, moved], () => [Path.Combine(box, @"games\Farm") + "\\", $"\"{me}\"", @"C:\", "", "relative"]);

        void Stays(string what, string path, string because) => Check(what, places.Refusal(path) is { } why && why.Contains(because, StringComparison.Ordinal), places.Refusal(path));
        void MayGo(string what, string path) => Is(what, places.Refusal(path), null);

        Stays("a folder of Windows", windows, "belongs to Windows");
        Stays("what is in it", Path.Combine(windows, "Fonts"), "belongs to Windows");
        Stays("programs' own data", Path.Combine(me, @"AppData\Local\Tool"), "to a program");
        Stays("the person's whole folder", me, "whole user folder");
        Stays("and what that is in", Path.Combine(box, "people"), "something above it");
        Stays("Documents", documents, "it has to stay");
        Stays("Music, which was moved somewhere else", moved, "it has to stay");
        Stays("the folder that is in", Path.Combine(box, "elsewhere"), "it has to stay");
        Stays("somebody else's folder", other, "another account");
        Stays("what is in that", Path.Combine(other, "Films"), "another account");
        Stays("an installed program", Path.Combine(box, @"games\Farm"), "installed here");
        Stays("a part of one", Path.Combine(box, @"games\Farm\data"), "installed here");
        Stays("the folder it is in", Path.Combine(box, "games"), "installed here");
        MayGo("a file of the person's", film);
        MayGo("a folder in Documents", Path.Combine(documents, "Old"));
        MayGo("what everybody shares", Path.Combine(box, @"people\Public\Films"));
        MayGo("a program that claims the whole user folder does not close it", film);

        Stays("a drive", @"C:\", "whole drive");
        Stays("a drive, the other way of writing it", @"C:", "for certain");
        Stays("another computer", @"\\server\share\x", "another computer");
        Stays("half a path", @"x\y", "for certain");
        Stays("one that is gone", Path.Combine(me, "gone"), "no longer there");
        Junction(Path.Combine(me, "link"), Path.Combine(documents, "Old"));
        Stays("a link", Path.Combine(me, "link"), "a link");
        Junction(Path.Combine(me, "way"), documents);
        Stays("something behind a link", Path.Combine(me, @"way\Old"), "has changed");
        File.SetAttributes(film, FileAttributes.System);
        Stays("a file marked as the system's", film, "belongs to Windows");
        File.SetAttributes(film, FileAttributes.Normal);
        Stays("a repository's own folder", Dir(@"people\me\code\.git"), "belongs to Windows");
        MayGo("the project it is in", Path.Combine(me, "code"));

        // On this PC, by its real rules. Nothing is moved: only the question is asked.
        var here = Places.OfThisPc();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var path in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.SystemDirectory, Path.Combine(Environment.SystemDirectory, "notepad.exe"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), profile, Path.GetDirectoryName(profile)!, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.GetPathRoot(Environment.SystemDirectory)!, Folder,
        }) Check($"on this PC: {(path.StartsWith(profile, StringComparison.OrdinalIgnoreCase) ? "~" + path[profile.Length..].Split('\\').Take(3).Aggregate("", static (a, b) => b.Length == 0 ? a : a + "\\" + b) : path)}", here.Refusal(path) is not null);
    }

    private static void BinChecks()
    {
        const long Giga = 1L << 30;
        string? Says(bool atOnce, long capacity, long holds, long length) => Recycler.Refusal(atOnce, capacity, holds, length);
        Is("room for it", Says(false, 10 * Giga, 2 * Giga, 8 * Giga), null);
        Check("bigger than the bin", Says(false, 10 * Giga, 0, 11 * Giga)?.StartsWith("This is too big for the Recycle Bin, which holds 10 GB", StringComparison.Ordinal) == true);
        Check("bigger than what is left of it, which would push others out", Says(false, 10 * Giga, 5 * Giga, 6 * Giga)?.Contains("Empty it first", StringComparison.Ordinal) == true);
        Check("a bin that deletes at once", Says(true, 10 * Giga, 0, 1)?.Contains("delete files on this drive at once", StringComparison.Ordinal) == true);

        var bin = new Recycler();
        var file = Make(Box(), "a.txt");
        Check("names too long for the bin", bin.Refusal(file, 1, Recycler.LongestInBin + 1)?.Contains("too long", StringComparison.Ordinal) == true);
        Check("a path too long for the shell", bin.Refusal(@"C:\" + new string('a', 260), 1, 0)?.Contains("too long", StringComparison.Ordinal) == true);
        Check("a drive that is not there", bin.Refusal(@"\\?\nowhere\a", 1, 0) is not null);

        // What stands between "recycle" and "delete" in the shell itself.
        var sink = new DeleteSink();
        Is("the shell is told to stop when it is about to delete", (sink.PreDeleteItem(0, null!), sink.PreDeleteItem(0x40, null!), sink.PreDeleteItem(DeleteSink.WillRecycle, null!)), (DeleteSink.Abort, DeleteSink.Abort, 0));
        Check("it is asked to recycle, to warn, and to leave what belongs together alone", (Recycler.Flags & 0x00080000) != 0 && (Recycler.Flags & 0x4000) != 0 && (Recycler.Flags & 0x2000) != 0 && (Recycler.Flags & 0x40) != 0);
    }

    private static void RemoverChecks()
    {
        var bin = new PretendBin();
        var remover = new Remover(Anywhere, bin);
        var box = Box();
        Make(box, @"old\a.mp4", 3);
        Make(box, @"old\b\c.jpg", 2);
        var old = Path.Combine(box, "old");

        var seen = remover.Examine(old);
        Is("looked at before it goes", (seen.Refusal, seen.IsFolder, seen.Size, seen.Files, seen.ByKind[(int)Kind.Video].Size), (null, true, 5L * Block, 2, 3L * Block));
        Is("the bin is asked with how long it is and how deep", bin.Asked, (5L * Block, @"\b\c.jpg".Length));
        Is("looking moves nothing", (bin.Sent.Count, Directory.Exists(old)), (0, true));
        Is("agreed to, it goes", (remover.Send(seen), Directory.Exists(old), string.Join(",", bin.Sent)), (null, false, old));
        Check("a second time there is nothing to move", remover.Send(seen)?.Contains("no longer there", StringComparison.Ordinal) == true);

        Make(box, @"new\a.bin", 1);
        var grows = Path.Combine(box, "new");
        seen = remover.Examine(grows);
        Make(box, @"new\big.bin", 200);
        Check("one that has grown since is not moved", remover.Send(seen)?.StartsWith("It has grown", StringComparison.Ordinal) == true && Directory.Exists(grows));

        seen = remover.Examine(grows);
        bin.Full = "The bin is full.";
        Is("nor when the bin has filled up since", (remover.Send(seen), Directory.Exists(grows)), ("The bin is full.", true));
        bin.Full = null;
        bin.Fails = true;
        Check("when Windows does not do it, that is said", remover.Send(seen)?.StartsWith("Windows did not move it", StringComparison.Ordinal) == true && Directory.Exists(grows));
        bin.Fails = false;

        // A file by itself, which has a neighbour that is not to be counted.
        var one = Path.Combine(grows, "a.bin");
        seen = remover.Examine(one);
        Is("one file", (seen.Refusal, seen.IsFolder, seen.Files, seen.Size), (null, false, 1, (long)Block));
        Directory.CreateDirectory(Path.Combine(box, "swap"));
        File.Delete(one);
        Junction(one, Path.Combine(box, "swap"));
        Check("changed for a link meanwhile, it stays", remover.Send(seen)?.Contains("a link", StringComparison.Ordinal) == true && Directory.Exists(one));

        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        try
        {
            remover.Examine(grows, stopped.Token);
            Check("told to stop, it stops", false);
        }
        catch (OperationCanceledException)
        {
            Check("told to stop, it stops", true);
        }

        var closed = new Remover(() => new Places([box], Path.Combine(Folder, "people", "nobody"), [], static () => []), bin);
        Check("what may not go is refused before anything is counted", closed.Examine(grows) is { Refusal: not null, Files: 0 } && closed.Send(remover.Examine(grows)) is not null && Directory.Exists(grows));
        Is("in all, only the one was sent", bin.Sent.Count, 1);
    }

    private static void SourceChecks()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Islet.slnx"))) root = Path.GetDirectoryName(root);
        if (root is null)
        {
            Skip("the source is not here");
            return;
        }

        var source = Directory.GetFiles(Path.Combine(root, "src", "Islet.Modules.Storage"), "*.cs").ToDictionary(static f => Path.GetFileName(f), File.ReadAllText);
        string With(string pattern) => string.Join(", ", source.Where(s => Regex.IsMatch(s.Value, pattern)).Select(static s => s.Key).Order());
        Is("nothing that deletes", With(@"(File|Directory)\.Delete\(|\bDeleteFile|RemoveDirectory|DELETE_ON_CLOSE|DeleteOnClose"), "");
        Is("the shell is asked in one place", With(@"operation\.(DeleteItem|PerformOperations)"), "Recycler.cs");
        Is("nothing that writes, moves or copies a file", With(@"File\.(Write|Append|Create|Move|Copy|Replace|Open|Set)|FileStream|StreamWriter|GenericWrite|Directory\.(Create|Move)"), "");
        Is("nothing that ends a process or trims its memory", With(@"\.Kill\(|TerminateProcess|EmptyWorkingSet|SetProcessWorkingSet|NtSetSystemInformation|EndTask"), "");
        Is("no network", With(@"HttpClient|Socket|WebRequest|System\.Net"), "");
        Is("a program is started in one place, to open a folder", With(@"Process\.Start\(|ShellExecuteEx"), "Explorer.cs");
        Is("two timers, one on each page", With(@"new DispatcherTimer\("), "DiskView.cs, MemoryView.cs");
        Is("the log has no names in it", With(@"Log\.Write\([^;]*(\bpath|\.Path|\.Message|Root|[Ff]older\})"), "");
        Is("switches listen for being changed and not for the mouse", With(@"(RadioButton|CheckBox|ToggleButton)[^;]*Click"), "");
        Is("nothing is kept: no data file and no registry", With(@"Log\.Directory|SetValue\(@|CreateSubKey|OpenSubKey\([^)]*, true"), "");
    }
}
