// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Islet.Core.Backup.Tests;

/// <summary>That a report says what is useful and cannot say what is private.</summary>
internal static partial class DiagnosticsChecks
{
    private static readonly string[] Ids = ["snap", "text-replace", "dynamic-island"];

    /// <summary>
    /// Things that must not come out, in the shapes they really turn up in. Each is put
    /// in every place a log line has room for something.
    /// </summary>
    private static readonly string[] Private =
    [
        @"C:\Users\priya.k\AppData\Roaming\Islet\settings.json",
        @"\\PRIYA-LAPTOP\share\Salary 2026.xlsx",
        "file:///C:/Users/priya.k/notes.txt",
        "%USERPROFILE%\\x",
        "PRIYA-LAPTOP",
        "priya.k@example.com",
        "+91 98765 43210",
        "4111 1111 1111 1111",
        "HDFC NetBanking - Google Chrome",
        "घर का पता: 12, गांधी मार्ग",
        @"\\?\DISPLAY#GSM5B09#5&1d2b3c4&0&UID4353#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
        "{0.0.0.00000000}.{8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c}",
        "a4c1387f00e2",
        "Priya's WH-1000XM5",
        "192.168.1.20",
        "S-1-5-21-3623811015-3361044348-30300820-1013",
        "hunter2",

        // Dressed as the things a report is willing to repeat.
        "PriyaSecretException",
        "at Priya.Bank.Password()",
        "Islet.Priya.Password",
        "0xDEADBEEF",
        "failed to start: Priya",
        "Could not open",
        "2026-12-24 09:00:00.000  snap failed to start: Priya",
        "(ImSecretException)",
        "Exception (123456789)",
    ];

    internal static void Run()
    {
        WhatItSays();
        NothingPrivate();
        WhatIsNotAnError();
        TheWordingIsOurs();
        ThisComputer();
    }

    private static string At(string message, int minute = 0) => $"2026-12-24 09:{minute:00}:00.000  {message}";

    private static void WhatItSays()
    {
        Checks.Section("What a report says");

        Exception thrown;
        try { SettingsBackup.Save(null!, "x"); throw new InvalidOperationException("unreachable"); }
        catch (ArgumentNullException ex) { thrown = ex; }

        var log = new List<string>
        {
            At("Islet started on Windows 11"),
            At("Could not save settings: Access to the path 'C:\\Users\\priya\\x' is denied.", 1),
            At("Could not save settings: Access to the path 'C:\\Users\\priya\\y' is denied.", 2),
            At("audio: could not make {0.0.0} the default for console: 0x80070005", 3),
            At("clipboard: could not record a copy: System.ComponentModel.Win32Exception (5): Access is denied.", 4),
        };
        log.AddRange(At($"snap failed to start: {thrown}", 5).Split('\n').Select(static l => l.TrimEnd('\r')));
        log.Add(At("display: settings unreadable (JsonException), using defaults", 6));

        var facts = new DiagnosticFacts
        {
            Islet = new Version(0, 2, 0, 0),
            Windows = new Version(10, 0, 26100, 0),
            WindowsRevision = 2605,
            Architecture = Architecture.X64,
            Runtime = new Version(10, 0, 1),
            Displays = [new DisplayFact(1920, 1080, 125, true), new DisplayFact(2560, 1440, 100, false)],
            Modules =
            [
                new ModuleFact("palette", ModuleState.Running), new ModuleFact("snap", ModuleState.Failed),
                new ModuleFact("camera", ModuleState.Stopped), new ModuleFact("watch", ModuleState.Unavailable),
                new ModuleFact("mixer", ModuleState.Running),
            ],
            Errors = Diagnostics.ErrorsIn(log, Ids),
        };

        Checks.Eq("the whole report", """
            Islet 0.2.0
            Windows 10.0.26100.2605, X64, .NET 10.0.1

            Displays:
              1920 x 1080 at 125% (main)
              2560 x 1440 at 100%

            On: palette, mixer
            Failed to start: snap
            Not available here: watch
            Off: camera

            Recent errors, newest first:
              2026-12-24 09:06  display: settings unreadable: JsonException
              2026-12-24 09:05  snap failed to start: ArgumentNullException
                  at System.ArgumentNullException.Throw
                  at System.ArgumentNullException.ThrowIfNull
                  at Islet.Core.SettingsBackup.Save
                  at Islet.Core.Backup.Tests.DiagnosticsChecks.WhatItSays
              2026-12-24 09:04  clipboard: could not record a copy: Win32Exception (5)
              2026-12-24 09:03  audio: could not make 0x80070005
              2026-12-24 09:02 (2 times)  Could not save settings
            """.ReplaceLineEndings("\n"), Diagnostics.Compose(facts).ReplaceLineEndings("\n"));

        Checks.Eq("the longest wording wins", "Could not open the fan report",
            Diagnostics.Recognise("Could not open the fan report: x", [], Ids));
        Checks.Check("a report stays short", Diagnostics.ErrorsIn(
            [.. Diagnostics.Openings.Select(static o => At(o + ": x"))], Ids).Count == 8);
        Checks.Eq("a method that takes a nested type is found", "Islet.Core.Backup.Tests.DiagnosticsChecks+Inner.Method",
            Diagnostics.MethodIn("   at Islet.Core.Backup.Tests.DiagnosticsChecks.Inner.Method(String secret) in C:\\Users\\priya\\a.cs:line 3"));
        Checks.Eq("so is a constructor", "Islet.Core.Backup.Tests.DiagnosticsChecks+Inner..ctor",
            Diagnostics.MethodIn("   at Islet.Core.Backup.Tests.DiagnosticsChecks.Inner..ctor()"));
    }

    private sealed class Inner
    {
        internal static void Method() { }
    }

    /// <summary>
    /// The proof, by exhaustion rather than by argument. Every wording Islet uses, with
    /// every private thing in every gap; and whatever comes out must be made entirely
    /// of words that were in Islet to begin with.
    /// </summary>
    private static void NothingPrivate()
    {
        Checks.Section("Nothing private gets out");

        var starts = Diagnostics.Openings.Concat(Ids.Select(static i => i + " failed to start"))
            .Concat(Ids.Select(static i => i + " threw while stopping"))
            .Concat(["Unheard of", "layouts: could not", "", "SomethingNew failed"]).ToList();

        var tried = 0;
        var leaks = new List<string>();

        foreach (var start in starts)
        {
            foreach (var secret in Private)
            {
                string[][] shapes =
                [
                    [$"{start}: {secret}"],
                    [$"{start} '{secret}': Access is denied."],
                    [$"{start} {secret}"],
                    [$"{start}{secret}"],
                    [$"{secret} {start}"],
                    [secret],
                    [$"{start}: System.IO.IOException: {secret}", $" ---> System.Exception: {secret}", "   " + secret, "   at " + secret,
                        $"   at Islet.Core.Log.Write(String {secret}) in {secret}:line 4", $"   at Islet.Core.Log.{secret}()", $"   at {secret}.Write()", secret],
                    [$"{start} ({secret})"],
                    [$"{start}: 0x80070005 {secret}"],
                    [$"{start}: IOException ({secret}): {secret}"],
                ];

                foreach (var shape in shapes)
                {
                    tried++;
                    if (Diagnostics.Recognise(shape[0], shape[1..], Ids) is not { } said) continue;
                    if (!MadeOnlyOfOurWords(said)) leaks.Add($"[{string.Join(" / ", shape)}] -> [{said}]");
                }
            }
        }

        Checks.Check($"{tried} awkward messages say nothing that was not Islet's already", leaks.Count == 0,
            $"{leaks.Count}, first: {leaks.FirstOrDefault()}");
        Checks.Check("and there were enough of them", tried > 50_000, $"{tried}");

        // The same through the front door, where lines are put back together.
        var lines = Private.SelectMany(s => new[] { At($"Could not open '{s}': {s}"), s, "   at " + s, At(s) }).ToList();
        var report = Diagnostics.Compose(new DiagnosticFacts
        {
            Islet = new Version(1, 0, 0), Windows = new Version(10, 0, 1), Architecture = Architecture.Arm64, Runtime = new Version(10, 0, 0),
            Modules = [new ModuleFact("Priya's module", ModuleState.Failed), new ModuleFact("snap", ModuleState.Running)],
            Errors = Diagnostics.ErrorsIn(lines, Ids),
        });

        foreach (var word in new[] { "priya", "PRIYA", "Priya", "hunter2", "HDFC", "98765", "4111", "DEADBEEF", "गांधी", "Users", "5B09", "8c7ed206", "Secret" })
            Checks.Check($"a whole report does not contain {word}", !report.Contains(word, StringComparison.Ordinal), report);
        Checks.Check("but does say what went wrong", report.Contains("Could not open", StringComparison.Ordinal));

        // The check itself has to be able to fail.
        Checks.Check("the test notices a leak when there is one",
            !MadeOnlyOfOurWords("Could not open priya") && !MadeOnlyOfOurWords("Could not save settings: PriyaSecretException"));
    }

    /// <summary>
    /// Takes away the wording, the exception names, codes of the allowed shapes and
    /// methods that exist, and asks whether anything is left.
    /// </summary>
    private static bool MadeOnlyOfOurWords(string said)
    {
        var lines = said.ReplaceLineEndings("\n").Split('\n');

        foreach (var frame in lines[1..])
        {
            if (!frame.StartsWith("      at ", StringComparison.Ordinal)) return false;
            var name = frame["      at ".Length..];
            if (name is not ("Islet.Core.Log.Write")) return false;
        }

        var first = lines[0];
        var starts = Diagnostics.Openings.Append("Something else went wrong")
            .Concat(Ids.SelectMany(static i => new[] { i + " failed to start", i + " threw while stopping" }));
        var opening = starts.Where(s => first.StartsWith(s, StringComparison.Ordinal)).OrderByDescending(static s => s.Length).FirstOrDefault();
        if (opening is null) return false;

        var rest = first[opening.Length..];
        if (rest.Length == 0 || FailureCode().IsMatch(rest)) return true;
        if (!rest.StartsWith(": ", StringComparison.Ordinal)) return false;

        return rest[2..].Split(", ").All(static k =>
            Diagnostics.ExceptionNames.Contains(SmallNumber().Replace(k, "")));
    }

    private static void WhatIsNotAnError()
    {
        Checks.Section("What is not an error");

        foreach (var line in new[]
                 {
                     "Islet started on Windows 11", "snap started in   12 ms", "[    12 ms] register modules", "snap stopped",
                     "Could not closet.docx", "snapshot failed to start: x", "", "watch: attached to \"Payroll - Excel\"",
                 })
        {
            Checks.Eq($"[{line}]", null, Diagnostics.Recognise(line, [], Ids));
        }

        Checks.Check("lines with no time on them are not read as entries",
            Diagnostics.ErrorsIn(["Could not open x", "9999-99-99 99:99:99.999  Could not open x"], Ids).Count == 0);
    }

    /// <summary>
    /// A wording that is no longer in the source is harmless, so a few are allowed: a
    /// module must be able to reword a message without breaking somebody else's checks.
    /// </summary>
    private static void TheWordingIsOurs()
    {
        Checks.Section("The wording is really Islet's");

        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Islet.slnx"))) folder = folder.Parent;
        if (folder is null) { Checks.Check("the source is here to be read", false); return; }

        var source = string.Concat(Directory.EnumerateFiles(Path.Combine(folder.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(static f => !f.EndsWith("Diagnostics.cs", StringComparison.Ordinal) && !f.Contains("\\obj\\", StringComparison.Ordinal))
            .Select(File.ReadAllText));

        var gone = Diagnostics.Openings.Where(o => !source.Contains("\"" + o, StringComparison.Ordinal)).ToList();
        Checks.Check("nearly all of it is still in use", gone.Count <= Diagnostics.Openings.Length / 10, string.Join(" | ", gone));
        Console.WriteLine($"  {Diagnostics.Openings.Length} wordings, {gone.Count} no longer in the source{(gone.Count > 0 ? ": " + string.Join(" | ", gone) : "")}");

        Checks.Check("none of it could hold anything of the user's",
            Diagnostics.Openings.All(static o => !o.Contains('{', StringComparison.Ordinal) && !o.Contains('\\', StringComparison.Ordinal)));
    }

    /// <summary>The real thing, on whichever computer this is, looking for that computer.</summary>
    private static void ThisComputer()
    {
        Checks.Section("On this computer");

        // Log.Directory is a throwaway folder here; see ThrowawayDataFolder.
        Log.Write($"Could not open '{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}': {Environment.UserName} on {Environment.MachineName}");

        var host = new ModuleHost();
        var broken = new Broken();
        host.Register(broken);
        host.Start(broken);

        var report = Diagnostics.Compose(Diagnostics.Collect(host));

        Checks.Check("it says something", report.StartsWith("Islet ", StringComparison.Ordinal)
            && report.Contains("Failed to start: broken-one", StringComparison.Ordinal)
            && report.Contains("broken-one failed to start: UnauthorizedAccessException", StringComparison.Ordinal), report);

        // Method names are ours and may hold any word, so only the rest is searched.
        var rest = string.Join('\n', report.ReplaceLineEndings("\n").Split('\n').Where(static l => !l.StartsWith("      at ", StringComparison.Ordinal)));
        foreach (var (what, value) in new[]
                 {
                     ("the user name", Environment.UserName), ("the machine name", Environment.MachineName),
                     ("the domain", Environment.UserDomainName),
                 })
        {
            Checks.Check($"it does not contain {what}",
                !Regex.IsMatch(rest, @"(?<![A-Za-z0-9])" + Regex.Escape(value) + @"(?![A-Za-z0-9])", RegexOptions.IgnoreCase));
        }

        Checks.Check("it contains no path", !report.Contains('\\', StringComparison.Ordinal) && !report.Contains(":/", StringComparison.Ordinal));
        foreach (var screen in Screens.All())
            Checks.Check("nor a monitor's identifier or name", !report.Contains(screen.Id, StringComparison.OrdinalIgnoreCase)
                && !report.Contains(screen.DeviceName, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class Broken : IModule
    {
        public string Id => "broken-one";
        public string Name => "Broken";
        public string Description => "Fails.";
        public bool EnabledByDefault => false;
        public void Start() => throw new UnauthorizedAccessException($"{Environment.UserName} may not open C:\\Users\\{Environment.UserName}");
        public void Stop() { }
    }

    [GeneratedRegex(@"^ 0x(8000|8001|8002|8004|8007|8013|8024|8889|887A|8898|C000)[0-9A-F]{4}\z")]
    private static partial Regex FailureCode();

    [GeneratedRegex(@" \((0x[0-9A-Fa-f]{8}|\d{1,5})\)\z")]
    private static partial Regex SmallNumber();
}
