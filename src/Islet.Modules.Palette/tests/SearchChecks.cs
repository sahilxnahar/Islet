// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette.Search;
using static Islet.Modules.Palette.Tests.Checks;

namespace Islet.Modules.Palette.Tests;

/// <summary>
/// Checks for finding apps and files, against a pretend Start menu, a pretend index and
/// files made for the purpose. Nothing is started: what would have been is written down.
/// </summary>
internal static class SearchChecks
{
    /// <summary>A name nobody has, so that finding it where it should not be means something.</summary>
    private const string Secret = "Quillfeather";

    private static readonly List<ProcessStartInfo> Started = [];
    private static readonly List<string> Revealed = [];
    private static Exception? _refusal;

    public static void Run(IReadOnlyList<PaletteCommand> everything)
    {
        var (start, reveal) = (Opening.Start, Opening.Reveal);
        Opening.Start = info =>
        {
            lock (Started) Started.Add(info);
            if (_refusal is { } refusal) throw refusal;
        };
        Opening.Reveal = path =>
        {
            lock (Revealed) Revealed.Add(path);
            return true;
        };

        try
        {
            AppChecks(everything);
            AppWindowChecks();
            QueryChecks();
            QuestionToTheIndexChecks();
            OrderChecks();
            StillnessChecks();
            OvertakenChecks();
            TroubleChecks();
            AskingChecks();
            OpeningChecks();
            PrivacyChecks();
            SettingsChecks();
        }
        finally
        {
            (Opening.Start, Opening.Reveal) = (start, reveal);
        }
    }

    // ---- apps ----

    private static readonly InstalledApp[] Apps =
    [
        App("Visual Studio Code", "Code.exe"),
        App("Visual Studio 2026", "devenv.exe"),
        App("Google Chrome", "chrome.exe"),
        App("Word", "WINWORD.EXE"),
        App("Excel", "EXCEL.EXE"),
        App("Character Map", "charmap.exe"),
        App("Command Prompt", "cmd.exe"),
        App("PowerToys (Preview)", "PowerToys.exe"),
        App("Windows PowerShell ISE", "PowerShell_ISE.exe"),
        App("7-Zip File Manager", "7zFM.exe"),
        App("Git Bash", "git-bash.exe"),
        App("Task Manager", "taskmgr.exe"),
        App("Disk Cleanup", "cleanmgr.exe"),
        App("OBS Studio (64bit)", "obs64.exe"),
        Store("Settings"), Store("Calculator"), Store("Camera"), Store("Clock"), Store("Photos"),
        Store("Microsoft Clipchamp"), Store("Snipping Tool"), Store("Sound Recorder"), Store("Microsoft To Do"),
        Store("Quick Assist"), Store("Media Player"), Store("Weather"), Store("Windows Security"),
        AppList.Described("node.docs", "Node.js documentation", "https://nodejs.org/"),
        AppList.Described("Store!Notepad", "Notepad", null, packagedDesktop: true),
    ];

    private static InstalledApp App(string name, string program) =>
        AppList.Described($@"C:\Program Files\{name}\{program}", name, $@"C:\Program Files\{name}\{program}");

    private static InstalledApp Store(string name) => AppList.Described($"Store.{name}!App", name, null);

    private static void AppChecks(IReadOnlyList<PaletteCommand> everything)
    {
        Section("Finding apps");

        var list = Filled(Apps);

        (string Typed, string App)[] wanted =
        [
            ("vsc", "Visual Studio Code"),
            ("VSC", "Visual Studio Code"),
            ("vs code", "Visual Studio Code"),
            ("visual code", "Visual Studio Code"),
            ("chrome", "Google Chrome"),
            ("gc", "Google Chrome"),
            ("goo", "Google Chrome"),
            ("word", "Word"),
            ("winword", "Word"),
            ("exc", "Excel"),
            ("charmap", "Character Map"),
            ("cmd", "Command Prompt"),
            ("pt", "PowerToys (Preview)"),
            ("ise", "Windows PowerShell ISE"),
            ("7z", "7-Zip File Manager"),
            ("git bash", "Git Bash"),
            ("task man", "Task Manager"),
            ("obs", "OBS Studio (64bit)"),
            ("calc", "Calculator"),
            ("notepad", "Notepad"),
            ("snipp tool", "Snipping Tool"),
            ("todo", "Microsoft To Do"),
            ("vscode", "Visual Studio Code"),
            ("vs", "Visual Studio 2026"),
            ("tm", "Task Manager"),
        ];

        foreach (var (typed, app) in wanted)
        {
            var got = Ranked(everything, list, typed);
            Check($"\"{typed}\" finds {app}", got.Count > 0 && got[0].Title == app, Titles(got));
        }

        foreach (var (typed, id) in Wanted)
        {
            var got = Ranked(everything, list, typed);
            Check($"with apps in the list \"{typed}\" still finds {id}", got.Count > 0 && got[0].Id == id, Titles(got));
        }

        Check("three letters in any order at all are not an app", AppMatch.Score(Apps[0], "vlc") is null && AppMatch.Score(Apps[2], "gle c h") is null);
        Check("nor is one letter in the middle of a name", AppMatch.Score(Apps[2], "h") is null);
        Check("every word typed has to fit", AppMatch.Score(Apps[0], "visual mango") is null);

        Check("a program can be run as administrator", Apps[0].CanElevate && Rows(list, "vsc")[0].Second is { Name: "run as administrator" });
        Check("so can a desktop program that came as a package", Rows(list, "notepad")[0].Second is not null);
        Check("a Store app cannot", Rows(list, "calculator")[0].Second is null);
        Check("nor can a link to a web page", Rows(list, "node.js doc")[0].Second is null);
        Check("a console and a batch file can", AppList.Described("a", "a", @"C:\a.MSC").CanElevate && AppList.Described("a", "a", @"C:\a.cmd").CanElevate);
        Check("it is said aloud", Rows(list, "vsc")[0].Spoken.EndsWith("Control Enter to run as administrator", StringComparison.Ordinal));

        var ids = Apps.Select(app => app.CommandId).ToList();
        Check("each has an id of its own", ids.Distinct().Count() == Apps.Length);
        Check("that says nothing about it", ids.All(id => id.Length == 20 && !id.Contains('\\', StringComparison.Ordinal)));
        Check("and is the same next time", App("Word", "WINWORD.EXE").CommandId == Apps[3].CommandId);

        Check("with nothing typed there are no apps", !list.For(string.Empty, _ => -1, _ => null).Any());
        var lately = list.For(string.Empty, id => id == Apps[3].CommandId ? 0 : -1, _ => null).ToList();
        Check("except one used lately", lately is [({ Title: "Word" }, _)]);
        var studio = Ranked([], list, "visual", id => id == Apps[1].CommandId ? 0 : -1);
        Check("and the one used lately wins a near thing", studio[0].Title == "Visual Studio 2026", Titles(studio));

        // "note" is the scratchpad, until somebody goes past it to Notepad.
        var note = Ranked(everything, list, "note");
        Check("the app is right under the command it gave way to", note[1].Title == "Notepad", Titles(note));
        note = Ranked(everything, list, "note", id => id == Apps[^1].CommandId ? 3 : -1);
        Check("and first once it has been chosen", note[0].Title == "Notepad", Titles(note));
        note = Ranked(everything, list, "note", id => id == Apps[^1].CommandId ? 3 : id == "shelf.scratchpad" ? 1 : -1);
        Check("until the command is again", note[0].Id == "shelf.scratchpad", Titles(note));

        // The list is read again, and what cannot be right is not believed.
        IReadOnlyList<InstalledApp> now = [Apps[3]];
        var told = 0;
        var changing = new AppList(() => now);
        Read(changing, () => told++);
        Read(changing, () => told++);
        Check("reading the same list again is not news", told == 1, $"{told}");
        now = [Apps[3], Apps[4]];
        Read(changing, () => told++);
        Check("something installed is there at the next opening", told == 2 && changing.Apps.Count == 2);
        now = [];
        Read(changing, () => told++);
        Check("an empty answer is not a computer without apps", told == 2 && changing.Apps.Count == 2);
        var failing = new AppList(() => throw new InvalidOperationException(Secret));
        Read(failing, () => told++);
        Check("a shell that fails leaves no apps and no crash", failing.Apps.Count == 0 && told == 2);
    }

    private static void AppWindowChecks()
    {
        Section("Apps in the palette");

        var gate = new ManualResetEventSlim();
        var window = Window(null, new AppList(() =>
        {
            gate.Wait(5000);
            return Apps;
        }));

        window.Query.Text = "e";
        window.Query.Text = "excel";
        Check("before the list is read there is nothing", Shown(window).Count == 0 && window.Empty.Text == "Nothing matches that.");
        gate.Set();
        Check("and then there is", Until(() => Shown(window) is [{ Title: "Excel" }]), Titles(Shown(window)));
        Check("chosen already, as the only one", window.Results.SelectedIndex == 0);
        Check("the footer says what Enter and Ctrl+Enter do",
            window.Footer.Text.Contains("Enter to open", StringComparison.Ordinal)
            && window.Footer.Text.Contains("Ctrl+Enter to run as administrator", StringComparison.Ordinal), window.Footer.Text);

        Clear();
        window.Accept();
        Check("Enter starts it", Until(() => Started.Count == 1)
            && Started[0] is { UseShellExecute: true, Verb: "" } && Started[0].FileName == "shell:AppsFolder\\" + Apps[4].Id);
        Until(() => Shown(window).Count == 0);

        window.Load(0);
        window.Query.Text = "excel";
        Clear();
        window.Accept(second: true);
        Check("Ctrl+Enter asks Windows for an administrator", Until(() => Started.Count == 1) && Started[0].Verb == "runas");
        Until(() => Shown(window).Count == 0);

        window.Load(0);
        window.Query.Text = "calculator";
        Check("the footer does not offer it for a Store app", !window.Footer.Text.Contains("Ctrl+Enter", StringComparison.Ordinal));
        Clear();
        window.Accept(second: true);
        Settle();
        Check("and Ctrl+Enter does nothing there, not the other thing", Started.Count == 0 && Shown(window).Count > 0);

        window.Accept();
        window.Accept();
        window.Accept();
        Settle();
        Check("three times Enter is once", Started.Count == 1, $"{Started.Count}");
        window.Close();
    }

    // ---- files: what is asked ----

    private static void QueryChecks()
    {
        Section("What is worth asking the index");

        foreach (var typed in new[] { "", "r", " r ", "\"*", "??", "- -", "a b c d e f g", new string('x', 101), "..", "\ud83d\ude00" })
            Check($"not \"{(typed.Length > 20 ? "a hundred and one letters" : typed)}\"", FileQuery.From(typed) is null);

        Check("two letters are", FileQuery.From("re") is not null);
        Check("in Hindi too", FileQuery.From("\u0930\u093f\u092a\u094b\u0930\u094d\u091f") is { Words.Count: 1 });
        Check("what the index would take for an order is taken out", FileQuery.From("a\"b* ?c") is { Text: "a b c", Words.Count: 3 });

        static bool Fits(string typed, string name) => FileQuery.From(typed)!.Score(At(name), Now) is not null;
        Check("a name is found by its beginning", Fits("rep", "Report.docx"));
        Check("by its middle", Fits("port", "Report.docx"));
        Check("by two words in either order", Fits("budget 2026", "2026 budget.xlsx") && Fits("2026 budget", "2026 budget.xlsx"));
        Check("by its ending", Fits("report docx", "Report.docx"));
        Check("without the accents", Fits("resume", "Résumé.pdf"));
        Check("not by its folder", !Fits("docs", "Report.docx"));
        Check("not by half the words", !Fits("report mango", "Report.docx"));

        Check("a path is made of what the index gives", WindowsIndex.PathOf("file:C:/Users/me/100% a#b.txt") == @"C:\Users\me\100% a#b.txt");
        Check("with slashes in front as well", WindowsIndex.PathOf("file:///D:/x.txt") == @"D:\x.txt");
        Check("and on another computer", WindowsIndex.PathOf("file://server/share/x.txt") == @"\\server\share\x.txt");
        Check("nothing else is a file", WindowsIndex.PathOf("mapi://x") is null && WindowsIndex.PathOf("file:x.txt") is null);
    }

    private static void QuestionToTheIndexChecks()
    {
        Section("How the index is asked");

        static string Sql(string typed, Reach reach) => WindowsIndex.Question(FileQuery.From(typed)!, reach, 60);
        Check("by the words of a name", Sql("tax 2026", Reach.Words).Contains(
            "CONTAINS(System.FileName, '\"tax*\"') AND CONTAINS(System.FileName, '\"2026*\"')", StringComparison.Ordinal));
        Check("only for files, and not for all of them",
            Sql("tax", Reach.Words) is var sql && sql.StartsWith("SELECT TOP 60 ", StringComparison.Ordinal) && sql.Contains("SCOPE='file:'", StringComparison.Ordinal));
        Check("signs that stand for others stand for themselves",
            Sql("a%b_c[d", Reach.Anywhere).Contains("LIKE '%a[%]b[_]c[[]d%'", StringComparison.Ordinal));

        foreach (var nasty in new[] { "it's", "x') OR (1=1", "'; DROP", "''", "a\"') --", "x*\"' OR 'a'='a" })
        {
            foreach (var reach in Enum.GetValues<Reach>())
            {
                if (FileQuery.From(nasty) is not { } query) continue;
                var asked = WindowsIndex.Question(query, reach, 60);
                Check($"{nasty} by {reach} stays inside its quotes", OutsideQuotes(asked) == OutsideQuotes(SameShape(query, reach)), asked);
            }
        }

        // The question with every word replaced by an innocent one.
        static string SameShape(FileQuery query, Reach reach) =>
            WindowsIndex.Question(FileQuery.From(string.Join(' ', query.Words.Select(_ => "abc")))!, reach, 60);

        static string OutsideQuotes(string sql) =>
            string.Concat(sql.Replace("''", string.Empty, StringComparison.Ordinal).Split('\'').Where((_, i) => i % 2 == 0));
    }

    // ---- files: how they are shown ----

    private static void OrderChecks()
    {
        Section("Files come last, and best first");

        var index = new Pretend(
            At("notes about word.txt"), At("Word.docx"), At("crossword.png"), At("word list.txt", days: 400),
            At(@"node_modules\word\word.js"), Folder("Word"));
        var window = Window(index, Filled(Apps));
        window.Query.Text = "word";
        Check("what is known already is there at once", Shown(window) is [{ Title: "Word", Subtitle: "App" }, ..]);
        Check("and no file yet", Shown(window).All(row => row.File is null));

        Finished(window);
        var shown = Shown(window);
        var firstFile = shown.FindIndex(row => row.File is not null);
        Check("files are found", firstFile > 0, Titles(shown));
        Check("below every app and command", shown.Skip(firstFile).TakeWhile(row => row.File is not null).Count() == index.Files.Length, Titles(shown));
        var files = shown.Where(row => row.File is not null).Select(row => row.Title).ToList();
        Check("the very name first", files[0] is "Word.docx" or "Word" && files[1] is "Word.docx" or "Word", string.Join(", ", files));
        Check("what a package manager left behind last of those", files.IndexOf("word.js") > files.IndexOf("word list.txt"), string.Join(", ", files));
        Check("and a word in the middle of another after that", files[^1] == "crossword.png", string.Join(", ", files));
        Check("each says where it is", shown[firstFile].Subtitle == @"C:\Pretend");
        window.Close();

        index = new Pretend(Enumerable.Range(0, 80).Select(i => At($"report {i}.txt")).Append(At("report.pdf", days: 900)).ToArray());
        window = Window(index);
        window.Query.Text = "report";
        Finished(window);
        Check("an old one with the very name is found among many new ones", Shown(window).First(row => row.File is not null).Title == "report.pdf", Titles(Shown(window)));
        Check("and there are no more than were asked for", Shown(window).Count == new PaletteSettings().MaxResults);
        window.Close();

        // Sums, ports and nothing at all.
        index = new Pretend(At("12.txt"), At("port 80.txt"), At("portfolio.pdf"));
        window = Window(index);
        foreach (var typed in new[] { "", "12+12", "12", "port", "port 80", ":80" })
        {
            window.Query.Text = typed;
            Settle();
        }

        Check("a sum and a port are not looked for among files", index.Asked.Count == 0 || index.Asked.All(asked => asked == "12"), string.Join(", ", index.Asked));
        window.Query.Text = "portf";
        Finished(window);
        Check("a portfolio is", Shown(window).Exists(row => row.Title == "portfolio.pdf"));
        window.Close();
    }

    private static void StillnessChecks()
    {
        Section("Nothing moves under a finger");

        // More near misses among the commands than there are rows.
        var many = Enumerable.Range(0, 20).Select(i => AppList.Described($"a{i}!x", $"Report builder {i}", null)).ToArray();
        var index = new Pretend(At("report one.txt"), At("report two.txt"), At("myreport.txt")) { Slow = new ManualResetEventSlim() };
        var window = Window(index, Filled(many));
        window.Query.Text = "report";
        var before = Shown(window);
        Check("room is kept for files", before.Count == new PaletteSettings().MaxResults - 4, $"{before.Count}");

        window.Results.SelectedIndex = 2;
        var chosen = window.Results.SelectedItem;
        index.Slow.Set();
        Finished(window);
        var after = Shown(window);
        Check("no row that was there has moved", after.Take(before.Count).SequenceEqual(before));
        Check("the one chosen is still chosen", ReferenceEquals(window.Results.SelectedItem, chosen) && window.Results.SelectedIndex == 2);
        Check("the files are below", after.Skip(before.Count).Take(3).All(row => row.File is not null), Titles(after));
        Check("and the room left over is used", after.Count == new PaletteSettings().MaxResults && after[^1].File is null, Titles(after));

        // The next key: a file that still fits does not blink.
        index.Slow = new ManualResetEventSlim();
        window.Query.Text = "report on";
        Check("a file that still fits stays at the next key", Shown(window).Exists(row => row.Title == "report one.txt"));
        Check("one that does not goes at once", !Shown(window).Exists(row => row.Title is "report two.txt" or "myreport.txt"));
        index.Slow.Set();
        Finished(window);
        Check("and is not there twice", Shown(window).Count(row => row.Title == "report one.txt") == 1);
        window.Close();

        // Nothing but files.
        index = new Pretend(At(Secret + ".txt")) { Slow = new ManualResetEventSlim() };
        window = Window(index);
        window.Query.Text = Secret;
        Check("while there is nothing yet it says that it is looking", window.Empty.Text.StartsWith("Looking", StringComparison.Ordinal));
        window.Accept();
        Settle();
        Check("Enter then does nothing", !Started.Exists(info => info.FileName.Contains(Secret, StringComparison.Ordinal)));
        index.Slow.Set();
        Finished(window);
        Check("the first to arrive is chosen", window.Results.SelectedIndex == 0 && window.Empty.Visibility == System.Windows.Visibility.Collapsed);
        window.Query.Text = "zzzq";
        Finished(window);
        Check("and when there is nothing it says so", Shown(window).Count == 0 && window.Empty.Text == "Nothing matches that.");
        window.Close();
    }

    private static void OvertakenChecks()
    {
        Section("The next key drops the last one");

        var index = new Pretend(At("alpha.txt"), At("beta.txt")) { Slow = new ManualResetEventSlim() };
        var window = Window(index);
        window.Query.Text = "alpha";
        Until(() => index.Asked.Count == 1);
        window.Query.Text = "b";
        window.Query.Text = "be";
        window.Query.Text = "bet";
        window.Query.Text = "beta";
        index.Slow.Set();
        Finished(window);
        Check("an answer that comes too late is not shown", Files(window) is ["beta.txt"], Titles(Shown(window)));
        Check("and what was typed on the way was never asked", index.Asked.Distinct().SequenceEqual(["alpha", "beta"]), string.Join(", ", index.Asked));
        Check("the slow question is not asked for what was overtaken", !index.Questions.Contains(("alpha", Reach.Anywhere)));

        var clock = Stopwatch.StartNew();
        index.Slow = new ManualResetEventSlim();
        window.Query.Text = "alph";
        Until(() => index.Asked.Contains("alph"));
        clock.Restart();
        for (var i = 0; i < 50; i++) window.Query.Text = i % 2 == 0 ? "alp" : "alph";
        var typing = clock.ElapsedMilliseconds;
        Check("typing does not wait for an index that hangs", typing < 500, $"{typing} ms for fifty keys");

        window.HidePalette();
        Check("closing does not either", clock.ElapsedMilliseconds < 1000);
        Check("and leaves nothing in the list", Shown(window).Count == 0);
        index.Slow.Set();
        Check("the index is given back once it lets go", Until(() => index.Closed == 1), $"{index.Closed}");
        Settle();
        Check("and its answer goes nowhere", Shown(window).Count == 0);

        index.Slow = null;
        window.Load(0);
        window.Query.Text = "alpha";
        Finished(window);
        Check("the next opening opens it again", Files(window) is ["alpha.txt"] && index.Opened == 2);
        window.Close();
        Check("and closing the window gives that back", Until(() => index.Closed == 2));

        // A burst is one question.
        index = new Pretend(At("alpha.txt"));
        window = Window(index, pause: TimeSpan.FromMilliseconds(60));
        foreach (var typed in new[] { "al", "alp", "alph", "alpha" }) window.Query.Text = typed;
        Finished(window);
        Check("a burst of keys is one question", index.Asked.Distinct().SequenceEqual(["alpha"]), string.Join(", ", index.Asked));
        window.Close();
    }

    private static void TroubleChecks()
    {
        Section("Saying why there is nothing");

        (Trouble Trouble, string Says)[] all =
        [
            (Trouble.SwitchedOff, "switched off"),
            (Trouble.StillIndexing, "not finished"),
            (Trouble.Paused, "stopped listing"),
            (Trouble.NoAnswer, "did not answer"),
        ];

        foreach (var (trouble, says) in all)
        {
            var window = Window(new Pretend { State = trouble, Fails = trouble is Trouble.SwitchedOff or Trouble.NoAnswer });
            window.Query.Text = Secret;
            Finished(window);
            Check($"{trouble} is said", Shown(window) is [{ Id: "files-notice" } row] && row.Title.Contains(says, StringComparison.Ordinal), Titles(Shown(window)));
            window.Close();
        }

        var places = Window(new Pretend { Places = ["drive D:", "Music"] });
        places.Query.Text = Secret;
        Finished(places);
        Check("a place Windows does not index is named", Shown(places) is [{ Id: "files-notice" } found]
            && found.Subtitle.Contains("drive D: or Music", StringComparison.Ordinal), Titles(Shown(places)));
        places.Close();

        // Beside other things.
        var beside = Window(new Pretend { State = Trouble.SwitchedOff, Fails = true }, Filled(Apps));
        beside.Query.Text = "excel";
        Finished(beside);
        Check("that files were not searched is said under an app too, last", Shown(beside) is [{ Title: "Excel" }, .., { Id: "files-notice" }], Titles(Shown(beside)));
        beside.Close();

        beside = Window(new Pretend { State = Trouble.Paused, Places = ["Music"] }, Filled(Apps));
        beside.Query.Text = "excel";
        Finished(beside);
        Check("but not that one might be missing", Shown(beside).TrueForAll(row => row.Id != "files-notice"), Titles(Shown(beside)));
        beside.Close();

        var full = Window(new Pretend { State = Trouble.SwitchedOff, Fails = true },
            Filled(Enumerable.Range(0, 20).Select(i => AppList.Described($"a{i}!x", $"Tax thing {i} for me", null)).ToArray()));
        full.Query.Text = "tax me";
        var chosen = full.Results.SelectedItem;
        Finished(full);
        Check("in a full list it takes the last place", Shown(full).Count == new PaletteSettings().MaxResults && Shown(full)[^1].Id == "files-notice", Titles(Shown(full)));
        Check("and leaves the one chosen", ReferenceEquals(full.Results.SelectedItem, chosen));
        full.Close();

        var some = Window(new Pretend(At("excel.txt")) { FailsAnywhere = true });
        some.Query.Text = "excel";
        Finished(some);
        Check("an index that fails half way keeps what it found", Shown(some) is [{ Title: "excel.txt" }], Titles(Shown(some)));
        some.Close();

        var broken = new PaletteWindow(new PaletteSettings(), () => null, null, () => throw new IndexException(Trouble.NoAnswer), pause: TimeSpan.Zero);
        broken.Load(0);
        broken.Query.Text = Secret;
        Finished(broken);
        Check("one that cannot be opened at all says so", Shown(broken) is [{ Id: "files-notice" }], Titles(Shown(broken)) + " / " + broken.Empty.Text);
        broken.Close();
    }

    // ---- files: opening them ----

    private static void AskingChecks()
    {
        Section("Asking before something runs");

        foreach (var name in new[]
                 {
                     "setup.exe", "a.BAT", "a.cmd", "a.ps1", "a.vbs", "a.js", "a.msi", "a.scr", "a.com", "a.hta", "a.reg", "a.jar", "a.py", "a.url",
                     "a.msix", "a.cpl", "a.pif", "holiday.jpg.exe", "a.exe.", "a.exe ",
                 })
            Check($"{name} asks", Opening.Question(At(name)) is not null);

        foreach (var name in new[] { "a.txt", "a.pdf", "a.docx", "a.jpg", "a", "exe", "a.exe.txt", "photo of setup.exe.png" })
            Check($"{name} does not", Opening.Question(At(name)) is null);

        Check("a folder called .exe does not", Opening.Question(Folder("tools.exe")) is null);
        Check("a shortcut to a program asks", Opening.Question(At("game.lnk"), _ => @"C:\g\game.exe") is not null);
        Check("a shortcut to a script asks", Opening.Question(At("game.lnk"), _ => @"C:\g\x.ps1") is not null);
        Check("a shortcut to a shortcut asks", Opening.Question(At("game.lnk"), _ => @"C:\g\x.lnk") is not null);
        Check("a shortcut nobody can follow asks", Opening.Question(At("game.lnk"), _ => null) is not null);
        Check("a shortcut to a letter does not", Opening.Question(At("letter.lnk"), _ => @"C:\g\letter.docx") is null);

        var turned = At("invoice\u202Excod.exe");
        Check("a name that is turned round to hide its ending is shown as it is", turned.Shown == "invoicexcod.exe" && Opening.Question(turned)!.Contains("invoicexcod.exe", StringComparison.Ordinal));

        var longest = Opening.Question(At(new string('a', 200) + ".pdf.exe"))!;
        Check("a long name leaves room for the question, and keeps its ending",
            longest.Length < 100 && longest.Contains(".pdf.exe?", StringComparison.Ordinal), longest);

        // Real shortcuts, read by the shell.
        using var folder = new Made();
        var program = folder.File("tool.exe");
        var letter = folder.File("letter.txt");
        Check("Windows is asked where a real shortcut goes", Opening.Question(new FoundFile(folder.Shortcut("one.lnk", program), false, Now)) is not null);
        Check("both ways", Opening.Question(new FoundFile(folder.Shortcut("two.lnk", letter), false, Now)) is null);

        // In the palette, with the other questions switched off.
        var path = folder.File(Secret + ".bat");
        var settings = new PaletteSettings { ConfirmRiskyCommands = false };
        var window = Window(new Pretend(new FoundFile(path, false, Now)), settings: settings);
        window.Query.Text = Secret;
        Finished(window);
        Clear();
        window.Accept();
        Settle();
        Check("Enter asks, whatever the settings say", Started.Count == 0 && window.Footer.Text.StartsWith($"Run {Secret}.bat?", StringComparison.Ordinal), window.Footer.Text);
        window.Accept();
        Check("and a second runs it, from its own folder", Until(() => Started.Count == 1)
            && Started[0].FileName == path && Started[0].WorkingDirectory == folder.Path);
        window.Close();

        // Looking at something else is a no.
        window = Window(new Pretend(new FoundFile(path, false, Now), At(Secret + ".txt")), settings: settings);
        window.Query.Text = Secret;
        Finished(window);
        window.Results.SelectedIndex = Shown(window).FindIndex(row => row.MustAsk is not null);
        Clear();
        window.Accept();
        window.Results.SelectedIndex = Shown(window).FindIndex(row => row.MustAsk is null);
        Check("choosing another row takes the question away", !window.Footer.Text.StartsWith("Run", StringComparison.Ordinal), window.Footer.Text);
        window.Results.SelectedIndex = Shown(window).FindIndex(row => row.MustAsk is not null);
        window.Accept();
        Settle();
        Check("and coming back asks again", Started.Count == 0 && window.Footer.Text.StartsWith("Run", StringComparison.Ordinal));
        Clear();
        window.Accept(second: true);
        Check("showing it in its folder does not ask, and does not run it", Until(() => Revealed.Count == 1) && Revealed[0] == path && Started.Count == 0);
        window.Close();
    }

    private static void OpeningChecks()
    {
        Section("Opening a file");

        using var folder = new Made();
        var path = folder.File("letter one.txt");
        var file = new FoundFile(path, false, Now);

        Clear();
        Check("Enter opens it with its own program", Opening.File(file) == CommandOutcome.Done
            && Started is [{ UseShellExecute: true, Verb: "" } info] && info.FileName == path && info.Arguments.Length == 0);
        Check("a folder as well", Opening.File(new FoundFile(folder.Path, true, Now)) == CommandOutcome.Done && Started[^1].FileName == folder.Path);

        Clear();
        var gone = new FoundFile(Path.Combine(folder.Path, "gone.txt"), false, Now);
        Check("one that is gone is said to be, and not tried", Opening.File(gone).Message == "That is no longer there." && Started.Count == 0);
        Check("nor shown in its folder", Opening.Folder(gone).Message is not null && Revealed.Count == 0);

        (int Code, string? Says)[] refusals = [(5, "not allow"), (1155, "No program"), (2, "no longer"), (1223, null), (31, "error 31")];
        foreach (var (code, says) in refusals)
        {
            _refusal = new Win32Exception(code, $"An error with {path} in it");
            var said = Opening.File(file).Message;
            Check($"error {code} is {(says is null ? "somebody's own no, and not an error" : "put in words")}",
                says is null ? said is null : said!.Contains(says, StringComparison.Ordinal), said);
        }

        // Through the palette: it comes back to say so.
        _refusal = new Win32Exception(1155);
        var window = Window(new Pretend(file));
        window.Query.Text = "letter";
        Finished(window);
        Check("the footer offers its folder", window.Footer.Text.Contains("Ctrl+Enter to show in its folder", StringComparison.Ordinal), window.Footer.Text);
        window.Close();
        _refusal = null;
    }

    private static void PrivacyChecks()
    {
        Section("What is not kept");

        using var folder = new Made();
        var path = folder.File(Secret + ".txt");
        var settings = new PaletteSettings();
        var index = new Pretend(new FoundFile(path, false, Now));
        var window = Window(index, Filled(Apps), settings);
        window.Query.Text = Secret;
        Finished(window);
        Clear();
        window.Accept();
        Until(() => Started.Count == 1);
        Settle();
        Check("a file is not remembered", settings.Recent.Count == 0);

        window.Load(0);
        window.Query.Text = "excel";
        window.Accept();
        Until(() => Started.Count == 2);
        Settle();
        Check("an app is, and not by name", settings.Recent is [var id] && id == Apps[4].CommandId);
        window.Close();

        // Everything that can go wrong, with the name in every message.
        _refusal = new Win32Exception(31, path);
        _ = Opening.File(new FoundFile(path, false, Now));
        _refusal = new InvalidOperationException(path);
        _ = Opening.File(new FoundFile(path, false, Now));
        _refusal = null;
        window = Window(new Pretend { Throws = new InvalidOperationException(path) });
        window.Query.Text = Secret;
        Settle();
        window.Close();

        var written = Directory.EnumerateFiles(Log.Directory, "*", SearchOption.AllDirectories)
            .Select(name => (Name: name, Text: ReadShared(name))).ToList();
        Check("something was written", written.Count > 0 && written.Exists(entry => entry.Text.Contains("Palette", StringComparison.Ordinal)));
        foreach (var word in new[] { Secret, "excel", "Excel.exe", "report", "alpha" })
            Check($"\"{(word == Secret ? "the secret name" : word)}\" is nowhere in Islet's files",
                written.TrueForAll(entry => !entry.Text.Contains(word, StringComparison.OrdinalIgnoreCase) && !entry.Name.Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    private static void SettingsChecks()
    {
        Section("A switch for each");

        Check("both are on to begin with", new PaletteSettings() is { SearchApps: true, SearchFiles: true });

        var index = new Pretend(At("excel.txt"));
        var settings = new PaletteSettings { SearchFiles = false };
        var window = Window(index, Filled(Apps), settings);
        window.Query.Text = "excel";
        Settle();
        Check("without files the index is never opened", index.Opened == 0 && Shown(window) is [{ Title: "Excel" }, ..]);
        window.Close();

        var read = 0;
        settings = new PaletteSettings { SearchApps = false };
        window = Window(index, new AppList(() =>
        {
            read++;
            return Apps;
        }), settings);
        window.Query.Text = "excel";
        Finished(window);
        Check("without apps the Start menu is never read", read == 0 && Shown(window) is [{ Title: "excel.txt" }], Titles(Shown(window)));
        window.Close();

        // The one style of the app's that the page asks for by name.
        var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.Resources["Hint"] = new System.Windows.Style(typeof(TextBlock));

        var module = new PaletteModule();
        var view = (PaletteSettingsView)module.CreateSettingsView();
        CheckBox[] boxes = [view.AppsBox, view.FilesBox];
        Check("each switch has a name to be read out", boxes.All(box => box.Content is string { Length: > 0 }));
        Check("and shows how it is", boxes.All(box => box.IsChecked == true));
        view.FilesBox.IsChecked = false;
        Check("switching files off is saved", PaletteSettings.Load() is { SearchFiles: false, SearchApps: true });
        view.AppsBox.IsChecked = false;
        view.FilesBox.IsChecked = true;
        Check("and the other by itself", PaletteSettings.Load() is { SearchFiles: true, SearchApps: false });
        view.AppsBox.IsChecked = true;
    }

    // ---- helpers ----

    private static readonly DateTime Now = DateTime.UtcNow;

    private static FoundFile At(string name, int days = 1) => new(@"C:\Pretend\" + name, false, Now.AddDays(-days));

    private static FoundFile Folder(string name) => new(@"C:\Pretend\" + name, true, Now);

    private static string Titles(IEnumerable<PaletteCommand> rows) => string.Join(" | ", rows.Select(row => row.Title));

    private static List<string> Files(PaletteWindow window) =>
        Shown(window).Where(row => row.File is not null).Select(row => row.Title).ToList();

    private static void Clear()
    {
        Started.Clear();
        Revealed.Clear();
    }

    private static AppList Filled(IReadOnlyList<InstalledApp> apps)
    {
        var list = new AppList(() => apps);
        Read(list, () => { });
        return list;
    }

    private static void Read(AppList list, Action changed)
    {
        list.Refresh(changed);

        // Its thread says nothing when there is no news, so the next one is what waits.
        var reading = typeof(AppList).GetField("_reading", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        SpinWait.SpinUntil(() => (int)reading.GetValue(list)! == 0, 5000);
    }

    private static List<PaletteCommand> Rows(AppList list, string typed) =>
        list.For(typed, _ => -1, _ => null).OrderByDescending(entry => entry.Score).Select(entry => entry.Command).ToList();

    private static List<PaletteCommand> Ranked(IReadOnlyList<PaletteCommand> all, AppList list, string typed, Func<string, int>? recent = null) =>
        Ranking.Rank([], all, typed, recent ?? (_ => -1), 9, list.For(typed, recent ?? (_ => -1), _ => null));

    private static PaletteWindow Window(Pretend? index, AppList? apps = null, PaletteSettings? settings = null, TimeSpan? pause = null)
    {
        var window = new PaletteWindow(settings ?? new PaletteSettings(), () => null, apps, index is null ? null : index.Open, pause: pause ?? TimeSpan.Zero);
        window.Load(0);
        return window;
    }

    /// <summary>Until the search has nothing more to say.</summary>
    private static void Finished(PaletteWindow window)
    {
        var looking = typeof(PaletteWindow).GetField("_looking", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Until(() => looking.GetValue(window) is false);
    }

    /// <summary>Long enough for anything that was going to happen to have happened.</summary>
    private static void Settle()
    {
        var until = Environment.TickCount64 + 60;
        Until(() => Environment.TickCount64 > until);
    }

    private static bool Until(Func<bool> done, int patience = 4000)
    {
        var until = Environment.TickCount64 + patience;
        while (!done())
        {
            if (Environment.TickCount64 > until) return false;
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(1);
        }

        return true;
    }

    private static string ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    /// <summary>An index that does as it is told.</summary>
    private sealed class Pretend(params FoundFile[] files) : IFileIndex
    {
        private readonly Lock _gate = new();
        private readonly List<(string, Reach)> _questions = [];

        public FoundFile[] Files { get; } = files;
        public Trouble State { get; init; }
        public IReadOnlyList<string> Places { get; init; } = [];
        public bool Fails { get; init; }
        public bool FailsAnywhere { get; init; }
        public Exception? Throws { get; init; }

        /// <summary>Holds every answer back until it is set.</summary>
        public ManualResetEventSlim? Slow { get; set; }

        public int Opened { get; private set; }
        public int Closed { get; private set; }

        public List<(string Typed, Reach Reach)> Questions
        {
            get { lock (_gate) return [.. _questions]; }
        }

        public List<string> Asked => Questions.Select(asked => asked.Typed).ToList();

        public Pretend Open()
        {
            Opened++;
            return this;
        }

        public IReadOnlyList<FoundFile> Named(FileQuery query, Reach reach, int most)
        {
            lock (_gate) _questions.Add((query.Text, reach));
            Slow?.Wait(5000);
            if (Throws is not null) throw Throws;
            if (Fails || (FailsAnywhere && reach is Reach.Anywhere)) throw new IndexException(State is Trouble.None ? Trouble.NoAnswer : State);

            return Files.Where(file => reach switch
            {
                Reach.Exactly => file.Name.Equals(query.Text, StringComparison.OrdinalIgnoreCase) || file.Name.StartsWith(query.Text + ".", StringComparison.OrdinalIgnoreCase),
                Reach.Words => query.Words.All(word => file.Name.Split(' ', '.').Any(part => part.StartsWith(word, StringComparison.OrdinalIgnoreCase))),
                _ => query.Words.All(word => file.Name.Contains(word, StringComparison.OrdinalIgnoreCase)),
            }).OrderByDescending(file => file.Changed).Take(most).ToList();
        }

        Trouble IFileIndex.State() => State;

        public IReadOnlyList<string> NotCovered() => Places;

        public void Dispose() => Closed++;
    }

    /// <summary>A folder of files that exist, gone again afterwards.</summary>
    private sealed class Made : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("islet-palette-").FullName;

        public string File(string name)
        {
            var path = System.IO.Path.Combine(Path, name);
            System.IO.File.WriteAllText(path, string.Empty);
            return path;
        }

        public string Shortcut(string name, string target)
        {
            var path = System.IO.Path.Combine(Path, name);
            var type = Type.GetTypeFromProgID("WScript.Shell")!;
            var shell = Activator.CreateInstance(type)!;
            const System.Reflection.BindingFlags Do = System.Reflection.BindingFlags.InvokeMethod, Set = System.Reflection.BindingFlags.SetProperty;
            var link = type.InvokeMember("CreateShortcut", Do, null, shell, [path], CultureInfo.InvariantCulture)!;
            link.GetType().InvokeMember("TargetPath", Set, null, link, [target], CultureInfo.InvariantCulture);
            link.GetType().InvokeMember("Save", Do, null, link, null, CultureInfo.InvariantCulture);
            return path;
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
