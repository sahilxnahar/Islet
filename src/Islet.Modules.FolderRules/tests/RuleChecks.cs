// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using Islet.Core;

namespace Islet.Modules.FolderRules.Tests;

/// <summary>Which files fit, where they go, and which are left alone.</summary>
internal static partial class Checks
{
    private static void FitChecks()
    {
        using var world = new World();
        var folder = Box();
        foreach (var name in new[] { "holiday.JPG", "report.pdf", "Invoice March.pdf", "setup.exe", "notes.log", "song.mp3", "no ending" }) Make(folder, name);
        var rule = new FolderRule { Folder = folder, To = Box("out") };

        Is("nothing filled in is every file", world.Plan(rule).Steps.Count, 7);
        Is("a group", Names(world.Plan(rule with { Groups = [Group.Pictures] })), "holiday.JPG");
        Is("two groups are one or the other", Names(world.Plan(rule with { Groups = [Group.Pictures, Group.Sound] })), "holiday.JPG, song.mp3");
        Is("an ending beside a group", Names(world.Plan(rule with { Groups = [Group.Sound], Endings = ["*.LOG"] })), "notes.log, song.mp3");
        Is("words in the name, whatever the capitals", Names(world.Plan(rule with { Words = ["invoice", "receipt"] })), "Invoice March.pdf");
        Is("a type and a word, both", Names(world.Plan(rule with { Groups = [Group.Pictures], Words = ["invoice"] })), "");

        Make(folder, "large.bin", new string('x', 5000));
        Make(folder, "exact.bin", new string('x', 3000));
        Is("at least", Names(world.Plan(rule with { LeastBytes = 3000 })), "exact.bin, large.bin");
        Is("at most", Names(world.Plan(rule with { Endings = ["bin"], MostBytes = 3000 })), "exact.bin");

        var old = Box();
        File.SetLastWriteTimeUtc(Make(old, "from a zip.txt"), DateTime.UtcNow.AddYears(-5));
        var aged = rule with { Folder = old, Days = 10 };
        Is("written years ago and here since today is new", Names(world.Plan(aged)), "");
        world.Pace.Ahead = TimeSpan.FromDays(10) - TimeSpan.FromMinutes(1);
        Is("a minute before ten days it is not old", Names(world.Plan(aged)), "");
        world.Pace.Ahead = TimeSpan.FromDays(10) + TimeSpan.FromMinutes(1);
        Is("a minute after it is", Names(world.Plan(aged)), "from a zip.txt");
        world.Pace.Ahead = TimeSpan.FromDays(-400);
        Is("and with the clock set back nothing is", Names(world.Plan(aged)), "");
        world.Pace.Ahead = TimeSpan.FromHours(1);

        var from = Box();
        Zone(Make(from, "a.zip"), "HostUrl=https://files.example.com/a.zip?token=1");
        Zone(Make(from, "b.zip"), "HostUrl=https://notexample.com/b.zip");
        Zone(Make(from, "c.zip"), "ReferrerUrl=https://www.example.com/page\r\nHostUrl=https://cdn.test/c.zip");
        Zone(Make(from, "e.zip"), "HostUrl=https://example.com.evil.test/e.zip");
        Make(from, "d.zip");
        Is("a site and those below it, and nothing that only sounds like it", Names(world.Plan(rule with { Folder = from, Sites = ["https://www.Example.com/downloads"] })), "a.zip, c.zip");

        Is("a size the wrong way round is said", (rule with { LeastBytes = 10, MostBytes = 5 }).Missing() is not null, true);
        Is("the Recycle Bin needs a number of days", (rule with { Do = Deed.Recycle }).Missing() is not null, true);

        static void Zone(string path, string lines) => File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n" + lines + "\r\n");
    }

    private static void MoveChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Path.Combine(Box("up"), "new", "place"));
        Make(folder, "a.jpg", "A");
        var b = Make(folder, "b.pdf", "B");
        File.SetLastWriteTime(b, new DateTime(2020, 5, 5));
        var id = Disk.IdOf(b);
        var rule = new FolderRule { Folder = folder, To = to };

        var plan = world.Plan(rule);
        Is("looking changes nothing", (In(folder), In(to)), ("a.jpg, b.pdf", "no folder"));
        Is("the plan says where each would go", plan.Steps[1].To, Path.Combine(to, "b.pdf"));
        var run = world.Do(rule);
        Is("they are moved, into a folder that was not there", (In(folder), In(to)), ("", "a.jpg, b.pdf"));
        Is("exactly where the plan said", string.Join("|", run!.Files.Select(static f => f.To)), string.Join("|", plan.Steps.Select(static s => s.To)));
        Is("it is the same file, not a copy", Disk.IdOf(Path.Combine(to, "b.pdf")), id);
        Is("with the date it had", File.GetLastWriteTime(Path.Combine(to, "b.pdf")), new DateTime(2020, 5, 5));

        Make(folder, "c.jpg");
        Make(folder, "d.xyz");
        world.Do(rule with { Id = Guid.NewGuid(), Sub = SubFolder.Type });
        Is("a folder for each type", In(to), @"a.jpg, b.pdf, Other\d.xyz, Pictures\c.jpg");
        Make(folder, "e.jpg");
        world.Do(rule with { Id = Guid.NewGuid(), Sub = SubFolder.Month });
        var month = DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        Check("a folder for each month", In(to).Contains($@"{month}\e.jpg", StringComparison.Ordinal), In(to));

        Is("moving to where they are is refused", world.Plan(rule with { To = folder }).Refused is not null, true);
    }

    private static void RenameChecks()
    {
        using var world = new World();
        var folder = Box();
        var path = Make(folder, "Scan 1.PDF");
        var date = new Found(path, 0, File.GetCreationTimeUtc(path), File.GetLastWriteTimeUtc(path), 0).Date.ToLocalTime();
        var rule = new FolderRule { Folder = folder, Do = Deed.Rename, Pattern = "{date} {name}" };
        world.Do(rule);
        Is("the date goes in front, and the ending stays", In(folder), $"{date:yyyy-MM-dd} Scan 1.PDF");
        Is("and only once", Names(world.Plan(rule)), "");
        Is("which is said", Left(world.Plan(rule)), "Handled 1");

        Is("all the pieces", Naming.Fill("{year}/{month}/{day} {time} {NAME}", "x.tar.gz", new DateTime(2026, 3, 4, 5, 6, 7)), "2026/03/04 05-06 x.tar.gz");
        Is("a file called {date} keeps its name", Naming.Fill("{name}", "{date}.txt", new DateTime(2026, 3, 4)), "{date}.txt");
        foreach (var bad in new[] { "a:b", "a/b", "{nam}", "con", "nul.x", "..", "a\tb", "what?" }) Check($"“{bad}” is refused", Naming.Problem(bad) is not null);
        foreach (var good in new[] { "{name}", "{date} - {name}", "a.b", "Ünï çode {name}" }) Is($"“{good}” is fine", Naming.Problem(good), null);

        var other = Box();
        Make(other, "one.txt", "1");
        Make(other, "two.txt", "2");
        Make(other, "three.txt", "3");
        world.Do(rule with { Id = Guid.NewGuid(), Folder = other, Pattern = "same" });
        Is("the same name for all gets numbers", In(other), "same (2).txt, same (3).txt, same.txt");
        Is("and nothing is lost", string.Concat(Directory.GetFiles(other).Select(File.ReadAllText).Order()), "123");

        var capitals = Box();
        Make(capitals, "photo.txt");
        world.Do(rule with { Id = Guid.NewGuid(), Folder = capitals, Pattern = "PHOTO" });
        Is("only the capitals", In(capitals), "PHOTO.txt");

        var exact = Box();
        Make(exact, "x" + new string('y', 200) + ".txt");
        var plan = world.Plan(rule with { Id = Guid.NewGuid(), Folder = exact, Pattern = "{name}{name}" });
        Is("a name that is too long is not done, and said", (plan.Steps.Count, plan.Cannot.Count), (0, 1));
    }

    private static void TakenNameChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Box("out"));
        Make(folder, "a.txt", "new");
        Make(to, "a.txt", "old");
        Make(to, "a (2).txt", "older");
        Directory.CreateDirectory(Path.Combine(to, "a (3).txt"));
        var rule = new FolderRule { Folder = folder, To = to };
        Is("the plan has the number", Path.GetFileName(world.Plan(rule).Steps[0].To), "a (4).txt");
        world.Do(rule);
        Is("what was there is as it was", (File.ReadAllText(Path.Combine(to, "a.txt")), File.ReadAllText(Path.Combine(to, "a (2).txt")), File.ReadAllText(Path.Combine(to, "a (4).txt"))), ("old", "older", "new"));

        // Two from different folders with one name, in one run.
        var deep = Box();
        Make(deep, "x.txt", "1");
        Make(deep, @"sub\x.txt", "2");
        var both = Box("out");
        world.Do(rule with { Id = Guid.NewGuid(), Folder = deep, Below = true, To = both });
        Is("two of one name in one run", (In(both), string.Concat(Directory.GetFiles(both).Select(File.ReadAllText).Order())), ("x (2).txt, x.txt", "12"));

        // Somebody else is quicker, between the plan and the file.
        Make(folder, "race.txt", "mine");
        world.Between = _ => Make(to, "race.txt", "theirs");
        var run = world.Do(rule with { Id = Guid.NewGuid() });
        world.Between = null;
        Is("a name taken at the last moment is not replaced", (File.ReadAllText(Path.Combine(to, "race.txt")), File.ReadAllText(Path.Combine(to, "race (2).txt"))), ("theirs", "mine"));
        Is("and the history has the name it got", Path.GetFileName(run!.Files[0].To), "race (2).txt");
    }

    private static void LeftAloneChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Box("out"));
        var rule = new FolderRule { Folder = folder, To = to };
        foreach (var name in new[] { "a.zip.crdownload", "b.part", "c.partial", "d.opdownload", "e.tmp", "f.aria2", "~$report.docx", ".hidden by name" }) Make(folder, name);
        Is("half of a download", Left(world.Plan(rule)), "Arriving 8");

        var firefox = Box();
        Make(firefox, "film.mp4", "");
        Make(firefox, "film.mp4.part");
        Make(firefox, "other.mp4", "already some");
        Make(firefox, "other.mp4.crdownload");
        Is("the place a browser keeps for it", Left(world.Plan(rule with { Folder = firefox })), "Arriving 4");

        var fresh = Box();
        Make(fresh, "now.txt");
        world.Pace.Ahead = TimeSpan.FromSeconds(20);
        Is("what came twenty seconds ago waits", Left(world.Plan(rule with { Folder = fresh })), "Arriving 1");
        world.Pace.Ahead = TimeSpan.FromSeconds(60);
        Is("after a minute it goes", Names(world.Plan(rule with { Folder = fresh })), "now.txt");
        File.SetLastWriteTimeUtc(Path.Combine(fresh, "now.txt"), DateTime.UtcNow.AddYears(-1));
        world.Pace.Ahead = TimeSpan.FromSeconds(20);
        Is("also when it says it was written last year", Left(world.Plan(rule with { Folder = fresh })), "Arriving 1");
        world.Pace.Ahead = TimeSpan.FromHours(1);

        var odd = Box();
        File.SetAttributes(Make(odd, "hidden.txt"), FileAttributes.Hidden);
        File.SetAttributes(Make(odd, "system.txt"), FileAttributes.System);
        File.SetAttributes(Make(odd, "online.txt"), FileAttributes.Offline);
        File.SetAttributes(Make(odd, "readonly.txt"), FileAttributes.ReadOnly);
        Make(odd, "game.lnk");
        Make(odd, "site.url");
        Make(odd, "page.html");
        Make(odd, @"page_files\one.png");
        var all = rule with { Folder = odd, Below = true };
        Is("hidden, online, shortcuts, a saved page", Left(world.Plan(all)), "OnlineOnly 1, Hidden 2, Shortcut 2, WebPage 1");
        Is("read-only is no reason", Names(world.Plan(all)), "readonly.txt");
        world.Do(all);
        Is("and all of them are still there", In(odd), @"game.lnk, hidden.txt, online.txt, page.html, page_files\one.png, site.url, system.txt");
        File.SetAttributes(Path.Combine(to, "readonly.txt"), FileAttributes.Normal);

        try
        {
            var linked = Box();
            var target = Make(Box(), "target.txt");
            File.CreateSymbolicLink(Path.Combine(linked, "link.txt"), target);
            Is("a link is not a file", Left(world.Plan(rule with { Folder = linked })), "Shortcut 1");
        }
        catch (IOException)
        {
            Console.WriteLine("        not tried: making a link to a file needs administrator or developer mode");
        }
    }

    private static void InUseChecks()
    {
        using var world = new World();
        var (folder, to) = (Box(), Box("out"));
        var rule = new FolderRule { Folder = folder, To = to };
        var path = Make(folder, "open.txt");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            Is("open anywhere, even by somebody who allows everything", Left(world.Plan(rule)), "InUse 1");

        var plan = world.Plan(rule);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var run = world.Runner.Do(rule, plan.Steps, asked: true, default);
            Is("opened between the plan and its turn", (run!.Done, In(folder), run.Files[0].State), (0, "open.txt", EntryState.NotDone));
        }

        Is("closed, it goes", (world.Do(rule)!.Done, In(to)), (1, "open.txt"));

        // A program that is running. This one waits for a second and ends.
        var running = Path.Combine(folder, "waits.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), running);
        using var process = Process.Start(new ProcessStartInfo(running, "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        Thread.Sleep(300);
        var left = Left(world.Plan(rule));
        process.Kill();
        process.WaitForExit();
        Is("a program that is running", left, "InUse 1");
    }

    private static void BelowChecks()
    {
        using var world = new World();
        var (folder, to, outside) = (Box(), Box("out"), Box("outside"));
        Make(folder, "top.txt");
        Make(folder, @"sub\deep\low.txt");
        Make(folder, @"repo\.git\config");
        Make(folder, @"repo\code\main.txt");
        Make(folder, @"program\run.exe");
        Make(folder, @"program\part.dll");
        Make(folder, @"program\data\list.txt");
        Make(folder, @"installed\unins000.exe");
        Make(folder, @"installed\read.txt");
        Make(folder, @"site\node_modules\a\b.txt");
        Make(folder, @"secret\s.txt");
        new DirectoryInfo(Path.Combine(folder, "secret")).Attributes |= FileAttributes.Hidden;
        Make(outside, "not ours.txt");
        Junction(Path.Combine(folder, "way out"), outside);

        var rule = new FolderRule { Folder = folder, To = to };
        Is("only the folder itself, unless it is asked for", Names(world.Plan(rule)), "top.txt");
        Is("below: not into Git, programs, hidden ones or out through a link", Names(world.Plan(rule with { Below = true })), "low.txt, top.txt");

        // Sorted into folders inside the one that is tidied.
        var inside = Path.Combine(folder, "Sorted");
        world.Switch(rule with { Id = Guid.NewGuid(), To = inside, Endings = ["zip"] });
        Make(inside, "was sorted.txt");
        Is("a folder that some rule moves into is not searched", Names(world.Plan(rule with { Below = true })), "low.txt, top.txt");
        Is("not even by its own rule", Names(world.Plan(rule with { Below = true, To = inside })), "low.txt, top.txt");
    }

    private static void Junction(string at, string to)
    {
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{at}\" \"{to}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        made.WaitForExit();
    }

    private static void PlaceChecks()
    {
        var real = Places.OfThisPc();
        string? Real(string folder) => real.Refusal(folder, out _);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var folder in new[]
            {
                Path.GetPathRoot(windows)!, windows, Path.Combine(windows, "Temp"), Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                profile, Path.GetDirectoryName(profile)!, Path.Combine(profile, "AppData"), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Log.Directory,
                @"\\server\share", "Downloads", "", @"C:\there is no such folder",
            })
        {
            Check($"refused: {(folder.StartsWith(profile, StringComparison.OrdinalIgnoreCase) ? "~" + folder[profile.Length..] : folder)}", Real(folder) is not null);
        }

        // Asked about by name. Nothing in them is looked at.
        foreach (var folder in new[] { NativeMethods.DownloadsFolder(), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) }.Where(Directory.Exists))
            Is($"allowed: {Path.GetFileName(folder)}", Real(folder), null);

        var places = OurPlaces(Path.Combine(Folder, "game"));
        string? Why(string folder) => places.Refusal(folder, out _);
        Directory.CreateDirectory(Path.Combine(Folder, "windows", "below"));
        Directory.CreateDirectory(Path.Combine(Folder, "own", "papers"));
        Make(Path.Combine(Folder, "game"), @"saves\one.sav");
        Is("a folder of one's own is fine", Why(Path.Combine(Folder, "own", "papers")), null);
        Check("the whole of one's own folder is not", Why(Path.Combine(Folder, "own")) is not null);
        Check("nor what is above it", Why(Folder) is not null);
        Check("where a program says it is installed", Why(Path.Combine(Folder, "game", "saves")) is not null);

        var repo = Box("repo");
        Make(repo, @".git\HEAD");
        Make(repo, @"docs\a.txt");
        Check("a Git repository", Why(repo) is not null);
        Check("and a folder in one", Why(Path.Combine(repo, "docs")) is not null);

        var link = Path.Combine(Box(), "nice name");
        Junction(link, Path.Combine(Folder, "windows", "below"));
        Check("a link to a folder of Windows", Why(link) is not null);
        Is("a program that says it lives in the whole of one's folder closes nothing", OurPlaces(Folder, Path.Combine(Folder, "own")).Refusal(Path.Combine(Folder, "own", "papers"), out _), null);
    }

    private static void MoveToChecks()
    {
        using var world = new World();
        var folder = Box();
        Make(folder, "a.txt");
        var rule = new FolderRule { Folder = folder };
        string? Why(string to) => world.Plan(rule with { To = to }).Refused;
        Check("into Windows", Why(Path.Combine(Folder, "windows", "new")) is not null);
        Check("to another computer", Why(@"\\server\share\x") is not null);
        Check("to a drive that is not there", Why(@"B:\x") is not null);
        Check("to the drive itself", Why(Path.GetPathRoot(Folder)!) is not null);
        Check("below a file", Why(Path.Combine(folder, "a.txt", "x")) is not null);
        Is("to a new folder", Why(Path.Combine(folder, "x", "y")), null);
        Is("nothing was made by asking", In(folder), "a.txt");

        // The folder for the month is a link that leads somewhere else.
        var (to, outside) = (Box("out"), Box("outside"));
        Junction(Path.Combine(to, "Documents"), outside);
        var run = world.Do(rule with { To = to, Sub = SubFolder.Type });
        Is("not through a link that lies in the way", (run!.Done, In(outside), In(folder)), (0, "", "a.txt"));
    }
}
