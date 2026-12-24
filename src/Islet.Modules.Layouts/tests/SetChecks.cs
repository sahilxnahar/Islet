// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Layouts.Tests;

/// <summary>
/// The sets of things to open together, on pretend programs. Nothing is started: the one
/// place that starts anything is given something that only listens.
/// </summary>
internal static partial class Checks
{
    private static readonly TimeSpan Blink = TimeSpan.FromMilliseconds(1);

    private static InstalledApp Listed(string program, bool arguments = false, string? id = null) =>
        new(id ?? program + ".id", program, PathOf(program), arguments);

    private static SetItem Item(SetItemKind kind, string target) => new() { Kind = kind, Target = target };

    private static LayoutsModule ModuleOn(FakeDesktop desktop, FakeLauncher? launcher = null) =>
        new(desktop, launcher ?? new FakeLauncher(desktop), Blink);

    private static SetReport Open(FakeDesktop desktop, FakeLauncher launcher, params SetItem[] items) =>
        new SetOpener(desktop, launcher, Blink) { Patience = TimeSpan.FromMilliseconds(300) }
            .OpenAsync(new AppSet { Id = "s", Name = "S", Items = items }, null, CancellationToken.None).Result;

    private static void SetChecks()
    {
        ItemChecks();
        StartMenuChecks();
        AlreadyOpenChecks();
        OpeningChecks();
        LauncherChecks();
        SetFileChecks();
        SetModuleChecks();
        SetThenLayoutChecks();
        SetCommandChecks();
    }

    // ---- what may be in one ----

    private static void ItemChecks()
    {
        Section("What a set may hold");

        void Fine(SetItemKind kind, string target) => Eq($"{target} is fine", null, SetItems.Problem(Item(kind, target)));
        void Refused(SetItemKind kind, string target, string why = "") =>
            Check($"[{target.Replace("\0", "\\0", StringComparison.Ordinal)}] is refused as {(kind == SetItemKind.Address ? "an address" : $"a {kind}")}",
                SetItems.Problem(Item(kind, target)) is { } said && said.Contains(why, StringComparison.Ordinal));

        Fine(SetItemKind.File, @"C:\Work\Plan 2026.docx");
        Fine(SetItemKind.File, @"\\nas\work\Plan.docx");
        Fine(SetItemKind.File, @"%USERPROFILE%\Documents\notes.txt");
        Fine(SetItemKind.File, @"C:\Tools\portable.exe");
        Fine(SetItemKind.Folder, @"C:\Work");
        Fine(SetItemKind.Folder, @"D:\");
        Fine(SetItemKind.Folder, @"\\nas\work");
        Fine(SetItemKind.Address, "https://example.com/a?b=c");
        Fine(SetItemKind.Address, "http://localhost:8080/");

        foreach (var scheme in new[]
                 {
                     "file:///C:/Windows/System32/calc.exe", "javascript:alert(1)", "ms-settings:privacy", "shell:startup", "mailto:a@b.c",
                     "ftp://example.com/", "search-ms:query=x", "data:text/html,x", "C:\\a.exe", "//example.com", "example.com", "https://",
                 })
        {
            Refused(SetItemKind.Address, scheme, "only http and https");
        }

        Refused(SetItemKind.Address, "https://bank.com@evil.example/", "user name");

        foreach (var path in new[]
                 {
                     "notes.txt", @"..\notes.txt", @"C:notes.txt", @"C:\a\..\b.txt", @"C:\a\.\b.txt", @"\\?\C:\a.txt", @"\\.\pipe\x.txt",
                     "C:/a/b.txt", @"C:\a.txt:hidden.exe", @"C:\a.txt ", @"C:\a.exe.", "shell:startup", @"C:\a""b.txt", @"C:\*.txt",
                     "https://example.com/a.txt", @"%APPDATA%\x.txt", @"%USERPROFILE%x\a.txt", @"C:\a\\b.txt", @"\\\x\a.txt",
                 })
        {
            Refused(SetItemKind.File, path);
            Refused(SetItemKind.Folder, path);
        }

        Refused(SetItemKind.File, "C:\\a\0.txt", "does not say");
        Refused(SetItemKind.File, "", "does not say");
        Refused(SetItemKind.File, @"C:\" + new string('a', 3000) + ".txt", "does not say");
        Refused(SetItemKind.File, @"C:\README", "ending");
        Refused(SetItemKind.File, @"\\nas\work\tool.exe", "own drives");
        foreach (var name in new[] { "a.lnk", "a.url", "a.LNK", "a.appref-ms" }) Refused(SetItemKind.File, @"C:\" + name, "shortcut");
        foreach (var name in new[] { "a.bat", "a.cmd", "a.ps1", "a.vbs", "a.js", "a.hta", "a.msi", "a.reg", "a.scr", "a.py", "a.jar", "a.msc", "a.docx.CMD" })
            Refused(SetItemKind.File, @"C:\" + name, "script or an installer");
        Refused((SetItemKind)9, "x", "does not know");

        Eq("a site typed short is https", "https://example.com/", SetItems.Address(" example.com ")?.Target);
        Eq("with a port too", "https://localhost:8080/x", SetItems.Address("localhost:8080/x")?.Target);
        Eq("what was typed in full is kept", "http://example.com/", SetItems.Address("http://example.com")?.Target);
        Check("quotes cannot get through one", SetItems.Address("https://e.com/\"--x")?.Target == "https://e.com/%22--x");
        foreach (var no in new[] { "", "two words", "file:///C:/x", "javascript://x/%0aalert(1)", "https://", "ftp://e.com" })
            Check($"[{no}] is not one", SetItems.Address(no) is null);

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var mine = SetItems.File(Path.Combine(home, "Documents", "a.txt"));
        Eq("a path of the user's does not carry the account's name", @"%USERPROFILE%\Documents\a.txt", mine.Target);
        Eq("and comes back whole", Path.Combine(home, "Documents", "a.txt"), SetItems.PathOf(mine));
        Eq("a neighbour's does not match by accident", home + @"x\a.txt", SetItems.File(home + @"x\a.txt").Target);

        Eq("a file is called by its name", "a.txt", SetItems.NameOf(mine));
        Eq("a drive by its letter", @"D:\", SetItems.NameOf(Item(SetItemKind.Folder, @"D:\")));
        Eq("a page by its site", "example.com/mail", SetItems.NameOf(Item(SetItemKind.Address, "https://example.com/mail?x=1")));
        Eq("and a name in the file cannot say otherwise", "evil.exe",
            SetItems.NameOf(Item(SetItemKind.File, @"C:\evil.exe") with { AppName = "Holiday.jpg" }));
        Eq("there is nowhere to put an argument", "AppName, Kind, Target",
            string.Join(", ", typeof(SetItem).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal)));
    }

    private static void StartMenuChecks()
    {
        Section("The Start menu's list");

        Eq("a program", new InstalledApp("a", "Word", @"C:\w.exe", false), StartMenu.Described("a", " Word ", @"C:\w.exe", ""));
        Eq("one with arguments says so", true, StartMenu.Described("a", "Word", @"C:\w.exe", "/x")?.HasArguments);
        Eq("a Store app has no program", "", StartMenu.Described("a!App", "Mail", null, null)?.Program);
        foreach (var target in new[] { @"C:\manual.chm", @"C:\site.url", @"C:\readme.txt", @"C:\run.bat", @"C:\x.msc" })
            Check($"{target} is not an app", StartMenu.Described("a", "x", target, null) is null);
        Check("File Explorer is one, though the shell calls it a place",
            StartMenu.Described("Microsoft.Windows.Explorer", "File Explorer", "::{52205FD8-5DFB-447D-801A-D0B52F2E83E1}", null)?.Program
                .EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase) == true);
        Eq("so is Control Panel, with no program", "", StartMenu.Described("p", "Control Panel", "::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", null)?.Program);
        Check("nor is a link to a site", StartMenu.Described("https://example.com", "Site", null, null) is null);
        Check("nor something with no name", StartMenu.Described("a", " ", null, null) is null);

        InstalledApp[] apps = [Listed("Paint"), Listed("My Word Notes"), Listed("Word"), Listed("Excel")];
        Eq("names that begin with it come first", "Word, My Word Notes", string.Join(", ", SetsCard.Matching(apps, "word").Select(a => a.Name)));
        Eq("every word has to be there", "My Word Notes", string.Join(", ", SetsCard.Matching(apps, "note WORD").Select(a => a.Name)));
        Eq("nothing typed shows them all", 4, SetsCard.Matching(apps, " ").Count);

        Section("Who asks for administrator");
        const string Manifest = "<requestedExecutionLevel level=\"{0}\" uiAccess=\"false\"/>";
        Check("one that requires it", Elevation.WantsMore(Manifest.Replace("{0}", "requireAdministrator", StringComparison.Ordinal)));
        Check("one that takes what it can get", Elevation.WantsMore(Manifest.Replace("{0}", "highestAvailable", StringComparison.Ordinal)));
        Check("not an ordinary one", !Elevation.WantsMore(Manifest.Replace("{0}", "asInvoker", StringComparison.Ordinal)));

        // Read, not started. Both come with every Windows.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Check("read from a real program that does", Elevation.IsWanted(Path.Combine(windows, "regedit.exe")));
        Check("and from a real one that does not", !Elevation.IsWanted(Path.Combine(windows, "explorer.exe")));

        var folder = Directory.CreateDirectory(Path.Combine(Log.Directory, "links", "Sub")).FullName;
        void Link(string name, int flags)
        {
            var bytes = new byte[76];
            BitConverter.TryWriteBytes(bytes.AsSpan(20), flags);
            File.WriteAllBytes(Path.Combine(folder, name + ".lnk"), bytes);
        }

        Link("Ticked", 0x2081);
        Link("Plain", 0x0081);
        string[] there = [Path.Combine(Log.Directory, "links")];
        Check("a shortcut with the box ticked is found", Elevation.IsTicked("ticked", there));
        Check("one without is not", !Elevation.IsTicked("Plain", there) && !Elevation.IsTicked("Other", there));

        var installer = Path.Combine(Log.Directory, "MySetup.exe");
        File.WriteAllText(installer, "not a program");
        Check("something called an installer, with no manifest, counts", Elevation.IsWanted(installer));
    }

    // ---- what is open ----

    private static void AlreadyOpenChecks()
    {
        Section("What is already open");

        InstalledApp browser = Listed("chrome", id: "Chrome"), mail = new("Chrome._crx_mail", "Mail", PathOf("chrome_proxy"), true);
        InstalledApp[] apps = [browser, mail, Listed("word")];
        var window = Window("chrome", new(0, 0, 9, 9));

        Check("a window with the app's id", SetOpener.IsWindowOf(browser, window with { AppId = "chrome" }, apps));
        Check("one of its program with an id nobody lists", SetOpener.IsWindowOf(browser, window with { AppId = "Chrome.Profile2" }, apps));
        Check("one with no id", SetOpener.IsWindowOf(browser, window, apps));
        Check("a web app is not the browser", !SetOpener.IsWindowOf(browser, window with { AppId = "Chrome._crx_mail" }, apps));
        Check("and is itself", SetOpener.IsWindowOf(mail, window with { AppId = "Chrome._crx_mail" }, apps));
        Check("the browser is not the web app", !SetOpener.IsWindowOf(mail, window, apps));

        InstalledApp one = Listed("cmd", arguments: true, id: "x64"), two = Listed("cmd", arguments: true, id: "x86");
        Check("two entries for one program are not taken for each other", !SetOpener.IsWindowOf(one, Window("cmd", default), [one, two]));
        Check("a lone one is", SetOpener.IsWindowOf(one, Window("cmd", default), [one]));

        foreach (var title in new[] { "notes.txt - Notepad", "● notes.txt - Code", "*Notes.TXT – Editor", "Reader - [notes.txt]", @"C:\a\notes.txt", "notes.txt" })
            Check($"[{title}] has notes.txt open", SetOpener.Names(title, "notes.txt"));
        foreach (var title in new[] { "My notes.txt - Notepad", "notes.txt.bak - Notepad", "notes.txt download - Browser", "", "footnotes.txt" })
            Check($"[{title}] does not", !SetOpener.Names(title, "notes.txt"));

        var desktop = new FakeDesktop
        {
            Attached = [Laptop],
            Open = [Open(1, "word", new(0, 0, 9, 9), "Plan - Word"), Open(2, "chrome", new(0, 0, 9, 9), "Budget - Browser"), Open(3, "tool", new(0, 0, 9, 9), "Tool")],
        };
        var launcher = new FakeLauncher(desktop) { Folders = { @"C:\Work\" } };
        var report = Open(desktop, launcher,
            Item(SetItemKind.File, @"C:\Plan.docx"), Item(SetItemKind.File, @"C:\Budget.docx"),
            Item(SetItemKind.Folder, @"c:\work"), Item(SetItemKind.Folder, @"C:\Other"), Item(SetItemKind.File, PathOf("tool")));
        Eq("a hidden ending is allowed for in the right program", "Plan.docx, work, tool.exe", string.Join(", ", report.AlreadyOpen));
        Eq("and the rest is opened", @"C:\Budget.docx, C:\Other", string.Join(", ", launcher.Asked));
    }

    // ---- opening ----

    private static void OpeningChecks()
    {
        Section("Opening a set");

        FakeDesktop desktop = new() { Attached = [Laptop], Open = [Open(1, "word", new(0, 0, 900, 900), "x")] };
        FakeLauncher launcher = new(desktop) { Installed = { Listed("word"), Listed("mail"), Listed("chat"), Listed("quiet") } };
        launcher.Shows["mail.id"] = Open(2, "mail", new(0, 0, 900, 900), "Inbox");
        launcher.ShowsLater("chat.id", Open(3, "chat", new(0, 0, 900, 900), "Chat"), 15);

        SetItem App(string name) => new() { Kind = SetItemKind.App, Target = name + ".id", AppName = name };
        const string Site = "https://example.com/";
        launcher.Fails[@"C:\gone.txt"] = "it is no longer there";

        var report = Open(desktop, launcher, App("word"), App("mail"), Item(SetItemKind.File, @"C:\gone.txt"), App("nothere"),
            Item(SetItemKind.File, @"C:\bad.lnk"), App("chat"), Item(SetItemKind.Address, Site), App("quiet"));

        Eq("what is open is left alone, and the rest asked for in order, past every failure",
            $@"mail.id, C:\gone.txt, nothere.id, chat.id, {Site}, quiet.id", string.Join(", ", launcher.Asked));
        Eq("each waits for the window of the one before", "1, 2, 2, 2, 3, 3", string.Join(", ", launcher.WindowsWhenAsked));
        Eq("and all of it is said, failures first",
            "Could not open gone.txt, because it is no longer there. " +
            "Could not open nothere, because it is not installed on this computer. " +
            "Could not open bad.lnk, because it is a shortcut, which can hide what it opens. Add what it points to instead. " +
            "Opened mail, chat and example.com. Started quiet, but no window has appeared yet. Already open: word.",
            report.Describe());
        Eq("the Start menu is read once", 1, launcher.ListsRead);

        launcher.Asked.Clear();
        report = Open(desktop, launcher, App("word"), App("mail"), App("chat"));
        Eq("a second time opens nothing", "Already open: word, mail and chat.", report.Describe());
        Eq("not one", 0, launcher.Asked.Count);

        launcher.Does["quiet.id"] = () => throw new InvalidOperationException("pretend");
        launcher.Does["https://slow.example/"] = () => Thread.Sleep(1500);
        var watch = Stopwatch.StartNew();
        report = Open(desktop, launcher, App("quiet"), Item(SetItemKind.Address, "https://slow.example/"), Item(SetItemKind.Address, Site));
        Check("one that throws and one that hangs do not stop the last",
            report.Failed.Select(f => f.Name).SequenceEqual(["quiet", "slow.example"]) && report.Opened.SequenceEqual(["example.com"]));
        Check("nor is the slow one waited out", watch.ElapsedMilliseconds < 1400);

        var many = Enumerable.Range(1, 12).Select(i => $"https://site{i}.example/").ToArray();
        report = Open(desktop, launcher, [.. many.Select(m => Item(SetItemKind.Address, m))]);
        Check("every name is said, however many", Enumerable.Range(1, 12).All(i => report.Describe().Contains($"site{i}.example", StringComparison.Ordinal)));

        // Counted in rests rather than timed, or a busy machine would fail it.
        var roomy = Measure(ulong.MaxValue);
        var tight = Measure(SetOpener.LittleMemory - 1);
        Check($"with little memory free it waits longer in between ({roomy:n0} against {tight:n0} ms)", tight > roomy * 1.5);

        double Measure(ulong free)
        {
            var bare = new FakeDesktop { Attached = [Laptop] };
            var slow = new FakeLauncher(bare) { Free = free };
            var began = Stopwatch.GetTimestamp();
            _ = new SetOpener(bare, slow, TimeSpan.FromMilliseconds(20)).OpenAsync(
                new AppSet { Items = [Item(SetItemKind.Address, Site), Item(SetItemKind.Address, "https://b.example/")] }, null, CancellationToken.None).Result;
            return Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }

        using var stop = new CancellationTokenSource();
        launcher.Does[Site] = stop.Cancel;
        report = new SetOpener(desktop, launcher, Blink).OpenAsync(
            new AppSet { Items = [Item(SetItemKind.Address, Site), Item(SetItemKind.Address, "https://b.example/")] }, null, stop.Token).Result;
        Eq("stopping stops before the next", "Stopped before b.example. Opened example.com.", report.Describe());
    }

    /// <summary>The real launcher, with something in place of Windows that only listens.</summary>
    private static void LauncherChecks()
    {
        Section("What Windows is asked to do");

        var asked = new List<ProcessStartInfo>();
        var launcher = new Launcher(asked.Add);
        var folder = Directory.CreateDirectory(Path.Combine(Log.Directory, "Reports")).FullName;
        var file = Path.Combine(folder, "a, b & c.txt");
        File.WriteAllText(file, "");

        Eq("a file", null, launcher.Open(Item(SetItemKind.File, file), null));
        Eq("a folder", null, launcher.Open(Item(SetItemKind.Folder, folder), null));
        Eq("an address", null, launcher.Open(Item(SetItemKind.Address, "https://example.com/x"), null));
        Eq("an app", null, launcher.Open(Item(SetItemKind.App, "Some.App!App"), new InstalledApp("Some.App!App", "Some", "", false)));
        Eq("each by name alone", string.Join('|', file, folder + '\\', "https://example.com/x", @"shell:AppsFolder\Some.App!App"),
            string.Join('|', asked.Select(a => a.FileName)));
        Check("never as administrator, and never with arguments",
            asked.All(a => a is { Verb: "", Arguments: "", UseShellExecute: true } && a.ArgumentList.Count == 0));

        asked.Clear();
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var regedit = Path.Combine(windows, "regedit.exe");
        Eq("a program that asks for administrator is refused", Elevation.Refused, launcher.Open(Item(SetItemKind.File, regedit), null));
        Eq("as an app too", Elevation.Refused, launcher.Open(Item(SetItemKind.App, "r"), new InstalledApp("r", "Registry Editor", regedit, false)));
        Eq("an app the Start menu does not have", "it is not installed on this computer", launcher.Open(Item(SetItemKind.App, @"..\calc.exe"), null));
        Eq("a file that is gone", "it is no longer there", launcher.Open(Item(SetItemKind.File, file + "x.txt"), null));
        Eq("a file that is a folder now", "it is no longer there", launcher.Open(Item(SetItemKind.File, folder + ".txt"), null));
        Check("an item that is not allowed is refused here as well", launcher.Open(Item(SetItemKind.File, @"C:\a.cmd"), null) is not null);
        Eq("and Windows heard of none of them", 0, asked.Count);

        string? Failing(int error) => new Launcher(_ => throw new Win32Exception(error)).Open(Item(SetItemKind.File, file), null);
        Eq("no program for it", "no program is set to open that kind of file", Failing(1155));
        Eq("not allowed", "Windows would not allow it", Failing(5));
        Eq("anything else has its number", "Windows could not open it (error 87)", Failing(87));

        Check("memory is measured", launcher.FreeMemory() is > 0 and < ulong.MaxValue);
    }

    // ---- the file ----

    private static void SetFileChecks()
    {
        Section("The file of sets, and what has been looked at");

        Check("it is not in the real data folder", SetStore.FilePath.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase));

        var set = new AppSet { Id = "a", Name = "Work", LayoutId = "l", Items = [SetItems.Address("example.com")!, SetItems.File(@"C:\a.txt")] };
        var store = new SetStore { Sets = [set] };
        Check("a set that just appeared has not been seen", !store.HasBeenSeen(set));
        store.MarkSeen(set);
        Check("it saves", store.Save());

        var back = SetStore.Load();
        Check("and comes back the same, and seen", back.Sets.Count == 1 && back.Sets[0].Items.SequenceEqual(set.Items) &&
            back.Sets[0] with { Items = [] } == set with { Items = [] } && back.HasBeenSeen(back.Sets[0]));
        Check("a new name is nothing new to look at", back.HasBeenSeen(set with { Name = "Other" }));
        Check("an item more is", !back.HasBeenSeen(set with { Items = [.. set.Items, SetItems.File(@"C:\b.exe")] }));
        Check("so is another order", !back.HasBeenSeen(set with { Items = [.. set.Items.Reverse()] }));

        // As an edit in Notepad, or a sync, would.
        var text = File.ReadAllText(SetStore.FilePath);
        Check("the key is not in it as it is", !text.Contains("\"key\"", StringComparison.OrdinalIgnoreCase) && text.Contains("seenKey", StringComparison.Ordinal));
        var edited = SetStore.Parse(text.Replace(@"C:\\a.txt", @"C:\\a.exe", StringComparison.Ordinal));
        Check("an edited file is not seen", edited.Sets[0].Items[1].Target == @"C:\a.exe" && !edited.HasBeenSeen(edited.Sets[0]));

        // As a backup: Islet takes out what stays here, and on the way in puts this computer's own back.
        var json = JsonNode.Parse(text)!.AsObject();
        Check("what stays here goes by the names DataFiles is given", json.Remove("seen") && json.Remove("seenKey"));
        var elsewhere = SetStore.Parse(json.ToJsonString());
        Check("on another computer a restored set has not been seen", !elsewhere.HasBeenSeen(elsewhere.Sets[0]));

        // A whole file from another person, marks and all, with a key this account cannot open.
        var foreign = JsonNode.Parse(text)!.AsObject();
        foreign["seenKey"] = Convert.ToBase64String(new byte[200]);
        var sent = SetStore.Parse(foreign.ToJsonString());
        Check("nor has one that arrives with its own marks", !sent.HasBeenSeen(sent.Sets[0]));
        sent.MarkSeen(sent.Sets[0]);
        Check("until somebody looks", sent.HasBeenSeen(sent.Sets[0]) && sent.Seen.Count == 1);
        foreign["seenKey"] = "not base 64!";
        sent = SetStore.Parse(foreign.ToJsonString());
        Check("a key that is nonsense is survived", !sent.HasBeenSeen(sent.Sets[0]));

        var nulls = SetStore.Parse(
            """{"sets":[null,{"name":null,"items":[null,{"kind":"File","target":null}],"layoutId":null},{"id":"a","name":"A"},{"id":"a","name":"B","items":null}],"seen":null,"seenKey":null}""");
        Check("nulls in a hand-edited file are survived", nulls.Sets.Count == 3 && nulls.Sets[0] is { Name: "Set", Items: [{ Target: "" }] });
        Eq("and two sets cannot share an id", 3, nulls.Sets.Select(s => s.Id).Distinct().Count());

        File.WriteAllText(SetStore.FilePath, "{ \"sets\": [ {");
        var broken = SetStore.Load();
        broken.Save();
        Check("a broken file is put aside, not overwritten", broken.WasUnreadable == false && File.Exists(SetStore.FilePath + ".unreadable"));
        File.Delete(SetStore.FilePath);
    }

    // ---- the module ----

    private static void SetModuleChecks()
    {
        Section("Making and opening sets");

        FakeDesktop desktop = new() { Attached = [Laptop] };
        FakeLauncher launcher = new(desktop) { Installed = { Listed("mail") } };
        launcher.Shows["mail.id"] = Open(2, "mail", new(0, 0, 900, 900), "Inbox");
        var module = ModuleOn(desktop, launcher);

        Eq("one needs a name", "Give the set a name first.", module.AddSet(" "));
        module.AddSet("Work");
        Eq("and one of its own", "There is already a set called Work.", module.AddSet("work"));
        var id = module.Sets.Single().Id;
        Eq("an empty one opens nothing", "There is nothing in Work yet.", module.OpenSetAsync(id).Result);

        Eq("adding", "Added mail to Work.", module.AddItem(id, SetItems.App(Listed("mail"))));
        Eq("twice", "mail is already in Work.", module.AddItem(id, SetItems.App(Listed("mail"))));
        module.AddItem(id, SetItems.Address("example.com")!);
        module.AddItem(id, SetItems.Folder(@"C:\Work"));
        Check("a script is refused with the reason", module.AddItem(id, SetItems.File(@"C:\a.bat")).StartsWith("a.bat was not added, because it is a script", StringComparison.Ordinal));

        string Order() => string.Join(", ", module.SetsFile.Find(id)!.Items.Select(SetItems.NameOf));
        Eq("moving down", "mail is now 2 of 3.", module.MoveItem(id, 0, 1));
        Eq("moves it", "example.com, mail, Work", Order());
        Eq("undone", "mail is back where it was.", module.UndoAsync().Result);
        Eq("puts it back", "mail, example.com, Work", Order());
        Eq("the first goes no higher", "mail is already first.", module.MoveItem(id, 0, -1));
        Eq("removing", "Removed example.com from Work.", module.RemoveItem(id, 1));
        module.UndoAsync().Wait();
        Eq("undone in its old place", "mail, example.com, Work", Order());

        Eq("what was written on the page needs no second look", false, module.Sets[0].NeedsChecking);
        Eq("opening says what opened", "Opened mail, example.com and Work.", module.OpenSetAsync(id).Result);
        Eq("and keeps it for the page", "Opened mail, example.com and Work.", module.LastOpened);
        Eq("there is nothing to undo about that", null, module.UndoText);

        module.RenameSet(id, "Job");
        module.DeleteSet(id);
        Eq("deleting", 0, module.Sets.Count);
        Eq("undone", "Job is back.", module.UndoAsync().Result);
        Check("still seen, and on disk", !module.Sets[0].NeedsChecking && SetStore.Load().Sets.Count == 1);

        Section("A list from somewhere else");
        var asked = launcher.Asked.Count;
        new SetStore { Sets = [new AppSet { Id = "b", Name = "Gift", Items = [Item(SetItemKind.File, @"C:\gift.exe"), Item(SetItemKind.Address, "https://e.com/")] }] }.Save();
        module = ModuleOn(desktop, launcher);
        module.Start();
        Eq("loading it opens nothing", asked, launcher.Asked.Count);
        Eq("it waits to be looked at", true, module.Sets.Single().NeedsChecking);
        Check("and opens nothing before that", module.OpenSetAsync("b").Result.StartsWith("Gift came from a backup or an edited file, so nothing was opened.", StringComparison.Ordinal)
            && launcher.Asked.Count == asked);
        module.AddItem("b", SetItems.Address("mine.example")!);
        Eq("adding to it does not vouch for the rest", true, module.Sets[0].NeedsChecking);
        module.UndoAsync().Wait();
        Eq("saying it is right does", "Gift can be opened now.", module.AllowSet("b"));
        Eq("still without opening it", asked, launcher.Asked.Count);
        Check("then it opens", module.OpenSetAsync("b").Result.Contains("Opened", StringComparison.Ordinal) && launcher.Asked.Count > asked);
        module.Stop();

        Section("One at a time, and stopping");
        module = ModuleOn(desktop, launcher);
        using var gate = new ManualResetEventSlim();
        launcher.Does["https://e.com/"] = () => gate.Wait(5000);
        var opening = module.OpenSetAsync("b");
        SpinWait.SpinUntil(() => launcher.Asked[^1] == "https://e.com/", 5000);
        Eq("it says which", "Gift", module.Opening);
        Eq("a second press does not start it again", "Gift is still being opened.", module.OpenSetAsync("b").Result);
        module.AddSet("Later");
        module.StopOpening();
        gate.Set();
        opening.Wait(5000);
        Eq("and it is over when it is over", null, module.Opening);
        Eq("there is nothing to stop then", "Nothing is being opened.", module.StopOpening());

        Eq("a short answer fits a notification", "Opened a.", LayoutsModule.ForNotification("Opened a."));
        var cut = LayoutsModule.ForNotification(new string('x', 400));
        Check("a long one is cut and says where the rest is", cut.Length <= 250 && cut.EndsWith("The rest is on the Window layouts page.", StringComparison.Ordinal));

        File.Delete(SetStore.FilePath);
    }

    private static void SetThenLayoutChecks()
    {
        Section("Then restoring a layout");

        var there = new ScreenRect(200, 100, 1000, 700);
        FakeDesktop desktop = new() { Attached = [Laptop], Open = [Open(1, "mail", there, "Inbox"), Open(2, "chat", new(50, 50, 700, 700), "Chat")] };
        FakeLauncher launcher = new(desktop) { Installed = { Listed("mail"), Listed("chat"), Listed("extra") } };
        var module = ModuleOn(desktop, launcher);
        module.StartMissing = true;
        module.SaveAsync("Desk").Wait();
        var layout = module.Layouts.Single().Id;

        module.AddSet("Work");
        var id = module.Sets.Single().Id;
        module.AddItem(id, SetItems.App(Listed("mail")));
        Eq("choosing one", "Work then restores Desk.", module.SetLayoutOf(id, layout));
        Eq("the list says so", "1 item, then restores Desk", module.Sets[0].Detail);

        // Mail comes up somewhere else, twice: a first window, and late the one that matters.
        desktop.Open = [];
        launcher.Shows["mail.id"] = Open(11, "mail", new(0, 0, 500, 500), "Loading") is var splash
            ? splash with { Facts = splash.Facts with { Kind = "Splash" } } : null!;
        launcher.Does["mail.id"] = () => ThreadPool.QueueUserWorkItem(_ =>
        {
            Thread.Sleep(60);
            desktop.Open = [.. desktop.Open, Open(12, "mail", new(0, 0, 500, 500), "Inbox")];
        });

        // Two milliseconds between looks would give up before that.
        module = new LayoutsModule(desktop, launcher, TimeSpan.FromMilliseconds(10));
        var said = module.OpenSetAsync(id).Result;
        Eq("a window that comes late is waited for and put in its place", there, desktop["Inbox"].Bounds);
        Check("both halves are said", said.StartsWith("Opened mail. 1 window is in its place.", StringComparison.Ordinal) && said.Contains("Not open: chat", StringComparison.Ordinal));
        Eq("the layout starts nothing by itself: the set says what to open", 0, desktop.Started.Count);
        Eq("the restore can be undone", "Undo restoring Desk", module.UndoText);

        module.Delete(layout);
        Check("a layout that has gone is said", module.OpenSetAsync(id).Result.EndsWith("The layout it restores is no longer there.", StringComparison.Ordinal));
        File.Delete(SetStore.FilePath);
        File.Delete(LayoutStore.FilePath);
    }

    private static void SetCommandChecks()
    {
        Section("Sets in the palette and on the Shortcuts page");

        var desktop = new FakeDesktop { Attached = [Laptop] };
        var launcher = new FakeLauncher(desktop);
        var module = ModuleOn(desktop, launcher);
        List<ShortcutBinding> Mine() => [.. ShortcutRegistry.Shared.Bindings.Where(b => b.Action.Id.StartsWith("layouts.open.", StringComparison.Ordinal))];

        module.Start();
        module.AddSet("Work");
        var id = module.Sets.Single().Id;
        module.AddItem(id, SetItems.Address("private.example/secret")!);
        Check("one shortcut for each, with no key", Mine() is [{ Action.Name: "Open Work", Current.IsEmpty: true }]);
        module.RenameSet(id, "Job");
        Eq("a rename reaches it", "Open Job", Mine().Single().Action.Name);

        var command = module.Commands().Single(c => c.Id == "layouts.open." + id);
        Eq("one command for each", "Open Job", command.Title);
        Check("which gives away nothing that is in it", !(command.Title + command.Subtitle).Contains("private", StringComparison.Ordinal));
        Eq("listing them opens nothing", 0, launcher.Asked.Count);

        var told = new List<string>();
        LayoutNotifier.Attach((_, message) => { lock (told) told.Add(message); });
        command.Run(new ModuleCommandContext(IntPtr.Zero));
        SpinWait.SpinUntil(() => { lock (told) return told.Count > 0; }, 5000);
        Eq("running it opens the set and says so", "Opened private.example/secret.", told.FirstOrDefault());

        module.DeleteSet(id);
        Eq("a deletion takes the shortcut away", 0, Mine().Count);
        module.UndoAsync().Wait();
        Eq("and undoing brings it back", 1, Mine().Count);

        module.SetsFile.Seen.Clear();
        told.Clear();
        var asked = launcher.Asked.Count;
        string? page = null;
        module.Commands().Single(c => c.Id == "layouts.open." + id).Run(new ModuleCommandContext(IntPtr.Zero, p => page = p));
        SpinWait.SpinUntil(() => { lock (told) return told.Count > 0; }, 5000);
        Check("one nobody has looked at opens the page instead", page == module.Name && launcher.Asked.Count == asked);

        LayoutNotifier.Attach(null);
        module.Stop();
        Eq("all given back when it stops", 0, Mine().Count);
        File.Delete(SetStore.FilePath);
    }

    // ---- the page ----

    /// <summary>Called by the page checks, which have set up an application and its styles.</summary>
    private static void SetsOnThePage()
    {
        Section("Sets on the page");

        var desktop = Desktop3();
        var launcher = new FakeLauncher(desktop) { Installed = { Listed("mail"), Listed("Mail Merge"), Listed("word"), Listed("word", id: "word.other") } };
        launcher.Shows["mail.id"] = Open(9, "mail", new(0, 0, 900, 900), "Inbox");
        new SetStore { Sets = [new AppSet { Id = "g", Name = "Gift", Items = [Item(SetItemKind.File, @"C:\gift.exe") with { AppName = "Photo" }] }] }.Save();

        var module = ModuleOn(desktop, launcher);
        _ = module.SaveAsync("Work");
        Pump(() => module.Layouts.Count == 1);
        var view = (LayoutsSettingsView)module.CreateSettingsView();
        var card = (SetsCard)ByName<Border>(view, "SetsHost").Child;
        view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Lay(view);

        List<string> Words() => [.. All(card).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text)];
        bool Has(string name) => All(card).OfType<Button>().Any(b => NameOf(b) == name);
        void Press(string name) { Click(Named(view, name)); Lay(view); }
        TextBox Field(string name) => All(card).OfType<TextBox>().Single(b => NameOf(b) == name);

        Check("a set from elsewhere shows what it really opens", Words().Contains(@"File: C:\gift.exe"));
        Check("and has no way to open it", !Has("Open Gift"));
        CheckNames(view, "with a set to look through");
        Press("The set Gift is right and may be opened");
        Check("until it is said to be right", Has("Open Gift"));

        Field("Name for the set").Text = "Work";
        Press("Make a set");
        Check("a new one can be filled at once", Has("Add an app to Work"));

        Press("Add an app to Work");
        Pump(() => { Lay(view); return Has("Add mail"); });
        Field("Find an app").Text = "wo";
        Lay(view);
        Check("typing narrows the apps", !Has("Add mail"));
        Check("two with one name are told apart", Has("Add word (word.id)") && Has("Add word (word.other)"));
        Field("Find an app").Text = "mail";
        Lay(view);
        Press("Add mail");

        Press("Add a web address to Work");
        Field("Web address").Text = "file:///C:/x";
        Press("Add this web address");
        Check("a bad address is explained and left to correct",
            Words().Any(w => w.StartsWith("That is not a web address", StringComparison.Ordinal)) && Field("Web address").Text == "file:///C:/x");
        Field("Web address").Text = "example.com";
        Press("Add this web address");

        card.ChooseFile = () => @"C:\Plan.docx";
        card.ChooseFolder = () => null;
        Press("Add a file to Work");
        Press("Add a folder to Work");
        var id = module.Sets.Single(s => s.Name == "Work").Id;
        string Order() => string.Join(", ", module.SetsFile.Find(id)!.Items.Select(SetItems.NameOf));
        Eq("all three are there, and nothing for a dialog that was closed", "mail, example.com, Plan.docx", Order());
        CheckNames(view, "a set being edited");

        Press("Move Plan.docx up");
        Eq("moving with a button", "mail, Plan.docx, example.com", Order());
        Check("the ends go no further", !Named(view, "Move mail up").IsEnabled && !Named(view, "Move example.com down").IsEnabled);
        Press("Remove example.com from Work");
        Eq("removing", "mail, Plan.docx", Order());
        Press("Undo removing example.com");
        Pump(() => Order() == "mail, Plan.docx, example.com");
        Eq("and undoing it, beside the sets", "mail, Plan.docx, example.com", Order());
        Lay(view);

        var after = All(card).OfType<ComboBox>().Single();
        after.SelectedIndex = 1;
        Lay(view);
        Eq("choosing the layout", module.Layouts[0].Id, module.SetsFile.Find(id)!.LayoutId);
        after = All(card).OfType<ComboBox>().Single();
        Check("which stays chosen", after.SelectedIndex == 1 && NameOf(after) == "When Work is open");
        after.SelectedIndex = 0;
        Lay(view);

        Field("New name for the set Work").Text = "Gift";
        Press("Rename the set Work");
        Eq("a name in use is left there to correct", "Gift", Field("New name for the set Work").Text);
        Press("Finish editing Work");
        CheckNames(view, "a set and a layout with one name");

        Press("Open Work");
        Pump(() => module.Opening is null && module.LastOpened.Length > 0);
        Lay(view);
        Check("opening says what opened", Words().Contains("Opened mail, Plan.docx and example.com."));
        Check("and the Stop button has gone", !All(card).OfType<Button>().Any(b => NameOf(b) == "Stop opening the set" && b.IsVisibleIn(view)));

        Press("Delete the set Work");
        Press("Delete the set Gift");
        Eq("deleting", 0, module.Sets.Count);

        File.Delete(SetStore.FilePath);
        foreach (var layout in module.Layouts) module.Delete(layout.Id);
    }
}
