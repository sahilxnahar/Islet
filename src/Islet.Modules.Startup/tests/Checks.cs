// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;

namespace Islet.Modules.Startup.Tests;

/// <summary>
/// Headless checks over plain data: command lines, the twelve-byte record, task files,
/// app manifests, the shell's log, and which process belongs to which entry.
///
/// Nothing here reads this computer's startup entries or writes to the registry. The
/// files that "exist" are the ones in the list each check is given.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        QuotedCommands();
        UnquotedCommands();
        MissingFiles();
        HostedCommands();
        RecordChecks();
        TaskChecks();
        ManifestChecks();
        LogChecks();
        CostChecks();
        AssembleChecks();
        CautionChecks();
        SwitchRules();
        WordingChecks();
        SortChecks();

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    // ---- command lines -----------------------------------------------------

    private static readonly Dictionary<string, string> Variables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["%windir%"] = @"C:\WINDOWS",
        ["%ProgramFiles%"] = @"C:\Program Files",
        ["%LOCALAPPDATA%"] = @"C:\Users\me\AppData\Local",
    };

    private static string Expand(string text)
    {
        foreach (var (name, value) in Variables) text = text.Replace(name, value, StringComparison.OrdinalIgnoreCase);
        return text;
    }

    private static ParsedCommand Parse(string command, params string[] files) =>
        new CommandLine(Expand,
            path => path.StartsWith(@"E:\", StringComparison.OrdinalIgnoreCase) ? FilePresence.Unknown
                : files.Contains(path, StringComparer.OrdinalIgnoreCase) ? FilePresence.Present : FilePresence.Missing,
            [@"C:\WINDOWS\system32", @"C:\WINDOWS"]).Parse(command);

    private static void Runs(string what, ParsedCommand got, string program, string arguments, FilePresence presence)
    {
        Eq($"{what}: program", program, got.Program);
        Eq($"{what}: arguments", arguments, got.Arguments);
        Eq($"{what}: presence", presence, got.Presence);
    }

    private static void QuotedCommands()
    {
        Section("Quoted commands");
        const string Everything = @"C:\Program Files\Everything\Everything.exe";
        Runs("quoted with a switch", Parse($"\"{Everything}\" -startup", Everything), Everything, "-startup", FilePresence.Present);
        Runs("no space after the quote", Parse($"\"{Everything}\"-startup", Everything), Everything, "-startup", FilePresence.Present);
        Runs("the closing quote is missing", Parse($"\"{Everything}", Everything), Everything, "", FilePresence.Present);
        Runs("spaces around it", Parse($"   \"{Everything}\"  ", Everything), Everything, "", FilePresence.Present);
        Runs("a variable inside quotes", Parse("\"%ProgramFiles%\\Everything\\Everything.exe\"", Everything), Everything, "", FilePresence.Present);
        Runs("quoted without .exe", Parse("\"C:\\Program Files\\Everything\\Everything\"", Everything), Everything, "", FilePresence.Present);
        Runs("empty", Parse(""), "", "", FilePresence.Unknown);
        Runs("only quotes", Parse("\"\""), "", "", FilePresence.Unknown);
    }

    private static void UnquotedCommands()
    {
        Section("Unquoted commands, where every space could be the end");
        const string Hp = @"C:\Program Files\HP\HP System Event Utility\Host Launcher\HpseuHostLauncher.exe";
        Runs("a path with six spaces in it", Parse(Hp, Hp), Hp, "", FilePresence.Present);

        const string Dock = @"C:\Program Files (x86)\StreamDock\StreamDock.exe";
        Runs("and a switch after it", Parse($"{Dock} --RunInBackground", Dock), Dock, "--RunInBackground", FilePresence.Present);

        // What CreateProcess does, and why an unquoted path is a known hazard: if
        // somebody puts a program at C:\Program.exe, that is what runs.
        Runs("the shortest match wins, as Windows has it",
            Parse($"{Dock} --x", Dock, @"C:\Program.exe"), @"C:\Program.exe", @"Files (x86)\StreamDock\StreamDock.exe --x", FilePresence.Present);

        Runs("the path has no extension", Parse(@"C:\Tools\My App\run -q", @"C:\Tools\My App\run.exe"),
            @"C:\Tools\My App\run.exe", "-q", FilePresence.Present);
        Runs("a variable", Parse(@"%windir%\system32\SecurityHealthSystray.exe", @"C:\WINDOWS\system32\SecurityHealthSystray.exe"),
            @"C:\WINDOWS\system32\SecurityHealthSystray.exe", "", FilePresence.Present);
        Runs("a bare name is looked for where Windows looks", Parse("ctfmon.exe /n", @"C:\WINDOWS\system32\ctfmon.exe"),
            @"C:\WINDOWS\system32\ctfmon.exe", "/n", FilePresence.Present);
        Runs("a bare name with no extension", Parse("ctfmon", @"C:\WINDOWS\system32\ctfmon.exe"),
            @"C:\WINDOWS\system32\ctfmon.exe", "", FilePresence.Present);
        Runs("a quoted argument is left alone", Parse("C:\\a\\b.exe --dir \"C:\\x y\"", @"C:\a\b.exe"),
            @"C:\a\b.exe", "--dir \"C:\\x y\"", FilePresence.Present);
        Runs("a variable nobody has set stays as written", Parse(@"%NOPE%\a.exe"), @"%NOPE%\a.exe", "", FilePresence.Missing);
    }

    private static void MissingFiles()
    {
        Section("Programs that are not there");
        Runs("quoted", Parse("\"C:\\Gone\\old.exe\" -x"), @"C:\Gone\old.exe", "-x", FilePresence.Missing);
        Runs("unquoted with spaces names the whole path, not C:\\Program",
            Parse(@"C:\Program Files\Gone App\old.exe /tray"), @"C:\Program Files\Gone App\old.exe", "/tray", FilePresence.Missing);
        Runs("a bare name nowhere to be found", Parse("nosuch.exe -a"), "nosuch.exe", "-a", FilePresence.Missing);
        Runs("no extension at all", Parse(@"C:\Gone Folder\thing"), @"C:\Gone Folder\thing", "", FilePresence.Missing);
        Runs("a drive that is not plugged in is not a leftover",
            Parse(@"E:\Portable Apps\tool.exe -m"), @"E:\Portable Apps\tool.exe", "-m", FilePresence.Unknown);

        Ok("missing is a leftover", Entry("a", Parse("\"C:\\Gone\\old.exe\"")).IsLeftover);
        Ok("unknown is not", !Entry("a", Parse(@"E:\x.exe")).IsLeftover);
        Ok("nothing to look for is not", !Entry("a", null).IsLeftover);
    }

    private static void HostedCommands()
    {
        Section("Commands that run something inside a Windows program");
        const string Rundll = @"C:\WINDOWS\system32\rundll32.exe";
        const string Dll = @"C:\Program Files\Some Maker\helper.dll";

        void Hosts(string what, string command, string subject, FilePresence presence, params string[] files)
        {
            var got = Parse(command, files);
            Eq($"{what}: subject", subject, got.Subject);
            Eq($"{what}: presence", presence, got.Presence);
            Ok($"{what}: hosted", got.IsHosted);
        }

        Hosts("rundll32, quoted", $"rundll32.exe \"{Dll}\",Start -q", Dll, FilePresence.Present, Rundll, Dll);
        Hosts("rundll32, unquoted with spaces", $"{Rundll} {Dll},Start", Dll, FilePresence.Present, Rundll, Dll);
        Hosts("rundll32, the comma inside the quotes", $"{Rundll} \"{Dll},Start\"", Dll, FilePresence.Present, Rundll, Dll);
        Hosts("rundll32, the DLL is gone", $"{Rundll} \"{Dll}\",Start", Dll, FilePresence.Missing, Rundll);
        Hosts("rundll32, a bare name without .dll", "rundll32 shell32,Control_RunDLL", @"C:\WINDOWS\system32\shell32.dll",
            FilePresence.Present, Rundll, @"C:\WINDOWS\system32\shell32.dll");
        Hosts("powershell -File", "powershell.exe -NoProfile -File \"C:\\My Scripts\\go.ps1\"", @"C:\My Scripts\go.ps1",
            FilePresence.Missing, @"C:\WINDOWS\system32\powershell.exe");
        Hosts("wscript", "wscript.exe //B \"C:\\s\\a.vbs\"", @"C:\s\a.vbs", FilePresence.Present, @"C:\WINDOWS\system32\wscript.exe", @"C:\s\a.vbs");
        Hosts("cmd /c with a file", "cmd.exe /c \"C:\\s\\a.bat\"", @"C:\s\a.bat", FilePresence.Present, @"C:\WINDOWS\system32\cmd.exe", @"C:\s\a.bat");
        Hosts("cmd /c with a built-in is only cmd", "cmd.exe /q /c rmdir /s /q \"C:\\old\"", @"C:\WINDOWS\system32\cmd.exe",
            FilePresence.Present, @"C:\WINDOWS\system32\cmd.exe");
    }

    // ---- the record --------------------------------------------------------

    private static void RecordChecks()
    {
        Section("The on/off record");
        var now = new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

        Ok("no record is on", ApprovalRecord.IsOn(null));
        Ok("an empty record is on", ApprovalRecord.IsOn([]));
        foreach (byte state in new byte[] { 0, 2, 4, 6 }) Ok($"{state:x2} is on", ApprovalRecord.IsOn(Record(state)));
        foreach (byte state in new byte[] { 1, 3, 5, 7, 9 }) Ok($"{state:x2} is off", !ApprovalRecord.IsOn(Record(state)));

        var off = ApprovalRecord.Switched(null, on: false, now);
        Eq("off, from nothing", "03000000", Convert.ToHexString(off)[..8]);
        Eq("twelve bytes", 12, off.Length);
        Eq("the time comes back", now, ApprovalRecord.SwitchedOffAt(off));
        Eq("on again is Windows' own on", "020000000000000000000000", Convert.ToHexString(ApprovalRecord.Switched(off, on: true, now)));
        Eq("on, from nothing", "020000000000000000000000", Convert.ToHexString(ApprovalRecord.Switched(null, on: true, now)));
        Eq("other bits are kept, off", (byte)5, ApprovalRecord.Switched(Record(4), on: false, now)[0]);
        Eq("other bits are kept, on", (byte)4, ApprovalRecord.Switched(Record(5), on: true, now)[0]);
        Eq("01 becomes 02 and not 00", (byte)2, ApprovalRecord.Switched(Record(1), on: true, now)[0]);
        Eq("a short record is replaced by a whole one", 12, ApprovalRecord.Switched([3], on: false, now).Length);
        Eq("off with no time says so", null, ApprovalRecord.SwitchedOffAt(Record(3)));
        Eq("on has no time", null, ApprovalRecord.SwitchedOffAt(Record(2)));
        Eq("a nonsense time is no time", null, ApprovalRecord.SwitchedOffAt([3, 0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 127]));
    }

    private static byte[] Record(byte state)
    {
        var record = new byte[12];
        record[0] = state;
        return record;
    }

    // ---- tasks and packages ------------------------------------------------

    private static void TaskChecks()
    {
        Section("Scheduled task files");

        static string Task(string triggers, string rest = "<Actions><Exec><Command>C:\\a b\\c.exe</Command><Arguments>-z</Arguments></Exec></Actions>") =>
            $"<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers>{triggers}</Triggers>{rest}</Task>";
        static bool IsMe(string who) => who == "PC\\me";

        var plain = TaskFile.Parse(Task("<LogonTrigger/>"), IsMe)!;
        Ok("a logon trigger counts", plain.StartsAtSignIn);
        Eq("the command is quoted, so its spaces are not guessed at", "\"C:\\a b\\c.exe\" -z", plain.Command);
        Eq("no delay", null, plain.Delay);

        Ok("a disabled trigger does not", !TaskFile.Parse(Task("<LogonTrigger><Enabled>false</Enabled></LogonTrigger>"), IsMe)!.StartsAtSignIn);
        Ok("somebody else's sign-in does not", !TaskFile.Parse(Task("<LogonTrigger><UserId>PC\\you</UserId></LogonTrigger>"), IsMe)!.StartsAtSignIn);
        Ok("mine does", TaskFile.Parse(Task("<LogonTrigger><UserId>PC\\me</UserId></LogonTrigger>"), IsMe)!.StartsAtSignIn);
        Ok("starting with the computer is not signing in", !TaskFile.Parse(Task("<BootTrigger/>"), IsMe)!.StartsAtSignIn);
        Eq("a delay", TimeSpan.FromMinutes(15), TaskFile.Parse(Task("<LogonTrigger><Delay>PT15M</Delay></LogonTrigger>"), IsMe)!.Delay);
        Eq("two triggers, the sooner one", null,
            TaskFile.Parse(Task("<LogonTrigger><Delay>PT15M</Delay></LogonTrigger><LogonTrigger/>"), IsMe)!.Delay);
        Eq("a delay that is not one", null, TaskFile.Parse(Task("<LogonTrigger><Delay>soon</Delay></LogonTrigger>"), IsMe)!.Delay);

        var com = TaskFile.Parse(Task("<LogonTrigger/>", "<Actions><ComHandler><ClassId>{1}</ClassId></ComHandler></Actions>"), IsMe)!;
        Eq("no program", null, com.Command);
        Eq("a class instead", "{1}", com.ClassId);
        Ok("administrator", TaskFile.Parse(Task("<LogonTrigger/>",
            "<Principals><Principal><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"), IsMe)!.AsAdministrator);
        Ok("another account", TaskFile.Parse(Task("<LogonTrigger/>",
            "<Principals><Principal><UserId>S-1-5-18</UserId></Principal></Principals>"), IsMe)!.AsAnotherAccount);
        Eq("not XML", null, TaskFile.Parse("<Task", IsMe));

        Eq("an account number is dropped from a name", "OmenOverlay",
            StartupReader.TaskName(@"\OmenOverlay-sid-S-1-5-21-1111111111-2222222222-3333333333-1001"));
        Eq("a plain name is left alone", "Office Actions Server", StartupReader.TaskName(@"\Microsoft\Office\Office Actions Server"));
    }

    private static void ManifestChecks()
    {
        Section("App manifests");
        const string Manifest =
            "<Package xmlns:d=\"x\"><Applications><Application Id=\"App\"><Extensions>" +
            "<d:Extension Category=\"windows.startupTask\" Executable=\"bin\\Go.exe\"><d:StartupTask TaskId=\"One\" DisplayName=\"Blip\"/></d:Extension>" +
            "<d:Extension Category=\"windows.startupTask\"><d:StartupTask TaskId=\"Two\" DisplayName=\"ms-resource:Name\"/></d:Extension>" +
            "</Extensions></Application></Applications></Package>";

        Eq("program", "bin\\Go.exe", PackageTask.Find(Manifest, "one")?.Executable);
        Eq("name", "Blip", PackageTask.Find(Manifest, "One")?.DisplayName);
        Eq("a task with no program of its own", null, PackageTask.Find(Manifest, "Two")?.Executable);
        Eq("a task that is not declared", null, PackageTask.Find(Manifest, "Three"));
        Eq("a broken manifest", null, PackageTask.Find("<Package", "One"));
        foreach (var (state, on) in new[] { (0, false), (1, false), (2, true), (3, false), (4, true) })
            Eq($"state {state}", on, PackageTask.IsOn(state, waiting: false));
        Ok("on, but Windows is still waiting for it to be opened", !PackageTask.IsOn(2, waiting: true));
        Ok("and that is said", PackageTask.Note(2, waiting: true) is not null);
        Ok("policy does not wait", PackageTask.IsOn(4, waiting: true));
        Ok("policy is mentioned", PackageTask.Note(3, false) is not null && PackageTask.Note(2, false) is null);
    }

    // ---- the log -----------------------------------------------------------

    private static readonly DateTime SignIn = new(2026, 12, 23, 2, 8, 2, DateTimeKind.Utc);

    private static DateTime At(double seconds) => SignIn.AddSeconds(seconds);

    private static ShellEvent Start(double at, string command) => new(At(at), true, command, 0);

    private static ShellEvent Finish(double at, string command, int id) => new(At(at), false, command, id);

    private static void LogChecks()
    {
        Section("The shell's log");
        var pairs = LaunchLog.Pair([Finish(4, "a.exe", 7), Start(1, "a.exe"), Start(4, "b.exe"), Finish(6, "b.exe", 8)]);
        Eq("two pairs, whatever order they came in", 2, pairs.Count);
        Eq("three seconds", TimeSpan.FromSeconds(3), pairs[0].Took);
        Eq("the process number", 7, pairs[0].ProcessId);

        Eq("a start that never finished is dropped, not joined to the next sign-in's finish", 1,
            LaunchLog.Pair([Start(1, "a.exe"), Start(100, "a.exe"), Finish(101, "a.exe", 1)]).Count);
        Eq("and its time is the short one", TimeSpan.FromSeconds(1),
            LaunchLog.Pair([Start(1, "a.exe"), Start(100, "a.exe"), Finish(101, "a.exe", 1)])[0].Took);
        Eq("a finish with no start is dropped", 0, LaunchLog.Pair([Finish(1, "a.exe", 1)]).Count);
        Eq("a finish for something else is not a match", 0, LaunchLog.Pair([Start(1, "a.exe"), Finish(2, "b.exe", 1)]).Count);

        Ok("a quoted command", LaunchLog.IsFor("Everything.exe\" -startup", "\"C:\\Program Files\\Everything\\Everything.exe\" -startup"));
        Ok("an unquoted one", LaunchLog.IsFor("StreamDock.exe --RunInBackground", @"C:\Program Files (x86)\StreamDock\StreamDock.exe --RunInBackground"));
        Ok("a bare one", LaunchLog.IsFor("ctfmon.exe", "ctfmon.exe"));
        Ok("not the end of a longer name", !LaunchLog.IsFor("Flow.exe", @"C:\x\NotFlow.exe"));
        Ok("not other arguments", !LaunchLog.IsFor("a.exe -x", @"C:\a.exe -y"));
        Ok("an empty line matches nothing", !LaunchLog.IsFor("", @"C:\a.exe"));

        var one = Entry("one", null, @"C:\one\app.exe");
        var two = Entry("two", null, @"C:\two\app.exe");
        List<LaunchRecord> records = [new(At(1), At(2), "app.exe", 5)];
        Eq("one entry it could be", 1, LaunchLog.For(one, [one], records).Count);
        Eq("two it could be, so neither is told", 0, LaunchLog.For(one, [one, two], records).Count);
        Eq("a Startup folder entry is not in that queue, so it does not make it unclear", 1,
            LaunchLog.For(one, [one, two with { Source = StartupSource.UserFolder }], records).Count);
    }

    // ---- whose process -----------------------------------------------------

    private static ProcessRow Process(int id, int parent, string? path, double started = 10, int session = 1, string? name = null) =>
        new(id, parent, session, name ?? CommandLine.FileName(path ?? ""), path, At(started), TimeSpan.FromSeconds(2), 100, 1000, 10);

    private static void CostChecks()
    {
        Section("Which processes belong to an entry");
        const string App = @"C:\Apps\Tool\tool.exe";
        var entry = Entry("tool", new ParsedCommand(App, "", App, FilePresence.Present, false));

        RunningCost? Of(StartupEntry e, params ProcessRow[] rows) => StartupCost.Of(e, rows, 1, null);

        Eq("nothing running", null, Of(entry));
        Eq("its own file", 1, Of(entry, Process(1, 0, App))?.Processes);
        Eq("another session's copy is not mine", null, Of(entry, Process(1, 0, App, session: 0)));

        var family = Of(entry, Process(1, 0, App), Process(2, 1, @"C:\Apps\Tool\helper.exe", 11), Process(3, 2, @"C:\Apps\Tool\x\deep.exe", 12));
        Eq("children and grandchildren from its folder", 3, family?.Processes);
        Eq("added up", TimeSpan.FromSeconds(6), family?.Processor);
        Eq("memory too", 3000L, family?.PrivateBytes);
        Eq("the first of them", At(10), family?.StartedUtc);

        var launcher = Of(entry, Process(1, 0, App), Process(2, 1, @"C:\Program Files\Browser\browser.exe", 11));
        Eq("a launcher is not charged for what it launched", 1, launcher?.Processes);
        Eq("but it is named", "browser.exe", launcher?.AlsoStarted.Single());

        Eq("a web view is the program's own work", 2,
            Of(entry, Process(1, 0, App), Process(2, 1, @"C:\Program Files (x86)\Microsoft\EdgeWebView\msedgewebview2.exe", 11))?.Processes);
        Eq("a child older than its parent belongs to an earlier owner of the number", 1,
            Of(entry, Process(1, 0, App), Process(2, 1, @"C:\Apps\Tool\helper.exe", 3))?.Processes);
        Eq("a folder that only begins the same is another program", 1,
            Of(entry, Process(1, 0, App), Process(2, 1, @"C:\Apps\Toolbox\b.exe", 11))?.Processes);

        const string Stub = @"C:\Users\me\AppData\Local\WisprFlow\Wispr Flow.exe";
        const string Real = @"C:\Users\me\AppData\Local\WisprFlow\app-1.6\Wispr Flow.exe";
        var wispr = Entry("w", new ParsedCommand(Stub, "", Stub, FilePresence.Present, false), $"\"{Stub}\"");
        Eq("a starter that has left, and the real program below it", 1, Of(wispr, Process(9, 77, Real))?.Processes);
        Eq("another program below it is not the program", null, Of(wispr, Process(9, 77, @"C:\Users\me\AppData\Local\WisprFlow\app-1.6\Update.exe")));

        // Both of these happened on the laptop this was written on.
        var launch = new LaunchRecord(At(40), At(49.5), "Wispr Flow.exe\"", 14904);
        Eq("a reused number is not evidence", null,
            StartupCost.Of(wispr, [Process(14904, 1, @"C:\Program Files\Google\Chrome\Application\chrome.exe", 49.6)], 1, launch));
        Eq("the right name and time is, even with no path to read", 1,
            StartupCost.Of(wispr, [Process(14904, 1, null, 41, name: "Wispr Flow.exe")], 1, launch)?.Processes);
        Eq("the right name a day later is not", null,
            StartupCost.Of(wispr, [Process(14904, 1, null, 90000, name: "Wispr Flow.exe")], 1, launch));

        const string Rundll = @"C:\WINDOWS\system32\rundll32.exe";
        var hosted = Entry("h", new ParsedCommand(Rundll, "x.dll,Go", @"C:\x.dll", FilePresence.Present, true));
        Eq("any rundll32 is not this rundll32", null, Of(hosted, Process(1, 0, Rundll)));

        var systray = Entry("s", new ParsedCommand(@"C:\Windows\System32\tray.exe", "", @"C:\Windows\System32\tray.exe", FilePresence.Present, false));
        Eq("being in System32 is not being family", 1,
            Of(systray, Process(1, 0, @"C:\Windows\System32\tray.exe"), Process(2, 1, @"C:\Windows\System32\cmd.exe", 11))?.Processes);
        Ok("a drive's root is shared", StartupCost.IsShared("C:"));
        Ok("so is a folder in it", StartupCost.IsShared(@"C:\Program Files"));
        Ok("a program's own folder is not", !StartupCost.IsShared(@"C:\Program Files\Tool"));
        Ok("nor is one driver's", !StartupCost.IsShared(@"C:\Windows\System32\DriverStore\FileRepository\rt.inf_1"));

        var package = entry with { Parsed = null, PackageFolders = [@"C:\Program Files\WindowsApps\A_1"] };
        Eq("anything in an app's own folder is the app", 2, Of(package,
            Process(1, 0, @"C:\Program Files\WindowsApps\A_1\a.exe"), Process(2, 0, @"C:\Program Files\WindowsApps\A_1\bin\b.exe"),
            Process(3, 0, @"C:\Program Files\WindowsApps\A_12\c.exe"))?.Processes);
    }

    private static void AssembleChecks()
    {
        Section("Putting it together");
        const string App = @"C:\Apps\Tool\tool.exe";
        var parsed = new ParsedCommand(App, "", App, FilePresence.Present, false);
        var run = Entry("run", parsed, App);
        var link = Entry("tool.lnk", parsed, App) with { Source = StartupSource.UserFolder };
        List<LaunchRecord> log =
        [
            new(At(-90000), At(-89990), "tool.exe", 3), new(At(-50000), At(-49998), "tool.exe", 4),
            new(At(30), At(35), "tool.exe", 5), new(At(35), At(36), "gone.exe", 6),
        ];

        StartupReport Report(DateTime? signedIn, IReadOnlyList<LaunchRecord>? records) =>
            StartupScan.Assemble([run, link], [], 1, signedIn, records, [], At(1000), TimeSpan.Zero);

        var report = Report(SignIn, log);
        Eq("this sign-in's time", TimeSpan.FromSeconds(5), report.Entries[0].Launch?.Took);
        Eq("the earlier ones are history", 2, report.Entries[0].Earlier.Count);
        Eq("the queue keeps what is no longer registered", 2, report.Queue.Count);
        Eq("the Startup folder has no time of its own", null, report.Entries[1].Launch);
        Eq("registered twice", "tool.lnk", report.Entries[0].AlsoAt?.Key);
        Eq("both ways round", "run", report.Entries[1].AlsoAt?.Key);

        var blind = Report(null, log);
        Eq("no sign-in time, so nothing is claimed to be from it", null, blind.Entries[0].Launch);
        Ok("no log is not an empty log", !Report(SignIn, null).LogWasRead && Report(SignIn, []).LogWasRead);
    }

    // ---- warnings and rules ------------------------------------------------

    private static void CautionChecks()
    {
        Section("What gets a warning");
        Eq("Windows Security", Caution.Security, StartupCaution.Of("Windows Security notification icon", "Microsoft Corporation", "SecurityHealth", ""));
        Eq("an antivirus", Caution.Security, StartupCaution.Of("Agent", "Malwarebytes", "x", ""));
        Eq("a VPN", Caution.Security, StartupCaution.Of("Some VPN", "Maker", "x", ""));
        Eq("the sound card's helper", Caution.DeviceHelper, StartupCaution.Of("Realtek HD Audio", "Realtek Semiconductor", "x", ""));
        Eq("anything from the driver store", Caution.DeviceHelper,
            StartupCaution.Of("x", null, "x", @"C:\Windows\System32\DriverStore\FileRepository\a\b.exe"));
        Eq("HP", Caution.DeviceHelper, StartupCaution.Of("Launcher", "HP Inc.", "x", ""));
        Eq("a browser", Caution.None, StartupCaution.Of("Google Chrome", "Google LLC", "GoogleChromeAutoLaunch", ""));
        Eq("no publisher", Caution.None, StartupCaution.Of("Tool", null, "Tool", @"C:\Tool\t.exe"));
        Ok("Intel is not in Intelligent", !StartupCaution.HasWord("Intelligent Systems", "intel"));
        Ok("HP is not in PHP", !StartupCaution.HasWord("PHP Group", "hp"));
        Ok("found later when the first is part of a word", StartupCaution.HasWord("PHP by HP Inc.", "hp"));

        foreach (var caution in new[] { Caution.Security, Caution.DeviceHelper })
            Ok($"{caution} has words", StartupWording.Warning(Entry("a", null) with { Caution = caution }) is { Length: > 40 });
        Eq("nothing to warn about", null, StartupWording.Warning(Entry("a", null)));
    }

    private static void SwitchRules()
    {
        Section("What may be switched");
        foreach (var source in Enum.GetValues<StartupSource>())
        {
            var entry = Entry("a", null) with { Source = source };
            var may = source is StartupSource.UserRun or StartupSource.UserFolder;
            Eq($"{source}: switch", may, entry.CanChange);
            Eq($"{source}: a reason when there is none", may, StartupWording.WhyNoSwitch(entry) is null);
            Ok($"{source}: where it is", StartupWording.Where(entry).Length > 5);
            Eq($"{source}: a page of Windows' own", entry.RunsOnce || source is StartupSource.UserPolicyRun or StartupSource.MachinePolicyRun,
                entry.Page is null);
            if (may) continue;

            // Refused before anything is opened, so this cannot write.
            Ok($"{source}: refused", !StartupSwitch.Set(entry, on: false).Worked);
        }

        Ok("a Run entry's record is under Run", StartupSwitch.RecordKey(StartupSource.UserRun)!.EndsWith(@"\StartupApproved\Run", StringComparison.Ordinal));
        Ok("a shortcut's is under StartupFolder", StartupSwitch.RecordKey(StartupSource.UserFolder)!.EndsWith(@"\StartupApproved\StartupFolder", StringComparison.Ordinal));
        Eq("a task has none", null, StartupSwitch.RecordKey(StartupSource.ScheduledTask));
    }

    // ---- words and order ---------------------------------------------------

    private static void WordingChecks()
    {
        Section("Words and numbers");
        foreach (var (seconds, said) in new[]
                 {
                     (0.34, "0.3 s"), (9.57, "9.6 s"), (9.96, "10 s"), (14.7, "15 s"), (59.97, "1 min"), (109, "1 min 49 s"),
                     (3599.7, "1 h"), (7500, "2 h 5 min"), (-3, "0.0 s"),
                 })
            Eq($"{seconds} seconds", said, StartupWording.Duration(TimeSpan.FromSeconds(seconds)));

        Eq("small", "under 1 MB", StartupWording.Bytes(1000));
        Eq("middling", "112 MB", StartupWording.Bytes(112L << 20));
        Eq("large", "1.5 GB", StartupWording.Bytes(3L << 29));

        var entry = Entry("Tool", Parse(@"C:\t\t.exe", @"C:\t\t.exe"));
        var cost = new RunningCost(1, At(20), TimeSpan.FromSeconds(100), 5, 5, 5, ["browser.exe", "cmd.exe"]);
        MeasuredEntry Measured(StartupEntry e, RunningCost? c) => new(e, c, null, [], null);

        var words = StartupWording.Running(Measured(entry, cost), At(1020), SignIn);
        Ok("says it is not only the start", words.Contains("not just the start", StringComparison.Ordinal));
        Ok("says over how long", words.Contains("over 16 min 40 s", StringComparison.Ordinal));
        Ok("a share of a core", words.Contains("10% of one processor core", StringComparison.Ordinal));
        Ok("names what was left out", words.Contains("browser.exe and cmd.exe, not counted", StringComparison.Ordinal));
        Ok("started long after sign-in is said", StartupWording.Running(Measured(entry, cost with { StartedUtc = At(9000) }), At(9500), SignIn)
            .Contains("none of this is from signing in", StringComparison.Ordinal));
        Ok("off but running is said", StartupWording.Running(Measured(entry with { IsOn = false }, cost), At(1020), SignIn)
            .Contains("something else started it", StringComparison.Ordinal));
        Ok("not running gives no figure", !StartupWording.Running(Measured(entry, null), At(1), SignIn).Any(char.IsDigit));

        var gone = Entry("Old", Parse("\"C:\\Gone\\old.exe\""));
        Ok("a leftover names the file", StartupWording.Leftover(gone).Contains(@"C:\Gone\old.exe", StringComparison.Ordinal));
        Ok("and says Windows still tries", StartupWording.Leftover(gone).Contains("still tries", StringComparison.Ordinal));
        Ok("unless it is off", !StartupWording.Leftover(gone with { IsOn = false }).Contains("still tries", StringComparison.Ordinal));

        Ok("no time, because it is that kind", StartupWording.WhyNoLaunch(entry with { Source = StartupSource.UserFolder }, true).Contains("does not record", StringComparison.Ordinal));
        Ok("no time, because the log was closed", StartupWording.WhyNoLaunch(entry, false).Contains("could not be read", StringComparison.Ordinal));
        Ok("no time, because it is new", StartupWording.WhyNoLaunch(entry, true).Contains("no record", StringComparison.Ordinal));

        Eq("a long list is cut", "a, b, c, d and 2 more", StartupWording.List(["a", "b", "c", "d", "e", "f"]));
        Eq("two", "a and b", StartupWording.List(["a", "b"]));
    }

    private static void SortChecks()
    {
        Section("Order");
        MeasuredEntry M(string name, double? took, double? processor) => new(
            Entry(name, null),
            processor is { } p ? new RunningCost(1, At(1), TimeSpan.FromSeconds(p), 0, 0, 0, []) : null,
            took is { } t ? new LaunchRecord(At(1), At(1 + t), "x", 1) : null, [], null);

        string Order(StartupOrder by) => string.Join(' ', StartupView.Sorted(
            [M("d", null, null), M("c", null, 50), M("b", 0, 1), M("a", 9, 5)], by).Select(e => e.Entry.Name));

        Eq("time to start, then processor time, then not measured", "a b c d", Order(StartupOrder.TimeToStart));
        Eq("processor time, with not measured below nothing", "c a b d", Order(StartupOrder.ProcessorTime));
        Eq("name", "a b c d", Order(StartupOrder.Name));
    }

    // ---- helpers -------------------------------------------------------------

    private static StartupEntry Entry(string key, ParsedCommand? parsed, string command = "") => new()
    {
        Source = StartupSource.UserRun,
        Key = key,
        Name = key,
        Parsed = parsed,
        Command = command,
    };

    private static void Section(string name) => Console.WriteLine($"\n{name}");

    private static void Ok(string what, bool good) => Eq(what, true, good);

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            return;
        }

        _failed++;
        Console.WriteLine($"  FAILED  {what}\n          expected {expected}\n          got      {actual}");
    }
}
