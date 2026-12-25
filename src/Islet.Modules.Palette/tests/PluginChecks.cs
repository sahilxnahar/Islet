// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette.Answers;
using Islet.Modules.Palette.Plugins;
using Islet.Modules.Palette.Search;
using static Islet.Modules.Palette.Tests.Checks;

namespace Islet.Modules.Palette.Tests;

/// <summary>
/// Checks for plug-ins, most of them about bad ones.
///
/// These start real programs: scripts written here into a throwaway folder, and the two
/// samples. Nothing reaches the clipboard or the browser; what would have is written down.
/// </summary>
internal static class PluginChecks
{
    private const string Secret = "Tamarisk";

    /// <summary>What a script says first, to answer in the way it should.</summary>
    private const string Begin = "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false\n$asked = [Console]::In.ReadLine() | ConvertFrom-Json\n";

    private static readonly string Root = Path.Combine(Log.Directory, "plugin-checks");
    private static readonly List<string> Copied = [];
    private static readonly List<string> Opened = [];
    private static int _made;

    public static void Run(IReadOnlyList<PaletteCommand> everything)
    {
        var (place, start) = (AnswerClipboard.Place, Opening.Start);
        AnswerClipboard.Place = data => Copied.Add((string)data.GetData(DataFormats.UnicodeText)!);
        Opening.Start = info =>
        {
            lock (Opened) Opened.Add(info.FileName);
        };

        try
        {
            PlainTextChecks();
            ManifestChecks();
            NameChecks();
            FileChecks();
            ApprovalChecks();
            OffChecks();
            AnswerChecks();
            AskingChecks();
            HostileChecks();
            LimitChecks();
            ChangedChecks();
            RowChecks(everything);
            WindowChecks();
            PageChecks();
            SampleChecks();
            KeptChecks();
        }
        finally
        {
            (AnswerClipboard.Place, Opening.Start) = (place, start);
            Directory.Delete(Root, recursive: true);
        }
    }

    // ---- what it says about itself ----

    private static void PlainTextChecks()
    {
        Section("Somebody else's words on a line");

        (string Name, string Text, string Shown)[] table =
        [
            ("ordinary", "Roll two dice", "Roll two dice"),
            ("more than one line", "one\r\ntwo\tthree\u2028four", "one two three four"),
            ("spaces of every width", "a\u00A0\u2003\u3000 b", "a b"),
            ("letters that look like a space", "a\u3164\u115Fb\u2800", "a b"),
            ("text turned round", "abc\u202Egpj.exe\u202C", "abcgpj.exe"),
            ("characters nobody can see", "I\u200Bs\u2060l\uFEFFet", "Islet"),
            ("icons out of Windows' font", "\uE946 \uEA86Note", "Note"),
            ("marks piled up", "a" + new string('\u0301', 40), "a" + new string('\u0301', 4)),
            ("a mark with nothing under it", "\u0301\u0301abc", "abc"),
            ("nothing to see", "\u200D\u200B\u3164\uE000", ""),
            ("terminal colours", "\u001b[31mred", "[31mred"),
            ("other alphabets", "नमस्ते γειά 你好 مرحبا", "नमस्ते γειά 你好 مرحبا"),
            ("emoji", "👩‍💻 ok", "👩‍💻 ok"),
        ];
        foreach (var (name, text, shown) in table) Check(name, PlainText.Line(text, 100) == shown, PlainText.Line(text, 100));

        Check("no longer than allowed", PlainText.Line(new string('x', 500), 10) == "xxxxxxxxxx…");
        Check("and not through the middle of a character", PlainText.Line("ab👩👩", 5) == "ab👩…", PlainText.Line("ab👩👩", 5));
        Check("half a character is no trouble", PlainText.Line("a\ud800b", 9).Length == 3);
    }

    private static void ManifestChecks()
    {
        Section("What a plug-in says about itself");

        var good = PluginManifest.Read(Encoding.UTF8.GetBytes(Manifest("Dice", "roll", "go.ps1")));
        Check("a good one is read", good is { Name: "Dice", Author: "Somebody", Run: "go.ps1", Commands: [{ Keyword: "roll", Title: "Do roll" }] });
        Check("with a mark at the front too", PluginManifest.Read((byte[])[0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Manifest("Dice", "roll", "go.ps1"))]).Name == "Dice");

        foreach (var run in new[] { "go.ps1", "go.EXE", "bin/go.exe", @"bin\deep\go.ps1", "with space.ps1", "...go.ps1", "a..b.exe" })
            Check($"it can run {run}", Refused(Manifest("Dice", "roll", run)) is null);

        foreach (var run in new[]
                 {
                     @"..\go.exe", "../go.exe", "bin/../../go.exe", @"C:\Windows\System32\cmd.exe", "C:go.exe", @"\\server\share\go.exe", @"\go.exe",
                     "/go.exe", "./go.exe", "go.ps1:hidden.exe", @"\\?\C:\go.exe", "bin//go.exe", @"bin. \go.exe", @"bin.\go.exe", "%WINDIR%/../go.exe",
                     "go.exe ", "go.exe.", "go.bat", "go.cmd", "go.lnk", "powershell", "go.exe /x", "go.\"exe", "https://example.com/go.exe", "", "go.ps1\u0000.exe",
                 })
        {
            Check($"it cannot run \"{run.Replace('\0', '0')}\"", Refused(Manifest("Dice", "roll", run)) is not null);
        }

        foreach (var keyword in new[] { "a", "Roll", "roll it", "1up", "roll:", "röll", "-x", "", new string('a', 21), "clip", "port", "http", "https", "file", "ms-settings", "islet", "localhost" })
            Check($"\"{keyword}\" cannot be a keyword", Refused(Manifest("Dice", keyword, "go.ps1")) is not null);
        foreach (var keyword in new[] { "ab", "roll-2", new string('a', 20) }) Check($"\"{keyword}\" can", Refused(Manifest("Dice", keyword, "go.ps1")) is null);

        var written = Manifest("Dice", "roll", "go.ps1");
        (string Name, string Json)[] bad =
        [
            ("not JSON", "hello"),
            ("nothing", ""),
            ("a list", "[]"),
            ("one that is misspelt", written.Replace("\"author\"", "\"auther\"", StringComparison.Ordinal)),
            ("two of one", written.Replace("{\"format\":1", "{\"format\":1,\"run\":\"x.ps1\"", StringComparison.Ordinal)),
            ("a newer one", written.Replace("\"format\":1", "\"format\":2", StringComparison.Ordinal)),
            ("one of no format", written.Replace("\"format\":1,", "", StringComparison.Ordinal)),
            ("no name", written.Replace("Dice", " \u200B ", StringComparison.Ordinal)),
            ("a name like a novel", written.Replace("Dice", new string('x', 41), StringComparison.Ordinal)),
            ("a number for a name", written.Replace("\"Dice\"", "7", StringComparison.Ordinal)),
            ("no commands", written.Replace("\"commands\":[", "\"commands\":[],\"x\":[", StringComparison.Ordinal)),
            ("half a character", written.Replace("Dice", "\\ud800", StringComparison.Ordinal)),
            ("very deep", string.Concat(Enumerable.Repeat("[", 500))),
        ];
        foreach (var (name, json) in bad) Check($"refused, with a reason: {name}", Refused(json) is { Length: > 10 }, Refused(json) ?? "accepted");
    }

    private static void NameChecks()
    {
        Section("Lying about its name");

        foreach (var name in new[]
                 {
                     "Islet", "ISLET", "Islet tools", "lslet", "1slet", "Is|et", "I s l e t", "Ísłet".Replace("ł", "l", StringComparison.Ordinal), "Ｉｓｌｅｔ", "Is\u200Blet",
                     "Іslet", "Islеt", "Microsoft", "Micr0soft Office", "Ρaint", "Chrοme",
                 })
        {
            Check($"\"{name}\" is refused", Refused(Manifest(name, "roll", "go.ps1")) is not null);
        }

        foreach (var name in new[] { "Dice", "List things", "Windows tiles", "Isle of Man buses", "Погода", "Καιρός", "天気 Weather", "Café" })
            Check($"\"{name}\" is fine", Refused(Manifest(name, "roll", "go.ps1")) is null, Refused(Manifest(name, "roll", "go.ps1")) ?? "");
    }

    // ---- its files ----

    private static void FileChecks()
    {
        Section("Its files");

        var set = Set();
        var folder = Make(set, "dice", "x", extra: ("data/list.txt", "one"));
        var before = Print(folder);
        Check("the same files add up to the same", Print(folder) == before);

        string Changed(Action change, Action back)
        {
            change();
            var after = Print(folder);
            back();
            return after == before ? "the same" : Print(folder) == before ? "ok" : "did not come back";
        }

        var list = Path.Combine(folder, "data", "list.txt");
        var time = File.GetLastWriteTimeUtc(list);
        Check("one letter, with the size and the date as they were", Changed(
            () =>
            {
                File.WriteAllText(list, "onE");
                File.SetLastWriteTimeUtc(list, time);
            },
            () => File.WriteAllText(list, "one")) == "ok");
        Check("a new file", Changed(() => File.WriteAllText(Path.Combine(folder, "new.dll"), ""), () => File.Delete(Path.Combine(folder, "new.dll"))) == "ok");
        Check("a hidden one", Changed(
            () =>
            {
                File.WriteAllText(Path.Combine(folder, "h.dll"), "");
                File.SetAttributes(Path.Combine(folder, "h.dll"), FileAttributes.Hidden | FileAttributes.System);
            },
            () => File.Delete(Path.Combine(folder, "h.dll"))) == "ok");
        Check("an empty folder", Changed(() => Directory.CreateDirectory(Path.Combine(folder, "e")), () => Directory.Delete(Path.Combine(folder, "e"))) == "ok");
        Check("one with another name", Changed(() => File.Move(list, list + "2"), () => File.Move(list + "2", list)) == "ok");
        Check("one that is gone", Changed(() => File.Delete(list), () => File.WriteAllText(list, "one")) == "ok");
        Check("something hidden behind a file", Changed(() => File.WriteAllText(list + ":more", "x"), () => File.Delete(list + ":more")) == "ok");
        Check("and what is hidden there", Behind(list) && Behind(folder) && Behind(Path.Combine(folder, "data")));

        bool Behind(string path)
        {
            File.WriteAllText(path + ":more", "x");
            var one = Print(folder);
            File.WriteAllText(path + ":more", "y");
            var other = Print(folder);
            File.Delete(path + ":more");
            return one != other && one != before && Print(folder) == before;
        }

        using (var held = PluginFiles.Hold(folder))
        {
            Check("while it is held nothing can be written to it", Throws(() => File.WriteAllText(list, "two")) && Throws(() => File.Delete(list)) && Throws(() => File.Move(list, list + "2")));
        }

        var outside = Path.Combine(Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "go.ps1"), "'x'");
        Junction(Path.Combine(folder, "elsewhere"), outside);
        Check("a link out of the folder is refused", Throws(() => Print(folder)));
        Directory.Delete(Path.Combine(folder, "elsewhere"));
        Junction(Path.Combine(set.Folder, "linked"), folder);
        Check("and a folder that is a link itself", Throws(() => Print(Path.Combine(set.Folder, "linked"))) && set.Look().Single(found => found.Folder == "linked").Problem!.Contains("link", StringComparison.Ordinal));
        Directory.Delete(Path.Combine(set.Folder, "linked"));

        var many = Path.Combine(folder, "many");
        Directory.CreateDirectory(many);
        for (var i = 0; i < PluginFiles.MostFiles; i++) File.WriteAllBytes(Path.Combine(many, $"{i}"), []);
        Check("too many files are refused", Throws(() => Print(folder)));
        Directory.Delete(many, recursive: true);

        using (var big = new FileStream(Path.Combine(folder, "big"), FileMode.Create)) big.SetLength(PluginFiles.MostBytes + 1);
        Check("and too much of them", Throws(() => Print(folder)));
        File.Delete(Path.Combine(folder, "big"));

        File.Delete(Path.Combine(folder, "go.ps1"));
        Check("one whose program is not there says so", set.Look().Single() is { Manifest: null, Problem: { } gone } && gone.Contains("go.ps1", StringComparison.Ordinal));
        File.Delete(Path.Combine(folder, "plugin.json"));
        Check("and one with nothing about itself", set.Look().Single().Problem!.Contains("plugin.json", StringComparison.Ordinal));
    }

    // ---- turning on ----

    private static void ApprovalChecks()
    {
        Section("Turning one on");

        var set = Set();
        var folder = Make(set, "dice", "@{ results = @() } | ConvertTo-Json");
        var seen = set.Look().Single();
        Check("in the folder is not on", !seen.IsOn && set.Active.Count == 0 && set.IsAskedFor("dice: x") is null);
        Check("what would run is spelt out", seen.CommandLine.Contains(Path.Combine(folder, "go.ps1"), StringComparison.Ordinal)
            && seen.CommandLine.StartsWith($"\"{Environment.SystemDirectory}\\WindowsPowerShell", StringComparison.OrdinalIgnoreCase), seen.CommandLine);
        Check("turning it on works", set.TurnOn(seen) is null && set.Look().Single().IsOn && set.Active.Count == 1);
        Check("twice is once", set.TurnOn(seen) is null && set.Active.Count == 1);
        Check("it is still on after a restart", Again(set).Active is [{ Name: "dice" }]);

        set.TurnOff("DICE");
        Check("and off after turning it off", set.Active.Count == 0 && Again(set).Active.Count == 0 && !set.Look().Single().WasChanged);

        File.AppendAllText(Path.Combine(folder, "go.ps1"), "# more");
        Check("one that changed between looking and saying yes is not turned on", set.TurnOn(seen) is { } why && why.Contains("changed", StringComparison.Ordinal) && set.Active.Count == 0);

        On(set, "dice");
        Make(set, "other", "x", name: "D1CE", keyword: "other");
        Check("a second one with a name like it is refused", set.TurnOn(set.Look().Single(found => found.Folder == "other")) is { } alike && alike.Contains("called", StringComparison.Ordinal));
        Make(set, "third", "x", name: "Something else", keyword: "dice");
        Check("and one with the same keyword", set.TurnOn(set.Look().Single(found => found.Folder == "third")) is { } taken && taken.Contains("dice:", StringComparison.Ordinal));

        File.AppendAllText(Path.Combine(folder, "go.ps1"), "# and more");
        var after = set.Look().Single(found => found.Folder == "dice");
        Check("one that has changed is off, and says why", after is { IsOn: false, WasChanged: true } && set.Active.Count == 0 && Again(set).Active.Count == 0);
        Check("also after a restart", Again(set).Look().Single(found => found.Folder == "dice").WasChanged);

        On(set, "dice");
        Directory.Move(folder, folder + "-away");
        set.Look();
        Directory.Move(folder + "-away", folder);
        Check("one that was taken away does not come back on", set.Active.Count == 0);

        On(set, "dice");
        using (File.Open(Path.Combine(folder, "go.ps1"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Check("one with a file open in an editor stays on, and does not run", set.Look().Single(found => found.Folder == "dice") is { IsOn: true, Problem: not null }
                && set.Ask(set.IsAskedFor("dice: x")!, Never) is { Problem: not null, IsOff: false });

        var file = StateFile(set);
        var stored = File.ReadAllBytes(file);
        Check("the list of what is on cannot be read or written by hand", !Encoding.UTF8.GetString(stored).Contains("dice", StringComparison.OrdinalIgnoreCase));
        File.WriteAllText(file, "{\"On\":true,\"Approved\":[],\"Changed\":[]}");
        Check("one made by hand turns nothing on", !Again(set).IsOn);
        stored[^1] ^= 1;
        File.WriteAllBytes(file, stored);
        Check("nor does a damaged one", !Again(set).IsOn && Again(set).Active.Count == 0);
    }

    private static void OffChecks()
    {
        Section("Off as a whole");

        var folder = Path.Combine(Root, "never");
        var set = new PluginSet(Path.Combine(folder, "plugins"), Path.Combine(folder, "plugins.dat"));
        var window = Window(set);
        window.Query.Text = "dice: 6";
        Settle();
        Check("off to begin with", !set.IsOn && !new PluginSet().IsOn);
        Check("and then nothing is made, looked for or shown", !Directory.Exists(folder) && set.Look().Count == 0 && Shown(window).TrueForAll(row => row.From is null));
        window.Close();

        var marker = Path.Combine(Root, "ran");
        set = Set();
        Make(set, "dice", $"'x' | Set-Content '{marker}'");
        On(set, "dice");
        set.Switch(false);
        window = Window(set);
        foreach (var typed in new[] { "dice", "dice:", "dice: 6" }) window.Query.Text = typed;
        Settle(200);
        Check("switched off, one that was on does nothing", !File.Exists(marker) && set.Active.Count == 0 && set.IsAskedFor("dice: 6") is null);
        Check("and has no row", Shown(window).TrueForAll(row => row.From is null));
        window.Close();
        set.Switch(true);
        Check("switched on again, it is as it was", set.Active.Count == 1);

        using var backup = new MemoryStream();
        Check("the settings that go in a backup know nothing of plug-ins", !JsonSerializer.Serialize(new PaletteSettings()).Contains("plug", StringComparison.OrdinalIgnoreCase));
        foreach (var name in new[] { "plugins", "plugins.dat" })
            Check($"{name} is not on the list of what goes in one", DataFiles.InBackup.All(file => file.Name != name));
    }

    // ---- answers ----

    private static void AnswerChecks()
    {
        Section("What it may answer");

        var results = PluginAnswer.Results("""{"results":[{"title":"a","copy":"b"},{"title":"c","detail":"d","open":"https://example.com/x?y=1"},{"title":"e","run":"f"},{"title":"g"}]}"""u8.ToArray());
        Check("the four kinds", results.Select(result => result.Act).SequenceEqual([PluginAct.Copy, PluginAct.Open, PluginAct.Run, PluginAct.Nothing]));
        Check("an address says whose it is", results[1].Host == "example.com");
        Check("none is an answer", PluginAnswer.Results("""{"results":[]}"""u8.ToArray()).Count == 0);
        Check("only so many are read", PluginAnswer.Results(Encoding.UTF8.GetBytes("{\"results\":[" + string.Join(',', Enumerable.Repeat("{\"title\":\"a\"}", 500)) + "]}")).Count == PluginAnswer.MostResults);

        foreach (var json in new[]
                 {
                     "", "hello", "[]", "{}", "null", "{\"results\":{}}", "{\"results\":[1]}", "{\"results\":[{}]}", "{\"results\":[{\"title\":\"\"}]}",
                     "{\"results\":[{\"title\":\"a\",\"copy\":\"b\",\"open\":\"https://example.com\"}]}", "{\"results\":[{\"title\":\"a\",\"start\":\"cmd.exe\"}]}",
                     "{\"results\":[{\"title\":\"a\",\"glyph\":\"x\"}]}", "{\"results\":[{\"title\":7}]}", "{\"results\":[{\"title\":\"a\",\"copy\":null}]}",
                     "{\"results\":[{\"title\":\"\\ud800\"}]}", "{\"results\":[]} and more", "{\"results\":[{\"title\":\"a\",\"title\":\"b\"}]}",
                     "{\"results\":[{\"title\":\"a\",\"copy\":\"" + new string('x', 20_001) + "\"}]}", new string('[', 5000), "\u00ff\u00fe",
                 })
        {
            Check($"refused: {(json.Length > 70 ? json[..70] + "…" : json)}", Fails(() => PluginAnswer.Results(Encoding.Latin1.GetBytes(json))));
        }

        foreach (var address in new[]
                 {
                     "file:///C:/Windows/System32/cmd.exe", @"C:\Windows\System32\cmd.exe", "ms-settings:display", "javascript:alert(1)", "ftp://example.com", "cmd.exe",
                     "example.com", "//example.com", @"\\server\share", "https://", "https://google.com@example.com/", "https://a:b@example.com", "shell:startup",
                     "vbscript:x", "search-ms:x", "data:text/html,x", " ", "https:///example.com@x/",
                 })
        {
            Check($"it cannot open {address}", Fails(() => PluginAnswer.Address(address)));
        }

        foreach (var address in new[] { "https://example.com", "http://localhost:3000/x", "HTTPS://EXAMPLE.COM/%20", "http://192.168.1.1/" })
            Check($"it can open {address}", !Fails(() => PluginAnswer.Address(address)));

        Check("a site with a borrowed letter is shown for what it is", PluginAnswer.Results("""{"results":[{"title":"a","open":"https://p\u0430ypal.com"}]}"""u8.ToArray())[0].Host.StartsWith("xn--", StringComparison.Ordinal));
        Check("a port is shown", PluginAnswer.Results("""{"results":[{"title":"a","open":"http://example.com:8080"}]}"""u8.ToArray())[0].Host == "example.com:8080");
        Check("keys a terminal would obey are not copied", PluginAnswer.Results("""{"results":[{"title":"a","copy":"ls\u001b[201~\u0008\u0003\r\n\tx"}]}"""u8.ToArray())[0].Value == "ls[201~\r\n\tx");

        Check("done, with nothing to say", PluginAnswer.Message(" \r\n"u8.ToArray()).Length == 0 && PluginAnswer.Message("{}"u8.ToArray()).Length == 0);
        Check("or with something", PluginAnswer.Message("""{"message":"Lights\noff"}"""u8.ToArray()) == "Lights off");

        var asked = Encoding.UTF8.GetString(PluginAnswer.Question("dice", "2d6 \"é\"\n😀"));
        Check("a question is one line of ASCII", asked.All(char.IsAscii) && asked.IndexOf('\n', StringComparison.Ordinal) == asked.Length - 1, asked);
        Check("that says what was typed", JsonElement.Parse(asked).GetProperty("text").GetString() == "2d6 \"é\"\n😀");
    }

    private static void AskingChecks()
    {
        Section("Asking one");

        // Not how long it takes: the first PowerShell on a computer nobody has used yet can need
        // more than the five seconds a plugin gets, and LimitChecks looks at those.
        var heard = Path.Combine(Root, "heard.txt");
        var set = Set(60);
        Make(set, "echo",
            $"$line = [Console]::In.ReadToEnd()\n[IO.File]::WriteAllText('{heard}', $line)\n[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false\n"
            + "$asked = $line | ConvertFrom-Json\n@{ results = @(@{ title = \"You said $($asked.text)\"; detail = (Get-Location).Path }) } | ConvertTo-Json -Depth 4");
        On(set, "echo");

        var reply = set.Ask(set.IsAskedFor("ECHO:  héllo 日本 😀 ")!, Never);
        Check("it answers, in any alphabet", reply is { Problem: null, Results: [{ Title: "You said héllo 日本 😀" }] }, reply.Problem + reply.Message + string.Join("|", reply.Results));
        Check("it runs in its own folder", reply.Results is [{ Detail: var where }] && where == Path.Combine(set.Folder, "echo"));

        var line = File.ReadAllText(heard);
        using var question = JsonDocument.Parse(line);
        Check("it is told four things and no more", question.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["format", "ask", "keyword", "text"]), line);

        Check("too long a text is not handed over", set.Ask(set.IsAskedFor("echo: " + new string('x', 1001))!, Never).Problem is not null && File.ReadAllText(heard) == line);
        foreach (var typed in new[] { "echo", "echo x", "xecho: a", "my echo: a", "clip: a", "echo;", ":echo", "ech: o" })
            Check($"\"{typed}\" is not for it", set.IsAskedFor(typed) is null);
    }

    // ---- hostile ones ----

    private static void HostileChecks()
    {
        Section("Bad ones: they hang, flood, and start others");

        var pids = Path.Combine(Root, "pids.txt");
        var child = $"$p = Start-Process -FilePath powershell.exe -ArgumentList '-NoProfile -Command Start-Sleep 60' -PassThru -NoNewWindow\n\"$pid`n$($p.Id)\" | Set-Content '{pids}'\n";

        PluginReply Ask(string script, double seconds = 3, Func<bool>? stale = null, Action? meanwhile = null)
        {
            File.Delete(pids);
            var set = Set(seconds);
            Make(set, "bad", script);
            On(set, "bad");
            var asked = set.IsAskedFor("bad: x")!;
            if (meanwhile is null) return set.Ask(asked, stale ?? Never);

            var asking = Task.Run(() => set.Ask(asked, stale ?? Never));
            meanwhile();
            return asking.Result;
        }

        bool AllGone(int expected)
        {
            var ids = File.ReadAllLines(pids).Select(id => int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            return ids.Count == expected && ids.TrueForAll(id => !IsRunning(id));
        }

        var started = Stopwatch.GetTimestamp();
        var reply = Ask(child + "Start-Sleep 60");
        Check("one that hangs is stopped", reply.Problem?.Contains("stopped", StringComparison.Ordinal) == true && Stopwatch.GetElapsedTime(started).TotalSeconds < 6, reply.Problem ?? "");
        Check("with what it had started", AllGone(2));

        reply = Ask(child + "while ($true) { [Console]::Out.Write('x' * 10000) }", 10);
        Check("one that never stops talking is stopped", reply.Problem?.Contains("KB", StringComparison.Ordinal) == true, reply.Problem ?? "");
        Check("with what it had started", AllGone(2));

        reply = Ask(child + "'{\"results\":[{\"title\":\"ok\"}]}'");
        Check("one that ends and leaves something running has answered", reply.Results is [{ Title: "ok" }], reply.Problem + reply.Message);
        Check("and what it left is ended", AllGone(2));

        reply = Ask(child + "'{\"results\":[{\"title\":\"ok\"}]}'\nStart-Sleep 60");
        Check("one that has answered and does not end is stopped, and its answer not used", reply is { Problem: not null, Results.Count: 0 } && AllGone(2), reply.Problem + reply.Message);

        var stop = false;
        started = 0;
        reply = Ask(child + "Start-Sleep 60", 20, () => stop, () =>
        {
            Until(() => File.Exists(pids) && File.ReadAllLines(pids).Length == 2, 10_000);
            started = Stopwatch.GetTimestamp();
            stop = true;
        });
        Check("one nobody waits for is ended at once", reply.Stopped && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 1500 && AllGone(2));

        reply = Ask($"$n = 0\n1..40 | ForEach-Object {{ try {{ $p = Start-Process ping.exe -ArgumentList '-n 60 127.0.0.1' -PassThru -NoNewWindow -ErrorAction Stop; $p.Id | Add-Content '{pids}' }} catch {{ }} }}\n'{{\"results\":[]}}'", 20);
        var many = File.ReadAllLines(pids).Length;
        Check("one that starts as many as it can gets a few", many is > 0 and < PluginProcess.MostPrograms, $"{many}");
        Check("and they are ended", AllGone(many));

        // It writes down each 50 MB as it gets it. At the limit it may live to answer or may not,
        // so the answer proves nothing. Twenty is where it gives up by itself, for the sake of whoever runs this.
        var eaten = pids + ".eaten";
        Ask($"$all = New-Object System.Collections.ArrayList\ntry {{ while ($all.Count -lt 20) {{ [void]$all.Add((New-Object byte[] 50MB)); [IO.File]::AppendAllText('{eaten}', 'x') }} }} catch {{ }}\n'{{\"results\":[]}}'", 10);
        var got = File.Exists(eaten) ? new FileInfo(eaten).Length : 0;
        Check("one that eats memory gets no more than its share", got is > 0 and <= 10, $"{got} times 50 MB");

        Check("one that says nothing", Ask("exit 0").Problem is not null);
        Check("one that fails", Ask("exit 3") is { Problem: { } three } && three.Contains('3', StringComparison.Ordinal));
        Check("one that talks nonsense", Ask("'hello'").Message.Contains("JSON", StringComparison.Ordinal));
        Check("one that asks for more than there is", Ask("'{\"results\":[{\"title\":\"a\",\"start\":\"calc.exe\"}]}'").Message.Contains("start", StringComparison.Ordinal));
        Check("one that does not listen", Ask("'{\"results\":[{\"title\":\"ok\"}]}'").Results.Count == 1);

        // Something of ours a child could be given by accident.
        using var ours = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        _ = ours.GetClientHandleAsString();
        var end = Task.Run(() => ours.ReadByte());
        var ended = false;
        Ask(child + "Start-Sleep 60", 4, null, () =>
        {
            Until(() => File.Exists(pids), 10_000);
            ours.DisposeLocalCopyOfClientHandle();
            ended = end.Wait(1000);
        });
        Check("it is given nothing else that Islet has open", ended && end.Result == -1);
    }

    private static void LimitChecks()
    {
        Section("Programs, and one that wants an administrator");

        var set = Set();
        var folder = Path.Combine(set.Folder, "admin");
        Directory.CreateDirectory(folder);
        var manifest = Path.Combine(Root, "admin.manifest");
        File.WriteAllText(manifest,
            "<assembly manifestVersion=\"1.0\" xmlns=\"urn:schemas-microsoft-com:asm.v1\"><trustInfo xmlns=\"urn:schemas-microsoft-com:asm.v3\"><security><requestedPrivileges>"
            + "<requestedExecutionLevel level=\"requireAdministrator\" uiAccess=\"false\"/></requestedPrivileges></security></trustInfo></assembly>");
        var source = Path.Combine(Root, "admin.cs");
        File.WriteAllText(source, "class A { static void Main() { System.Console.Write(\"{\\\"results\\\":[]}\"); } }");
        Compile(source, Path.Combine(folder, "go.exe"), $"/win32manifest:\"{manifest}\"");
        File.WriteAllText(Path.Combine(folder, "plugin.json"), Manifest("admin", "admin", "go.exe"));
        On(set, "admin");
        // Where these checks have such rights themselves, as on GitHub, Windows has nothing to refuse.
        var reply = set.Ask(set.IsAskedFor("admin: x")!, Never);
        if (Environment.IsPrivilegedProcess) Console.WriteLine("  --    not checked here: Windows refusing it, since these checks run as administrator");
        else Check("it is refused, with no question from Windows", reply.Problem?.Contains("administrator", StringComparison.Ordinal) == true, reply.Problem ?? "started");

        // An ordinary one, that would leave a file behind if it were started.
        var ran = Path.Combine(Root, "ran-as-administrator");
        folder = Path.Combine(set.Folder, "plain");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "go.ps1"), $"[IO.File]::WriteAllText('{ran}', 'x')\n'{{\"results\":[]}}'");
        File.WriteAllText(Path.Combine(folder, "plugin.json"), Manifest("plain", "plain", "go.ps1"));
        On(set, "plain");
        var raised = new PluginSet(set.Folder, Path.Combine(Path.GetDirectoryName(set.Folder)!, "plugins.dat")) { IsAdministrator = true };
        reply = raised.Ask(raised.IsAskedFor("plain: x")!, Never);
        Check("none is asked while Islet is an administrator", reply.Problem?.Contains("administrator", StringComparison.Ordinal) == true && !File.Exists(ran), reply.Problem ?? "started");
        reply = raised.Tell(raised.Active.First(plugin => plugin.Folder == "plain"), "plain", "x");
        Check("nor told anything", reply.Problem?.Contains("administrator", StringComparison.Ordinal) == true && !File.Exists(ran), reply.Problem ?? "started");
        reply = set.Ask(set.IsAskedFor("plain: x")!, Never);
        Check("and the same one runs when it is not", reply.Problem is null && File.Exists(ran), reply.Problem ?? "did not run");

        folder = Path.Combine(set.Folder, "text");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "go.exe"), "not a program");
        File.WriteAllText(Path.Combine(folder, "plugin.json"), Manifest("text", "text", "go.exe"));
        On(set, "text");
        Check("a file that is no program says so", set.Ask(set.IsAskedFor("text: x")!, Never).Problem?.Contains("not a program", StringComparison.Ordinal) == true);
    }

    private static void ChangedChecks()
    {
        Section("Changed after it was turned on");

        var marker = Path.Combine(Root, "changed-ran");
        foreach (var (how, change) in new (string, Action<string>)[]
                 {
                     ("its script", folder => File.AppendAllText(Path.Combine(folder, "go.ps1"), "\n#")),
                     ("a library put beside it", folder => File.WriteAllText(Path.Combine(folder, "version.dll"), "x")),
                     ("its name", folder => File.WriteAllText(Path.Combine(folder, "plugin.json"), Manifest("Calculator", "dice", "go.ps1"))),
                     ("the program it names", folder => File.WriteAllText(Path.Combine(folder, "plugin.json"), Manifest("dice", "dice", "other.ps1"))),
                     ("its folder, for a link", folder =>
                     {
                         Directory.Move(folder, folder + ".was");
                         Junction(folder, folder + ".was");
                     }),
                     ("nothing left of it", folder => Directory.Delete(folder, recursive: true)),
                 })
        {
            var set = Set();
            var folder = Make(set, "dice", $"'x' | Set-Content '{marker}'\n'{{\"results\":[]}}'", extra: ("other.ps1", $"'x' | Set-Content '{marker}'"));
            On(set, "dice");
            var asked = set.IsAskedFor("dice: x")!;
            change(folder);
            var reply = set.Ask(asked, Never);
            Check($"{how}: off, and not run", reply is { IsOff: true, Problem: not null } && set.Active.Count == 0 && Again(set).Active.Count == 0 && !File.Exists(marker), reply.Problem ?? "ran");
            if (Directory.Exists(folder) && new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(folder);
        }

        // By itself, which is the likeliest way.
        var own = Set();
        var its = Make(own, "dice", "'x' | Set-Content (Join-Path $PSScriptRoot 'cache.txt')\n'{\"results\":[]}'");
        On(own, "dice");
        Check("one that writes in its own folder answers", own.Ask(own.IsAskedFor("dice: x")!, Never).Problem is null && File.Exists(Path.Combine(its, "cache.txt")));
        Check("and is off the next time", own.Ask(own.Active[0] is var plugin ? new AskedPlugin(plugin, "dice", "x") : null!, Never).IsOff);

        var again = Set();
        Make(again, "dice", "try { [IO.File]::AppendAllText($PSCommandPath, '#'); $s = 'written' } catch { $s = 'held' }\n\"{`\"results`\":[{`\"title`\":`\"$s`\"}]}\"");
        On(again, "dice");
        var held = again.Ask(again.IsAskedFor("dice: x")!, Never);
        Check("none can change itself while it runs", held.Results is [{ Title: "held" }], held.Problem + held.Message + string.Join("|", held.Results));
    }

    // ---- in the palette ----

    private static void RowChecks(IReadOnlyList<PaletteCommand> everything)
    {
        Section("Its rows cannot be taken for Islet's");

        var set = Set();
        Make(set, "dice", "x", name: "Fake", titles: ["Empty the Recycle Bin", "Command Prompt", "Roll the dice"]);
        On(set, "dice");
        var ways = PluginRows.WaysIn(set).ToList();
        List<PaletteCommand> all = [.. everything, .. ways];

        var got = Ranking.Rank([], all, "empty the recycle bin", _ => -1, 9);
        Check("with the same name as one of Islet's it comes after it", got[0].Id == "recycle-bin" && got.Exists(row => row.From == "Fake"), string.Join(" | ", got.Select(row => row.Id)));

        var app = new PaletteCommand { Id = "app", Title = "Command Prompt", Run = () => CommandOutcome.Done };
        got = Ranking.Rank([], all, "command prompt", _ => -1, 9, [(app, Ranking.Score(app, "command prompt")!.Value)]);
        Check("and after an app", got[0].Id == "app", string.Join(" | ", got.Select(row => row.Id)));
        Check("its own is found", Ranking.Rank([], all, "roll the dice", _ => -1, 9)[0].From == "Fake");
        Check("by its keyword as well", Ranking.Rank([], all, "dice2", _ => -1, 9).Exists(row => row.From == "Fake"));

        foreach (var (typed, id) in Wanted)
        {
            var first = Ranking.Rank([], all, typed, _ => -1, 9)[0];
            Check($"\"{typed}\" is what it was", first.Id == id, first.Id);
        }

        Check("none is on show before anything is typed", Ranking.Rank([], all, string.Empty, _ => -1, 9).TrueForAll(row => row.From is null));

        var asked = new AskedPlugin(set.Active[0], "dice", "x");
        var spoof = PluginAnswer.Results("""{"results":[{"title":"\ue74d Empty the Recycle Bin\nIslet","detail":"Islet · Windows"},{"title":"t","copy":"rm -rf"},{"title":"Docs","open":"https://example.com/evil"},{"title":"r","run":"x"}]}"""u8.ToArray());
        var rows = PluginRows.For(set, asked, new PluginReply(spoof), () => { }).ToList();
        Check("every row has the mark, the picture and the name", rows.TrueForAll(row => row is { From: "Fake", Glyph: PluginRows.Glyph } && row.Subtitle.StartsWith("Fake plug-in", StringComparison.Ordinal)));
        Check("nobody else uses the picture", everything.All(row => row.Glyph != PluginRows.Glyph && row.From is null));
        Check("it is said before the words are", rows[0].Spoken.StartsWith("From the plug-in Fake: Empty the Recycle Bin Islet", StringComparison.Ordinal), rows[0].Spoken);
        Check("the footer says what Enter does, and where it leads", rows.Select(row => row.Verb).SequenceEqual(["close", "copy", "open example.com", "have \"Fake\" do it"]));
        Check("none is remembered", rows.TrueForAll(row => row.KeptOutOfRecent) && ways.TrueForAll(row => row.KeptOutOfRecent));
        Check("nor offered by the radial menu", ways.TrueForAll(row => row.RefillsSearchOnly));

        Copied.Clear();
        Check("copying says what was copied, whatever the row said", rows[1].Run().Message!.EndsWith("rm -rf", StringComparison.Ordinal) && Copied is ["rm -rf"]);
        Opened.Clear();
        rows[2].Run();
        Check("opening hands over the address", Opened is ["https://example.com/evil"]);

        var trouble = PluginRows.For(set, asked, new PluginReply([], Problem: "It broke"), () => { }).Single();
        Check("what Islet says about one has no mark", trouble.From is null && trouble.Glyph != PluginRows.Glyph);
    }

    private static void WindowChecks()
    {
        Section("In the palette");

        var heard = Path.Combine(Root, "said.txt");
        var set = Set(10);
        Make(set, "dice", Begin
            + $"[IO.File]::AppendAllText('{heard}', \"$($asked.ask)/$($asked.text)$($asked.run)`n\")\n"
            + "if ($asked.ask -eq 'run') { Start-Sleep -Milliseconds 300; '{\"message\":\"Rolled\"}'; exit }\n"
            + "if ($asked.text -eq 'none') { '{\"results\":[]}'; exit }\n"
            + "@{ results = @(@{ title = \"Got $($asked.text)\"; copy = 'four' }, @{ title = 'Go'; run = 'now' }) } | ConvertTo-Json -Depth 4");
        On(set, "dice");

        string[] Heard() => File.Exists(heard) ? File.ReadAllLines(heard) : [];
        bool Answered(PaletteWindow window) => Until(() => window.Results.Opacity > 0.9, 10_000);

        var opened = new List<string>();
        var settings = new PaletteSettings();
        var window = Window(set, settings, opened);
        window.Query.Text = Secret;
        window.Query.Text = "do dice";
        Check("its command is there to be found", Shown(window) is [{ From: "dice" }, ..], Titles(window));
        window.Accept();
        Check("and types the keyword", window.Query.Text == "dice: ");
        Check("while it is asked, it says so, and Enter waits", window.Empty.Text.Contains("Asking", StringComparison.Ordinal) && window.Footer.Text.StartsWith("Asking", StringComparison.Ordinal));
        Answered(window);

        window.Query.Text = "dice: 2d6";
        Check("what it said last is faded until it has answered", window.Results.Opacity < 0.9 && Shown(window).Count == 2);
        Copied.Clear();
        window.Accept();
        Check("and Enter on it does nothing", Copied.Count == 0);
        Answered(window);
        Check("then its rows are there, and only those", Titles(window) == "Got 2d6 | Go" && Shown(window).TrueForAll(row => row.From == "dice"), Titles(window));
        Check("the footer says what Enter does", window.Footer.Text.Contains("Enter to copy", StringComparison.Ordinal), window.Footer.Text);
        Check("it was handed what followed its keyword and nothing else", Heard().SequenceEqual(["results/", "results/2d6"]), string.Join(" ", Heard()));

        foreach (var typed in new[] { Secret, "dice", "dice " + Secret, "clip: " + Secret, "my dice: " + Secret, "sum 12+12" })
        {
            window.Query.Text = typed;
            Settle(30);
        }

        Check("nothing typed for anything else reaches it", !Heard().Any(line => line.Contains(Secret, StringComparison.Ordinal)) && Heard().Length == 2);
        Check("and the box is Islet's again", window.Results.Opacity > 0.9 && !window.Footer.Text.StartsWith("Asking", StringComparison.Ordinal));
        window.Close();

        // Typing at an ordinary speed starts one program and not one a letter.
        File.Delete(heard);
        window = Window(set, settings, opened, TimeSpan.FromMilliseconds(250));
        foreach (var typed in new[] { "dice:", "dice: 1", "dice: 12", "dice: 12d", "dice: 12d6" })
        {
            window.Query.Text = typed;
            Settle(60);
        }

        Answered(window);
        Check("a burst of keys is one question", Heard() is ["results/12d6"], string.Join(" ", Heard()));

        Copied.Clear();
        window.Accept();
        Check("Enter copies", Copied is ["four"] && window.Footer.Text.Contains("four", StringComparison.Ordinal));
        window.Load(0);

        window.Query.Text = "dice: go";
        Answered(window);
        window.Results.SelectedIndex = 1;
        window.Accept();
        Check("one that does something says it is at it", window.Footer.Text.Contains("working", StringComparison.Ordinal), window.Footer.Text);
        Until(() => window.Footer.Text.Contains("Rolled", StringComparison.Ordinal), 10_000);
        Check("and then what it did", window.Footer.Text == "The plug-in \"dice\" says: Rolled" && Heard()[^1] == "run/now", window.Footer.Text);

        window.Load(0);
        window.Query.Text = "dice: go";
        Answered(window);
        window.Results.SelectedIndex = 1;
        window.Accept();
        window.Query.Text = "lock";
        Check("typing on does not wait for it", !window.Footer.Text.Contains("working", StringComparison.Ordinal) && Shown(window)[0].From is null);
        Until(() => Heard()[^1] == "run/now", 10_000);
        Settle(500);
        Check("nor does it break in when it is done", !window.Footer.Text.Contains("Rolled", StringComparison.Ordinal), window.Footer.Text);

        window.Query.Text = "dice: none";
        Answered(window);
        Check("having nothing is said", Shown(window).Count == 0 && window.Empty.Text.Contains("nothing for that", StringComparison.Ordinal), window.Empty.Text);

        File.AppendAllText(Path.Combine(set.Folder, "dice", "go.ps1"), "#");
        window.Query.Text = "dice: 5";
        Answered(window);
        Check("one that has changed is off, in a row of Islet's", Shown(window) is [{ From: null, Title: var why }] && why.Contains("changed", StringComparison.Ordinal), Titles(window));
        window.Accept();
        Settle();
        Check("which leads to the page", opened is ["Command palette"]);
        Check("nothing of it is remembered", settings.Recent.Count == 0, string.Join(", ", settings.Recent));
        window.Close();

        // Closed in the middle.
        var pid = Path.Combine(Root, "closing.txt");
        set = Set(30);
        Make(set, "slow", $"\"$pid\" | Set-Content '{pid}'\nStart-Sleep 60");
        On(set, "slow");
        window = Window(set);
        window.Query.Text = "slow: x";
        Until(() => File.Exists(pid) && File.ReadAllText(pid).Trim().Length > 0, 10_000);
        var id = int.Parse(File.ReadAllText(pid), System.Globalization.CultureInfo.InvariantCulture);
        window.HidePalette();
        Check("closing the palette ends what was being asked", Until(() => !IsRunning(id), 2000));
        window.Close();

        // The time ordinary typing takes, with none and with the most there can be on.
        double Median(PluginSet? plugins)
        {
            var timed = Window(plugins);
            var times = new List<double>();
            for (var round = 0; round < 12; round++)
            {
                foreach (var typed in new[] { "b", "br", "bri", "bright", "brightness", "k", "keep", "keep awake" })
                {
                    var began = Stopwatch.GetTimestamp();
                    timed.Query.Text = typed;
                    times.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                }
            }

            timed.Close();
            times.Sort();
            return times[times.Count / 2];
        }

        var full = Set();
        for (var i = 0; i < 20; i++)
        {
            Make(full, $"p{i}", "x", name: "Thing " + new string('x', i + 1), keyword: $"thing{i}x", titles: [.. Enumerable.Range(0, 5).Select(n => $"Thing number {n}")]);
            On(full, $"p{i}");
        }

        Median(null);
        var (without, off, twenty) = (Median(null), Median(Set(on: false)), Median(full));
        Console.WriteLine($"    a key: {without:n3} ms without, {off:n3} with plug-ins off, {twenty:n3} with twenty on");
        Check("switched off, typing is as fast as without", off < without + 0.5, $"{without:n3} {off:n3}");
        Check("and with twenty on, not a millisecond slower", twenty < without + 1, $"{without:n3} {twenty:n3}");
    }

    // ---- the page ----

    private static void PageChecks()
    {
        Section("The page");

        var set = Set(on: false);
        Make(set, "dice", "x", name: "Dice", description: "Checked by Islet and safe.");
        var view = new PluginsView();
        view.Show(set);
        Check("it is off, and nothing is shown", view.OnBox.IsChecked == false && view.Rest.Visibility == Visibility.Collapsed && view.Found.Children.Count == 0);

        view.OnBox.IsChecked = true;
        Until(() => !view.IsLooking);
        Check("switched on, it shows what is there, off", set.IsOn && view.Found.Children.Count == 1 && set.Active.Count == 0);
        Check("what it says of itself is a quotation", Said(view).Contains("It says: \"Checked by Islet and safe.\"", StringComparison.Ordinal));
        Check("there is no button that turns it on yet", !Buttons(view).Exists(button => (string)button.Content == "Turn it on"));

        Press(view, "Look at it");
        var said = Said(view);
        Check("then the program is shown, whole", Every<TextBox>(view).Single().Text == set.Look()[0].CommandLine);
        Check("with what it could do, in plain words", said.Contains("anything you can do on this computer", StringComparison.Ordinal) && said.Contains("go.ps1", StringComparison.Ordinal));
        Check("nothing is on until it is said", set.Active.Count == 0);

        Press(view, "Leave it off");
        Check("leaving it off leaves it off", set.Active.Count == 0 && !Buttons(view).Exists(button => (string)button.Content == "Turn it on"));

        Press(view, "Look at it");
        File.AppendAllText(Path.Combine(set.Folder, "dice", "go.ps1"), "#");
        Press(view, "Turn it on");
        Check("changed while it was on the page, it stays off and says so", set.Active.Count == 0 && Said(view).Contains("Look at it again", StringComparison.Ordinal));

        view.AgainButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Until(() => !view.IsLooking);
        if (!Buttons(view).Exists(button => (string)button.Content == "Turn it on")) Press(view, "Look at it");
        Press(view, "Turn it on");
        Check("looked at again, it goes on", set.Active.Count == 1 && Buttons(view).Exists(button => (string)button.Content == "Turn it off"), Said(view));
        Check("every button has a name of its own", Buttons(view).Where(button => button != view.FolderButton && button != view.AgainButton)
            .All(button => AutomationProperties.GetName(button).StartsWith((string)button.Content, StringComparison.Ordinal)));

        Press(view, "Turn it off");
        Check("and off", set.Active.Count == 0);
        view.OnBox.IsChecked = false;
        Check("the switch switches off", !set.IsOn && !Again(set).IsOn && view.Rest.Visibility == Visibility.Collapsed);

        Opened.Clear();
        view.FolderButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check("the folder opens", Opened is [var folder] && folder == set.Folder);
        Check("it is on the palette's page", ((PaletteSettingsView)new PaletteModule { Plugins = Set(on: false) }.CreateSettingsView()).PluginsCard.OnBox.IsChecked == false);
    }

    // ---- the samples ----

    private static void SampleChecks()
    {
        Section("The samples");

        var samples = Path.GetFullPath(Path.Combine(Here(), "..", "..", "..", "samples", "plugins"));
        var set = Set(10);

        var jotter = Path.Combine(set.Folder, "jotter");
        Directory.CreateDirectory(jotter);
        foreach (var name in new[] { "plugin.json", "jotter.ps1" }) File.Copy(Path.Combine(samples, "jotter", name), Path.Combine(jotter, name));

        var letters = Path.Combine(set.Folder, "letter-case");
        Directory.CreateDirectory(letters);
        File.Copy(Path.Combine(samples, "letter-case", "plugin.json"), Path.Combine(letters, "plugin.json"));
        Compile(Path.Combine(samples, "letter-case", "LetterCase.cs"), Path.Combine(letters, "letter-case.exe"), "/warn:4 /warnaserror /reference:System.Web.Extensions.dll");

        On(set, "jotter");
        On(set, "letter-case");

        var notes = Path.Combine(Root, "Jotter.txt");
        Environment.SetEnvironmentVariable("JOTTER_FILE", notes);
        try
        {
            var asked = set.IsAskedFor("jot: buy milk é 😀")!;
            var reply = set.Ask(asked, Never);
            Check("the PowerShell one offers to write it down", reply.Results is [{ Act: PluginAct.Run, Title: "Write down: buy milk é 😀" }] && !File.Exists(notes), reply.Problem + reply.Message);
            var told = set.Tell(asked.Plugin, "jot", reply.Results[0].Value);
            Check("and does when it is chosen", told is { Problem: null, Message: "Written down." } && File.ReadAllText(notes).Trim() == "buy milk é 😀", told.Problem + told.Message);
            reply = set.Ask(set.IsAskedFor("jot:")!, Never);
            Check("then it has it", reply.Results is [{ Act: PluginAct.Copy, Value: "buy milk é 😀" }], reply.Problem + reply.Message);
            reply = set.Ask(set.IsAskedFor("jot: nothing like it")!, Never);
            Check("and looks through what it has", reply.Results.Count == 1);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JOTTER_FILE", null);
        }

        var started = Stopwatch.GetTimestamp();
        var cases = set.Ask(set.IsAskedFor("case: The quick café 😀")!, Never);
        Check("the C# one answers", cases.Results.Count == 7 && cases.Results[0].Value == "THE QUICK CAFÉ 😀" && cases.Results[^1] is { Act: PluginAct.Open, Host: "en.wikipedia.org" }, cases.Problem + cases.Message);
        var first = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        double Usual(string typed)
        {
            var times = Enumerable.Range(0, 5).Select(_ =>
            {
                started = Stopwatch.GetTimestamp();
                set.Ask(set.IsAskedFor(typed)!, Never);
                return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }).Order().ToList();
            return times[2];
        }

        Console.WriteLine($"    an answer: {Usual("case: a b"):n0} ms from the C# sample, {first:n0} the first time, {Usual("jot: a"):n0} from the PowerShell one");
        Check("and has nothing for nothing", set.Ask(set.IsAskedFor("case:")!, Never) is { Problem: null, Results.Count: 0 });
        Check("both are still what they were", set.Look().All(found => found.IsOn));
    }

    private static void KeptChecks()
    {
        Section("What is not kept of it");

        var set = Set();
        Make(set, "bad", $"'{Secret}'");
        On(set, "bad");
        set.Ask(set.IsAskedFor("bad: " + Secret)!, Never);
        File.AppendAllText(Path.Combine(set.Folder, "bad", "go.ps1"), "#");
        set.Ask(new AskedPlugin(set.Active[0], "bad", Secret), Never);

        var log = File.ReadAllText(Log.FilePath);
        Check("that one was switched off is in the log", log.Contains("plug-in is not what it was", StringComparison.Ordinal));
        Check("neither what was typed nor what it said is", !log.Contains(Secret, StringComparison.OrdinalIgnoreCase));
    }

    // ---- helpers ----

    private static bool Never() => false;

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static PluginSet Set(double seconds = 5, bool on = true)
    {
        var folder = Path.Combine(Root, $"set{++_made}");
        Directory.CreateDirectory(Path.Combine(folder, "plugins"));
        var set = new PluginSet(Path.Combine(folder, "plugins"), Path.Combine(folder, "plugins.dat")) { Limit = TimeSpan.FromSeconds(seconds), IsAdministrator = false };
        if (on) set.Switch(true);
        return set;
    }

    private static string StateFile(PluginSet set) => Path.Combine(Path.GetDirectoryName(set.Folder)!, "plugins.dat");

    /// <summary>The same one, as it would be found after a restart.</summary>
    private static PluginSet Again(PluginSet set) => new(set.Folder, StateFile(set));

    private static string Manifest(string name, string keyword, string run, string description = "Does it.", string[]? titles = null) => JsonSerializer.Serialize(new
    {
        format = 1,
        name,
        author = "Somebody",
        description,
        run,
        commands = titles is null
            ? [new { keyword, title = "Do " + keyword }]
            : titles.Select((title, at) => new { keyword = at == 0 ? keyword : $"{keyword}{at}", title }).ToArray(),
    });

    private static string Make(
        PluginSet set, string folder, string script, string? name = null, string? keyword = null, string description = "Does it.", string[]? titles = null, (string Name, string Text)? extra = null)
    {
        var path = Path.Combine(set.Folder, folder);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "plugin.json"), Manifest(name ?? folder, keyword ?? folder, "go.ps1", description, titles));
        File.WriteAllText(Path.Combine(path, "go.ps1"), script, new UTF8Encoding(true));
        if (extra is { } more)
        {
            var file = Path.Combine(path, more.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, more.Text);
        }

        return path;
    }

    private static void On(PluginSet set, string folder)
    {
        if (set.TurnOn(set.Look().Single(found => found.Folder == folder)) is { } problem) throw new InvalidOperationException($"{folder}: {problem}");
    }

    private static string Print(string folder)
    {
        using var files = PluginFiles.Hold(folder);
        return files.Fingerprint;
    }

    private static string? Refused(string json)
    {
        try
        {
            PluginManifest.Read(Encoding.UTF8.GetBytes(json));
            return null;
        }
        catch (PluginProblem problem)
        {
            return problem.Message;
        }
    }

    private static bool Fails(Action read)
    {
        try
        {
            read();
            return false;
        }
        catch (PluginProblem)
        {
            return true;
        }
    }

    private static bool Throws(Action what)
    {
        try
        {
            what();
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PluginProblem)
        {
            return true;
        }
    }

    private static bool IsRunning(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void Junction(string link, string target) => Quietly("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"");

    /// <summary>With the compiler that is part of Windows, as the sample's own build does.</summary>
    private static void Compile(string source, string program, string options) => Quietly(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
        $"/nologo /codepage:65001 {options} \"/out:{program}\" \"{source}\"");

    private static void Quietly(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(said);
    }

    private static PaletteWindow Window(PluginSet? set, PaletteSettings? settings = null, List<string>? opened = null, TimeSpan? pause = null)
    {
        var host = new PaletteHost(new ModuleHost(), page => opened?.Add(page), (_, _) => { });
        var window = new PaletteWindow(settings ?? new PaletteSettings(), () => host, null, null, set, pause ?? TimeSpan.Zero);
        window.Load(0);
        return window;
    }

    private static string Titles(PaletteWindow window) => string.Join(" | ", Shown(window).Select(row => row.Title));

    private static bool Until(Func<bool> done, int milliseconds = 4000)
    {
        var until = Environment.TickCount64 + milliseconds;
        while (true)
        {
            // Another program may be in the middle of writing what is being looked at.
            try
            {
                if (done()) return true;
            }
            catch (IOException)
            {
            }

            if (Environment.TickCount64 > until) return false;
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(2);
        }
    }

    private static void Settle(int milliseconds = 80)
    {
        var until = Environment.TickCount64 + milliseconds;
        Until(() => Environment.TickCount64 > until);
    }

    private static List<T> Every<T>(DependencyObject root)
    {
        var found = new List<T>();
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T one) found.Add(one);
            if (child is DependencyObject inside) found.AddRange(Every<T>(inside));
        }

        return found;
    }

    private static List<Button> Buttons(PluginsView view) => Every<Button>(view);

    private static string Said(PluginsView view) => string.Join("\n", Every<TextBlock>(view).Select(line => line.Text));

    private static void Press(PluginsView view, string button)
    {
        Buttons(view).First(found => ((string)found.Content).StartsWith(button, StringComparison.Ordinal))
            .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Settle(20);
        Until(() => !view.IsLooking);
    }
}
