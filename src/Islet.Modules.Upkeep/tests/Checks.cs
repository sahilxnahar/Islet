// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;

namespace Islet.Modules.Upkeep.Tests;

/// <summary>
/// Headless checks for the Upkeep module.
///
/// Same shape as tests\Checks.cs in Islet.Core and Islet.Modules.Display: a console
/// program, no framework, no packages. Nothing here deletes anything outside a
/// throwaway folder under %TEMP%, opens a window, or runs winget. Safe while Islet
/// is live.
///
/// Most of it points at one class. The allowlist is the only piece of Islet where a
/// mistake destroys somebody's work, and the mistakes it guards against are the kind
/// that look fine in a diff: a root built from an environment variable that was
/// empty, a path with a .. in it that resolves somewhere else, a junction that was a
/// plain folder when the catalogue was built. Every refusal below is a path a
/// plausible bug would have offered up.
///
/// A check that cannot set its trap up reports SKIP rather than passing, so a run on
/// a machine that would not let it make a junction says so instead of looking green.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;
    private static int _skipped;

    /// <summary>
    /// True when the run was asked to prove the things that cannot be proved
    /// without touching the machine: that a leftover really goes to the Recycle
    /// Bin, that a registry key really exports and then goes, and that the one
    /// hole in the never-touched set really is the shape it claims to be.
    ///
    /// Off by default, because <c>run-checks.ps1</c> promises a run that changes
    /// nothing outside a throwaway folder under %TEMP%, and a check that quietly
    /// broke that promise would be the wrong kind of thorough. Turn it on with
    /// <c>--live</c>; what each one does to the machine is written on it.
    /// </summary>
    private static bool _live;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        _live = args is not null && Array.IndexOf(args, "--live") >= 0;

        RefusalChecks();
        DotDotChecks();
        ShallownessChecks();
        WithinChecks();
        JunctionChecks();
        AllowedChecks();
        WingetParsingChecks();

        // The uninstaller.
        NameMatchingChecks();
        LeftoverGateChecks();
        LeftoverMatchingChecks();
        RegistryGateChecks();
        UninstallCommandChecks();
        ScheduledTaskParsingChecks();
        WingetListParsingChecks();
        GetAppsChecks.Run(Check);

        // The disk survey.
        BuildOutputChecks();
        BuildOutputWalkChecks();
        SizeArithmeticChecks();
        SpaceRowChecks();
        SpaceCatalogChecks();
        OrphanChecks();
        OrphanGateChecks();

        // Messaging downloads.
        MessagingAdmissionChecks();
        MessagingRuleChecks();
        MessagingBucketChecks();
        MessagingRefusalChecks();
        MessagingScanChecks();
        MessagingSweepChecks();
        LiveChecks();

        Console.WriteLine();
        if (_skipped > 0) Console.WriteLine($"  {_skipped} skipped.");

        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_failed} of {_passed + _failed} checks FAILED.");
        return 1;
    }

    /// <summary>
    /// The places the module must never accept, whatever asks for them.
    ///
    /// These are written as the catalogue would have to be wrong to produce them,
    /// not as abstract bad input: a cleaner that walked the user's profile, one that
    /// decided System32 held junk, one whose root came out as a drive letter.
    /// </summary>
    private static void RefusalChecks()
    {
        Console.WriteLine("Paths that must never be a root");

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        foreach (var (what, path) in new (string, string?)[]
        {
            ("null", null),
            ("empty", ""),
            ("whitespace", "   "),
            ("a drive root", @"C:\"),
            ("a drive root with no separator", "C:"),
            ("a UNC share root", @"\\server\share"),
            ("a relative path", @"Temp\Islet"),
            ("a bare folder name", "Temp"),
            ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.Desktop)),
            ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            ("System32", Environment.GetFolderPath(Environment.SpecialFolder.System)),
            ("Program Files", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
            ("the Startup folder", Environment.GetFolderPath(Environment.SpecialFolder.Startup)),
            ("the user profile itself", profile),
            ("Downloads", Combine(profile, "Downloads")),
            ("a folder inside Documents", Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "cache")),
            ("a folder inside Downloads", Combine(profile, "Downloads", "temp")),
            ("the Windows folder", windows),
            ("C:\\Users", Combine(Path.GetPathRoot(profile), "Users")),
        })
        {
            Check($"refuses {what}", !Allowlist.IsSafeRoot(path));
        }

        // The one that is easy to get backwards: the module DOES clean inside
        // C:\Windows\Temp, so Windows must be refused as a root while something
        // beneath it is accepted.
        if (windows is { Length: > 0 })
        {
            Check("accepts C:\\Windows\\Temp even though C:\\Windows is refused",
                Allowlist.IsSafeRoot(Path.Combine(windows, "Temp")));
        }
        else
        {
            Skip("accepts C:\\Windows\\Temp");
        }
    }

    /// <summary>
    /// A .. segment anywhere is refused before anything is resolved.
    ///
    /// Resolving first and checking after would be the natural way to write this and
    /// is the wrong way round: Path.GetFullPath happily turns a path that climbs out
    /// of a cache folder into one that does not look like it ever did.
    /// </summary>
    private static void DotDotChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Paths that climb");

        Check("a climb out of a cache is refused as a root",
            !Allowlist.IsSafeRoot(@"C:\Users\someone\AppData\Local\cache\..\..\..\Documents"));

        Check("HasDotDotSegment sees a climb in the middle",
            Allowlist.HasDotDotSegment(@"C:\a\b\..\c"));
        Check("HasDotDotSegment sees a climb at the end",
            Allowlist.HasDotDotSegment(@"C:\a\b\.."));
        Check("HasDotDotSegment sees a climb with forward slashes",
            Allowlist.HasDotDotSegment("C:/a/../b"));

        // The near misses. A file called "..foo" or a folder called "..." is not a
        // climb, and refusing them would be a bug of its own.
        Check("a name beginning with two dots is not a climb",
            !Allowlist.HasDotDotSegment(@"C:\a\..foo\b"));
        Check("three dots is not a climb", !Allowlist.HasDotDotSegment(@"C:\a\...\b"));
        Check("a single dot is not a climb", !Allowlist.HasDotDotSegment(@"C:\a\.\b"));
        Check("no climb in a plain path", !Allowlist.HasDotDotSegment(@"C:\a\b\c"));

        Check("Resolve refuses a relative path", Allowlist.Resolve(@"a\b") is null);
        Check("Resolve refuses an empty path", Allowlist.Resolve("") is null);
    }

    /// <summary>
    /// The depth floor: three segments counting the drive, so two below the root.
    ///
    /// It reads as if it could be stricter, and it cannot: C:\Windows\Temp is a real
    /// root and sits exactly on it. Pinned here so that raising the floor fails a
    /// check rather than quietly dropping a cache the module is supposed to clean.
    /// </summary>
    private static void ShallownessChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Depth");

        Check("one below the root is too shallow", !Allowlist.IsSafeRoot(@"C:\Temp"));
        Check("two below the root is the floor", Allowlist.IsSafeRoot(@"C:\Temp\Islet"));
        Check("three below the root is fine", Allowlist.IsSafeRoot(@"C:\Temp\Islet\cache"));
        Check("a trailing separator does not change the count",
            Allowlist.IsSafeRoot(@"C:\Temp\Islet\"));

        // Why the floor is where it is. If this fails, the floor was raised and the
        // module quietly stopped cleaning a place it is meant to clean.
        Check("C:\\Windows\\Temp sits exactly on the floor",
            Allowlist.IsSafeRoot(@"C:\Windows\Temp"));
    }

    /// <summary>
    /// Containment, including the prefix trap: C:\Temp\Isletish is not inside
    /// C:\Temp\Islet, though a StartsWith on its own says it is.
    /// </summary>
    private static void WithinChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Containment");

        Check("a folder is within itself", Allowlist.IsWithin(@"C:\a\b\c", @"C:\a\b\c"));
        Check("a child is within", Allowlist.IsWithin(@"C:\a\b\c\d", @"C:\a\b\c"));
        Check("a grandchild is within", Allowlist.IsWithin(@"C:\a\b\c\d\e", @"C:\a\b\c"));
        Check("a parent is not within its child", !Allowlist.IsWithin(@"C:\a\b", @"C:\a\b\c"));
        Check("a sibling is not within", !Allowlist.IsWithin(@"C:\a\b\d", @"C:\a\b\c"));

        Check("a name that merely starts the same is not within",
            !Allowlist.IsWithin(@"C:\a\b\cache-other", @"C:\a\b\cache"));
        Check("case does not matter", Allowlist.IsWithin(@"C:\A\B\C\D", @"c:\a\b\c"));
        Check("a trailing separator on the root does not matter",
            Allowlist.IsWithin(@"C:\a\b\c\d", @"C:\a\b\c\"));
        Check("an empty candidate is not within anything", !Allowlist.IsWithin("", @"C:\a"));
        Check("nothing is within an empty root", !Allowlist.IsWithin(@"C:\a", ""));
    }

    /// <summary>
    /// A junction pointing out of an allowed root.
    ///
    /// This is the check worth having and the one that needs a real filesystem: the
    /// catalogue can be right, the allowlist can be right, and a link inside the
    /// folder can still carry a delete somewhere else. Resolve walks links segment by
    /// segment so the answer is about where the path lands, not what it says.
    /// </summary>
    private static void JunctionChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Links");

        var sandbox = Path.Combine(Path.GetTempPath(), "islet-upkeep-checks-" + Guid.NewGuid().ToString("N")[..8]);
        var root = Path.Combine(sandbox, "deep", "cache");
        var outside = Path.Combine(sandbox, "deep", "work");

        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "report.txt"), "not junk");

            var list = Allowlist.Of([root]);
            Check("the sandbox root is accepted", list.Roots.Count == 1);
            Check("a file inside the root is allowed",
                list.IsAllowed(Path.Combine(root, "a.tmp")));
            Check("a file outside the root is refused",
                !list.IsAllowed(Path.Combine(outside, "report.txt")));

            var link = Path.Combine(root, "escape");
            if (!TryMakeLink(link, outside))
            {
                Skip("a link out of the root is refused (could not create the link)");
                Skip("a file through a link out of the root is refused");
                return;
            }

            Check("a link pointing out of the root is refused", !list.IsAllowed(link));
            Check("a file reached through that link is refused",
                !list.IsAllowed(Path.Combine(link, "report.txt")));

            Check("the file the link pointed at is still there",
                File.Exists(Path.Combine(outside, "report.txt")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Skip($"link checks ({ex.GetType().Name})");
        }
        finally
        {
            // The junction has to go first and on its own. A recursive delete walks
            // into the reparse point, fails partway, and leaves the sandbox standing
            // — eleven empty "deep\cache" folders in %TEMP% were how this was found.
            // Directory.Delete on the link itself removes the link, never its target.
            try
            {
                var escape = Path.Combine(root, "escape");
                if (Directory.Exists(escape)) Directory.Delete(escape);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            try { Directory.Delete(sandbox, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The other half: an allowlist must actually allow the things it is for, and an
    /// empty one must refuse everything rather than allow everything.
    /// </summary>
    private static void AllowedChecks()
    {
        Console.WriteLine();
        Console.WriteLine("What the list allows");

        var empty = Allowlist.Of([]);
        Check("an empty allowlist has no roots", empty.Roots.Count == 0);
        Check("an empty allowlist refuses a plausible path",
            !empty.IsAllowed(Path.Combine(Path.GetTempPath(), "a.tmp")));
        Check("an empty allowlist refuses null", !empty.IsAllowed(null));

        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var built = Allowlist.Of([documents, @"C:\", @"relative\path", Path.Combine(Path.GetTempPath(), "islet-ok", "deep", "cache")]);
        Check("unsafe candidates are dropped at construction", built.Roots.Count == 1);
        Check("the surviving root is the safe one",
            built.Roots.Count == 1 && built.Roots[0].Contains("islet-ok", StringComparison.OrdinalIgnoreCase));
        Check("a dropped root does not allow its children",
            !built.IsAllowed(Path.Combine(documents, "anything.txt")));

        Check("the same root twice is kept once",
            Allowlist.Of([@"C:\Temp\Islet\cache", @"C:\Temp\Islet\cache"]).Roots.Count == 1);
        Check("the same root in a different case is kept once",
            Allowlist.Of([@"C:\Temp\Islet\cache", @"c:\temp\islet\CACHE"]).Roots.Count == 1);
    }

    /// <summary>
    /// The winget table parser.
    ///
    /// winget 1.30 has no machine-readable output for `upgrade`, so this reads a
    /// table whose column widths move with the content. The real output on the
    /// machine this was written on ended with "3 upgrades available.", which sliced
    /// into an id of "le." and was read as a fourth package — hence the check that a
    /// trailing sentence is not a row.
    /// </summary>
    private static void WingetParsingChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Reading winget's table");

        Check("null output is no upgrades", WingetTable.Parse(null).Upgrades.Count == 0);
        Check("empty output is no upgrades", WingetTable.Parse("").Upgrades.Count == 0);
        Check("output that is not a table at all is no upgrades",
            WingetTable.Parse("No installed package found matching input criteria.").Upgrades.Count == 0);

        const string table = """
            Name                   Id                         Version      Available    Source
            ------------------------------------------------------------------------------------
            AutoHotkey             AutoHotkey.AutoHotkey      2.0.18       2.0.19       winget
            Microsoft Edge         Microsoft.Edge             131.0.2903   132.0.2957   winget
            Windows Terminal       Microsoft.WindowsTerminal  1.21.3231    1.22.10731   winget
            3 upgrades available.
            """;

        var parsed = WingetTable.Parse(table);
        Eq("three rows are read", 3, parsed.Upgrades.Count);
        Check("the trailing sentence is not read as a package",
            parsed.Upgrades.All(u => !u.Id.Contains("le.", StringComparison.Ordinal)));

        if (parsed.Upgrades.Count == 3)
        {
            Eq("the first id", "AutoHotkey.AutoHotkey", parsed.Upgrades[0].Id);
            Eq("the first installed version", "2.0.18", parsed.Upgrades[0].CurrentVersion);
            Eq("the first available version", "2.0.19", parsed.Upgrades[0].AvailableVersion);
            Eq("a name containing spaces survives", "Windows Terminal", parsed.Upgrades[2].Name);
            Eq("the source", "winget", parsed.Upgrades[2].Source);
        }

        // A long name pushes the columns right. The header is the only thing that
        // says where they are, which is why it is parsed rather than assumed.
        const string wide = """
            Name                                              Id                            Version   Available  Source
            ---------------------------------------------------------------------------------------------------------
            Some Package With A Very Long Display Name Indeed  Vendor.SomePackage            1.0.0     2.0.0      winget
            """;
        var wideParsed = WingetTable.Parse(wide);
        Eq("a wrapping name still yields one row", 1, wideParsed.Upgrades.Count);
        if (wideParsed.Upgrades.Count == 1)
        {
            Eq("its id is not truncated by a fixed offset", "Vendor.SomePackage", wideParsed.Upgrades[0].Id);
        }

        Check("a version-shaped token is recognised", WingetTable.LooksLikeAVersion("1.22.10731"));
        Check("a two-part version is recognised", WingetTable.LooksLikeAVersion("2.0"));
        Check("a sentence is not a version", !WingetTable.LooksLikeAVersion("available."));

        // "Unknown" counts as a version on purpose: winget prints it in the Version
        // column for a package whose installed version it cannot work out, and a row
        // like that is still a row. VersionIsUnknown is what marks it afterwards.
        Check("Unknown counts as a version", WingetTable.LooksLikeAVersion("Unknown"));
        Check("a word with no digits is not a version", !WingetTable.LooksLikeAVersion("available"));

        Check("a dotted id is recognised", WingetTable.LooksLikeAnId("Microsoft.Edge"));

        // Neither predicate rejects "le." on its own — it has a dot, so it is
        // id-shaped, and that is the right answer for a predicate this loose. What
        // rejects the sliced sentence is the pair: the Available column beside it has
        // no digits. Checking them separately would have passed while the parser was
        // still reading a fourth package, which is exactly what happened.
        Check("the sliced sentence is id-shaped on its own", WingetTable.LooksLikeAnId("le."));
        Check("but what sits in its Available column is not a version",
            !WingetTable.LooksLikeAVersion("available."));

        Check("a rule line is a rule", WingetTable.IsRule("--------------------"));
        Check("a name is not a rule", WingetTable.IsRule("AutoHotkey") == false);
    }

    // ------------------------------------------------------------------
    //  The uninstaller
    // ------------------------------------------------------------------

    /// <summary>
    /// Turning a name into something comparable, and knowing when not to compare.
    ///
    /// Every check here is a way this has gone wrong in a shipped tool: a prefix
    /// match that removed the wrong product, a three-letter name that matched a
    /// folder belonging to something else, and the one that matters most — an
    /// application whose name is an ordinary word, where the folder it appears to
    /// own is as likely to be the person's own.
    /// </summary>
    private static void NameMatchingChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Matching an application's name");

        Eq("punctuation and spacing go", "nodejs", AppName.Normalise("Node.js"));
        Eq("three spellings of one name agree", AppName.Normalise("Node JS"), AppName.Normalise("NodeJS"));
        Eq("a trailing year is a version, not a name", "office", AppName.Normalise("Office 2019"));
        Eq("a leading digit stays part of the name", "7zip", AppName.Normalise("7-Zip"));
        Eq("(user) is not part of the name", "autohotkey", AppName.Normalise("AutoHotkey (user)"));
        Eq("x64 is not part of the name", "zephyrine", AppName.Normalise("Zephyrine x64"));
        Eq("company furniture goes from a publisher", "zephyrine", AppName.NormalisePublisher("Zephyrine Software, Inc."));
        Eq("two spellings of one publisher agree",
            AppName.NormalisePublisher("Zephyrine"), AppName.NormalisePublisher("Zephyrine Ltd"));

        // An application whose name is an ordinary word. Nothing is matched by
        // name for these at all; only a path somebody wrote down counts.
        Check("an app called Notes cannot be matched by name", !AppName.CanMatchByName("Notes"));
        Check("an app called Code cannot be matched by name", !AppName.CanMatchByName("Code"));
        Check("an app called Music cannot be matched by name", !AppName.CanMatchByName("Music"));
        Check("the page can say why", AppName.WhyNameCannotMatch("Notes") is { Length: > 0 });

        Check("a three-letter name cannot be matched", !AppName.CanMatchByName("Git"));
        Check("an empty name cannot be matched", !AppName.CanMatchByName(""));
        Check("a name that is only punctuation cannot be matched", !AppName.CanMatchByName("+++"));

        Check("a real name can be matched", AppName.CanMatchByName("Zephyrine Notetaker"));
        Check("a word that merely contains a common one can be matched", AppName.CanMatchByName("Simplenote"));

        // Two applications sharing a prefix. This comparison has to be exact in
        // both directions, and is why there is no StartsWith in the matching code.
        Check("Visual Studio is not Visual Studio Code",
            !AppName.SameName("Visual Studio", "Visual Studio Code"));
        Check("Visual Studio Code is not Visual Studio",
            !AppName.SameName("Visual Studio Code", "Visual Studio"));
        Check("each is still itself", AppName.SameName("Visual Studio Code", "visualstudiocode"));
        Check("an empty name matches nothing, not even an empty one", !AppName.SameName("", ""));
        Check("no publisher matches no publisher", !AppName.SamePublisher(null, null));
        Check("a publisher matches itself", AppName.SamePublisher("Zephyrine, Inc.", "Zephyrine"));
    }

    /// <summary>
    /// The widening the uninstaller needed, and the price it paid.
    ///
    /// The cleanup page refuses %APPDATA% outright. The uninstaller has to look
    /// inside it, because that is where a leftover is. So the containers are
    /// admitted as roots — and every one of the old refusals is checked again
    /// here, against the candidate rather than the root, to show that nothing
    /// else was let through on the way.
    /// </summary>
    private static void LeftoverGateChecks()
    {
        Console.WriteLine();
        Console.WriteLine("The uninstaller's gate");

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);

        var gate = Allowlist.OfLeftoverContainers();

        Check("the containers were admitted", gate.Roots.Count >= 2);
        Check("%APPDATA% is still refused as a cleanup root", !Allowlist.IsSafeRoot(appData));
        Check("but is admitted as a container to look inside", Allowlist.IsSafeLeftoverContainer(appData));
        Check("%LOCALAPPDATA% likewise", Allowlist.IsSafeLeftoverContainer(localAppData));
        Check("%ProgramData% likewise, shallow as it is", Allowlist.IsSafeLeftoverContainer(programData));
        Check("the user profile is not a container", !Allowlist.IsSafeLeftoverContainer(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Check("nor is a drive root", !Allowlist.IsSafeLeftoverContainer(@"C:\"));
        Check("nor is Documents", !Allowlist.IsSafeLeftoverContainer(documents));

        // A container is a place to look, never a thing to remove.
        Check("the container itself is never allowed", !gate.IsAllowed(appData));
        Check("nor with a trailing separator", !gate.IsAllowed(appData + Path.DirectorySeparatorChar));

        Check("a folder directly inside it is allowed", gate.IsAllowed(Combine(appData, "Zephyrine")));
        Check("so is one a level deeper", gate.IsAllowed(Combine(appData, "Zephyrine", "cache")));
        Check("one inside %ProgramData% is allowed", gate.IsAllowed(Combine(programData, "Zephyrine")));

        // Everything the cleanup gate refuses, this one refuses too.
        Check("Documents is refused", !gate.IsAllowed(Combine(documents, "Zephyrine")));
        Check("a folder under Program Files is refused", !gate.IsAllowed(Combine(programFiles, "Zephyrine")));
        Check("the Startup folder is refused", !gate.IsAllowed(startup));
        Check("a file in the Startup folder is refused by the folder rules",
            !gate.IsAllowed(Combine(startup, "Zephyrine.lnk")));
        Check("a climb is refused", !gate.IsAllowed(Combine(appData, "..", "..", "Documents")));
        Check("a relative path is refused", !gate.IsAllowed(@"Zephyrine\cache"));
        Check("null is refused", !gate.IsAllowed(null));

        // The candidate rules on their own, which are the cleanup rules reused.
        Check("one below the drive is too shallow for a candidate", !Allowlist.IsSafeLeftoverCandidate(@"C:\Temp"));
        Check("two below is the same floor as before", Allowlist.IsSafeLeftoverCandidate(@"C:\Temp\Islet"));
        Check("Documents is never a candidate", !Allowlist.IsSafeLeftoverCandidate(documents));
        Check("a folder in Documents is never a candidate",
            !Allowlist.IsSafeLeftoverCandidate(Combine(documents, "Zephyrine")));
        Check("System32 is never a candidate",
            !Allowlist.IsSafeLeftoverCandidate(Environment.GetFolderPath(Environment.SpecialFolder.System)));
        Check("a drive root is never a candidate", !Allowlist.IsSafeLeftoverCandidate(@"C:\"));

        // The negative half of the one deliberate hole. The positive half needs a
        // real file in the real Startup folder and lives behind --live.
        Check("the Startup folder itself is not a shortcut", !Allowlist.IsAllowedStartupShortcut(startup));
        Check("a shortcut that is not there is refused",
            !Allowlist.IsAllowedStartupShortcut(Path.Combine(startup, "islet-not-here.lnk")));
        Check("a shortcut somewhere else is refused",
            !Allowlist.IsAllowedStartupShortcut(Path.Combine(Path.GetTempPath(), "elsewhere.lnk")));
        Check("one in the all-users Startup folder is refused",
            !Allowlist.IsAllowedStartupShortcut(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "x.lnk")));
    }

    /// <summary>
    /// The hunt itself, against folders made for the purpose.
    ///
    /// A container of its own under %TEMP% rather than the real %APPDATA%: the
    /// rules can then be exercised exactly, and nothing in anybody's actual
    /// application data is read, measured or touched.
    ///
    /// The cases in here are the ways this feature destroys data if it is written
    /// carelessly: an app named after an ordinary word, two apps sharing a prefix,
    /// a publisher folder with somebody else's application in it, an app with no
    /// publisher at all, and a candidate that fails the allowlist.
    /// </summary>
    private static void LeftoverMatchingChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Finding what was left behind");

        var sandbox = Path.Combine(Path.GetTempPath(), "islet-upkeep-leftovers-" + Guid.NewGuid().ToString("N")[..8]);
        var container = Path.Combine(sandbox, "appdata");

        try
        {
            Directory.CreateDirectory(container);

            Fill(Path.Combine(container, "Zephyrine Notetaker"), 2048);
            Fill(Path.Combine(container, "Notes"), 4096);
            Fill(Path.Combine(container, "Visual Studio Code"), 1024);
            Fill(Path.Combine(container, "Microsoft"), 512);
            Fill(Path.Combine(container, "Vendorly", "Notetaker"), 2048);
            Fill(Path.Combine(container, "Vendorly", "Somebody Elses App"), 8192);
            Fill(Path.Combine(container, "Solitary", "Lonelyapp"), 1024);

            var gate = Allowlist.OfLeftoverContainers([container]);
            Check("the sandbox container was admitted", gate.Roots.Count == 1);

            var hunt = new LeftoverHunt(gate, [container]);

            // An ordinary name: nothing is matched by name at all.
            var notes = hunt.FindFolders(App("Notes", "Zephyrine"), [], CancellationToken.None);
            Check("an app whose name is an ordinary word finds nothing by name", notes.Count == 0);

            // A name worth matching.
            var zephyrine = hunt.FindFolders(App("Zephyrine Notetaker", null), [], CancellationToken.None);
            Eq("an unusual name finds its folder", 1, zephyrine.Count);
            if (zephyrine.Count == 1)
            {
                Check("and it is the right one",
                    zephyrine[0].Target.EndsWith("Zephyrine Notetaker", StringComparison.OrdinalIgnoreCase));
                Check("the row is labelled a guess", zephyrine[0].Evidence == LeftoverEvidence.NameOnly);
                Eq("its size was measured, not estimated", 2048L, zephyrine[0].SizeBytes);
                Check("it may be removed", zephyrine[0].CanRemove);
            }

            // Two applications sharing a prefix.
            var studio = hunt.FindFolders(App("Visual Studio", "Microsoft"), [], CancellationToken.None);
            Check("an app whose name is a prefix of a folder's does not match it", studio.Count == 0);

            // A publisher folder with two applications in it.
            var vendorly = hunt.FindFolders(App("Notetaker", "Vendorly"), [], CancellationToken.None);
            Check("the app's own folder inside the publisher folder is found",
                vendorly.Exists(l => l.Target.EndsWith(Path.Combine("Vendorly", "Notetaker"), StringComparison.OrdinalIgnoreCase)));
            Check("the publisher folder itself is NOT offered, because somebody else is in it",
                !vendorly.Exists(l => l.Target.EndsWith("Vendorly", StringComparison.OrdinalIgnoreCase)));
            Check("and the other application's folder is not offered either",
                !vendorly.Exists(l => l.Target.Contains("Somebody Elses App", StringComparison.OrdinalIgnoreCase)));
            Check("the match is labelled by publisher and name",
                vendorly.Count > 0 && vendorly[0].Evidence == LeftoverEvidence.PublisherAndName);

            // A publisher folder with nothing else in it may go whole.
            var solitary = hunt.FindFolders(App("Lonelyapp", "Solitary"), [], CancellationToken.None);
            Check("a publisher folder holding only this app is offered too",
                solitary.Exists(l => l.Target.EndsWith("Solitary", StringComparison.OrdinalIgnoreCase)));

            // No publisher: the publisher route is closed.
            var noPublisher = hunt.FindFolders(App("Notetaker", null), [], CancellationToken.None);
            Check("an app with no publisher finds nothing through a publisher folder",
                !noPublisher.Exists(l => l.Target.Contains("Vendorly", StringComparison.OrdinalIgnoreCase)));

            // Shared infrastructure, however well the name matches.
            var microsoft = hunt.FindFolders(App("Microsoft", "Microsoft"), [], CancellationToken.None);
            Check("a folder every program shares is never offered", microsoft.Count == 0);

            // Something else still installed answers to the name.
            var claimed = hunt.FindFolders(
                App("Zephyrine Notetaker", null),
                [App("Zephyrine Notetaker", "Somebody Else")],
                CancellationToken.None);
            Check("a folder another installed app answers to is refused",
                claimed.Count == 1 && claimed[0].RefusedReason is { Length: > 0 });
            Check("and it cannot be ticked", claimed.Count == 1 && !claimed[0].CanRemove);

            // A candidate that fails the allowlist. The recorded install folder is
            // believed as evidence and still refused as a path — shown, with the
            // refusal, rather than hidden.
            var outside = hunt.FindFolders(
                App("Zephyrine Notetaker", null) with
                {
                    InstallLocation = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                },
                [],
                CancellationToken.None);

            var documentsRow = outside.Find(l => l.Evidence == LeftoverEvidence.RecordedPath);

            Check("a recorded install folder inside Documents is shown", documentsRow is not null);
            Check("...and is refused by the allowlist",
                documentsRow is null || documentsRow.RefusedReason is { Length: > 0 });
            Check("...and cannot be ticked", documentsRow is null || !documentsRow.CanRemove);

            // A junction out of the container.
            var escape = Path.Combine(container, "Escapist");
            var target = Path.Combine(sandbox, "somewhere-else");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "report.txt"), "not junk");

            if (TryMakeLink(escape, target))
            {
                var linked = hunt.FindFolders(App("Escapist", null), [], CancellationToken.None);
                Check("a junction out of the container is found but refused",
                    linked.Count == 1 && linked[0].RefusedReason is { Length: > 0 });
                Check("and cannot be ticked", linked.Count == 1 && !linked[0].CanRemove);
                Check("the file it pointed at is still there",
                    File.Exists(Path.Combine(target, "report.txt")));

                // The last gate: the one that runs immediately before the delete.
                Check("the removal gate refuses it a second time",
                    linked.Count == 1 && LeftoverRemover.RefuseNow(linked[0], gate) is { Length: > 0 });
            }
            else
            {
                Skip("a junction out of the container is refused (could not create the link)");
                Skip("and cannot be ticked");
                Skip("the file it pointed at is still there");
                Skip("the removal gate refuses it a second time");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Skip($"leftover matching checks ({ex.GetType().Name})");
        }
        finally
        {
            // Same reason as the link checks above: the junction goes first, on its
            // own, or the recursive delete walks into it and leaves the sandbox.
            try
            {
                var escape = Path.Combine(container, "Escapist");
                if (Directory.Exists(escape)) Directory.Delete(escape);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            try { Directory.Delete(sandbox, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The registry's own allowlist. Same shape as the one for paths: a short list
    /// of what may go, and a no for everything else. Nothing here reads or writes
    /// the registry; these are the rules on their own.
    /// </summary>
    private static void RegistryGateChecks()
    {
        Console.WriteLine();
        Console.WriteLine("The registry gate");

        const string user = "HKEY_CURRENT_USER";

        Check("another hive is refused", !RegistryGate.IsAllowedKey(@"HKEY_LOCAL_MACHINE\SOFTWARE\Zephyrine"));
        Check("the classes root is refused", !RegistryGate.IsAllowedKey(@"HKEY_CLASSES_ROOT\.zph"));
        Check("HKCU itself is refused", !RegistryGate.IsAllowedKey(user));
        Check("HKCU\\Software itself is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE"));
        Check("a branch that is not Software is refused", !RegistryGate.IsAllowedKey($@"{user}\Environment"));

        Check("a vendor key is allowed", RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\Zephyrine"));
        Check("a vendor's application key is allowed", RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\Zephyrine\Notetaker"));
        Check("lower case is the same key", RegistryGate.IsAllowedKey($@"{user}\software\Zephyrine"));

        Check("Classes is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\Classes\.zph"));
        Check("Policies is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\Policies\Zephyrine"));
        Check("Microsoft is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\Microsoft\Office"));

        Check("Wow6432Node itself is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\Wow6432Node"));
        Check("a vendor below it is allowed", RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\Wow6432Node\Zephyrine"));
        Check("Microsoft below it is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\Wow6432Node\Microsoft"));

        // The one exception, and its edges.
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        Check("the application's own uninstall entry is allowed",
            RegistryGate.IsAllowedKey($@"{user}\{uninstall}\Zephyrine"));
        Check("the uninstall branch itself is refused", !RegistryGate.IsAllowedKey($@"{user}\{uninstall}"));
        Check("something below an uninstall entry is refused",
            !RegistryGate.IsAllowedKey($@"{user}\{uninstall}\Zephyrine\Components"));

        // Run values: one value may go, the key may not.
        const string run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        Check("the Run key may have a value removed", RegistryGate.IsAllowedValueKey($@"{user}\{run}"));
        Check("but the Run key may not be removed whole", !RegistryGate.IsAllowedKey($@"{user}\{run}"));

        Check("an empty segment is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\\Zephyrine"));
        Check("a climb is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\..\..\SYSTEM"));
        Check("a single dot is refused", !RegistryGate.IsAllowedKey($@"{user}\SOFTWARE\.\Zephyrine"));
        Check("null is refused", !RegistryGate.IsAllowedKey(null));
        Check("empty is refused", !RegistryGate.IsAllowedKey(""));

        Eq("the path under the hive is split off", @"SOFTWARE\Zephyrine",
            RegistryGate.PathUnderHive($@"{user}\SOFTWARE\Zephyrine"));

        // Splitting a Run value's row back into a key and a value name.
        var (key, value) = LeftoverRemover.SplitValueTarget($"{user}\\{run}\u2192Zephyrine");
        Eq("a value row splits into its key", $@"{user}\{run}", key);
        Eq("and its value name", "Zephyrine", value);
        Check("a row with no value name does not split",
            LeftoverRemover.SplitValueTarget($@"{user}\{run}").Key is null);

        // A file name for the export, from a key path.
        Check("an export file name has no separators in it",
            !RegistryLeftovers.SafeFileName($@"{user}\SOFTWARE\Zephyrine").Contains('\\', StringComparison.Ordinal));
        Check("and still names the key",
            RegistryLeftovers.SafeFileName($@"{user}\SOFTWARE\Zephyrine")
                .Contains("Zephyrine", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Reading a registered uninstall command, which installers write in whatever
    /// shape they please. The one that catches people is an unquoted path with a
    /// space in it: split on the first space and the program becomes
    /// <c>C:\Program</c>.
    /// </summary>
    private static void UninstallCommandChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Reading an uninstall command");

        var quoted = UninstallRunner.Split("\"C:\\Program Files\\Zephyrine\\unins000.exe\" /SILENT");
        Eq("a quoted path comes out whole", @"C:\Program Files\Zephyrine\unins000.exe", quoted.Executable);
        Eq("and its arguments follow", "/SILENT", quoted.Arguments);

        var msi = UninstallRunner.Split("MsiExec.exe /X{0A1B2C3D-4E5F-6789-ABCD-EF0123456789}");
        Eq("msiexec is read", "MsiExec.exe", msi.Executable);
        Eq("with its product code", "/X{0A1B2C3D-4E5F-6789-ABCD-EF0123456789}", msi.Arguments);

        var unquoted = UninstallRunner.Split(@"C:\Program Files\Zephyrine\unins000.exe /SILENT");
        Eq("an unquoted path with a space is not cut at the space",
            @"C:\Program Files\Zephyrine\unins000.exe", unquoted.Executable);
        Eq("and its arguments still follow", "/SILENT", unquoted.Arguments);

        var bare = UninstallRunner.Split(@"C:\Apps\zap.exe");
        Eq("a bare path is the whole command", @"C:\Apps\zap.exe", bare.Executable);
        Eq("with nothing after it", "", bare.Arguments);

        Check("an empty command reads as nothing", UninstallRunner.Split("").Executable is null);
        Check("null reads as nothing", UninstallRunner.Split(null).Executable is null);
        Check("an unclosed quote reads as nothing", UninstallRunner.Split("\"C:\\Apps\\zap.exe").Executable is null);

        // The same reading, for a Run value's command line.
        Eq("a Run value's program is read",
            @"C:\Program Files\Zephyrine\zap.exe",
            RegistryLeftovers.ExecutableOf("\"C:\\Program Files\\Zephyrine\\zap.exe\" --background"));
        Check("a command inside a folder is recognised",
            RegistryLeftovers.CommandPointsInto(
                "\"C:\\Apps\\Zephyrine\\zap.exe\" --background", @"C:\Apps\Zephyrine"));
        Check("a command in a folder that merely starts the same is not",
            !RegistryLeftovers.CommandPointsInto(
                "\"C:\\Apps\\Zephyrine-Other\\zap.exe\"", @"C:\Apps\Zephyrine"));

        // A shortcut that is not one.
        Check("a file that is not a shortcut has no target",
            ShellLink.TargetOf(System.Reflection.Assembly.GetExecutingAssembly().Location) is null);
        Check("a shortcut that is not there has no target",
            ShellLink.TargetOf(Path.Combine(Path.GetTempPath(), "islet-not-here.lnk")) is null);
    }

    /// <summary>
    /// Reading schtasks' CSV, whose column names are translated and whose quoting
    /// is the usual doubled-quote kind. Nothing is run; this is the parser alone.
    /// </summary>
    private static void ScheduledTaskParsingChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Reading the scheduled task list");

        var fields = ScheduledTaskLeftovers.SplitCsv("\"a\",\"b,c\",\"d\"\"e\"");
        Eq("three fields", 3, fields.Count);
        if (fields.Count == 3)
        {
            Eq("a comma inside quotes is not a separator", "b,c", fields[1]);
            Eq("a doubled quote is one quote", "d\"e", fields[2]);
        }

        const string csv = """
            "HostName","TaskName","Next Run Time","Status","Logon Mode","Last Run Time","Last Result","Author","Task To Run","Start In"
            "DESKTOP","\ZephyrineUpdate","N/A","Ready","Interactive only","30/11/2026 09:00:00","0","DESKTOP\sahil","C:\Program Files\Zephyrine\update.exe --quiet","C:\Program Files\Zephyrine"
            "DESKTOP","\Microsoft\Windows\Defrag\ScheduledDefrag","01/12/2026","Ready","Interactive","29/11/2026","0","Microsoft","%windir%\system32\defrag.exe -c -h -o","N/A"
            """;

        var rows = ScheduledTaskLeftovers.ParseCsv(csv);
        Eq("two tasks are read", 2, rows.Count);
        if (rows.Count == 2)
        {
            Eq("the first task's name", @"\ZephyrineUpdate", rows[0].Name);
            Eq("the first task's command", @"C:\Program Files\Zephyrine\update.exe --quiet", rows[0].Command);
            Eq("the second task's name", @"\Microsoft\Windows\Defrag\ScheduledDefrag", rows[1].Name);
        }

        Check("the header is not read as a task",
            rows.TrueForAll(r => !r.Name.Contains("TaskName", StringComparison.Ordinal)));
        Check("an empty list is no tasks", ScheduledTaskLeftovers.ParseCsv("").Count == 0);
        Check("output that is not a table is no tasks",
            ScheduledTaskLeftovers.ParseCsv("ERROR: The system cannot find the file specified.").Count == 0);
    }

    /// <summary>
    /// <c>winget list</c>, which is the same table as <c>winget upgrade</c> with
    /// the Available column mostly empty — so the trick that rejects the summary
    /// sentence has to lean on the Version column instead.
    /// </summary>
    private static void WingetListParsingChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Reading winget's installed list");

        Check("null is no packages", WingetTable.ParseList(null).Count == 0);
        Check("empty is no packages", WingetTable.ParseList("").Count == 0);

        const string table = """
            Name                   Id                         Version      Available    Source
            ------------------------------------------------------------------------------------
            AutoHotkey (user)      AutoHotkey.AutoHotkey      2.0.34       2.0.35       winget
            Zephyrine Notetaker    ARP\User\X64\Zephyrine     1.4.0
            Windows Terminal       Microsoft.WindowsTerminal  1.25.3131.0               winget
            3 packages have a pin.
            """;

        var parsed = WingetTable.ParseList(table);
        Eq("three packages are read", 3, parsed.Count);
        Check("the trailing sentence is not read as a package",
            parsed.TrueForAll(p => !p.Name.StartsWith('3')));

        if (parsed.Count == 3)
        {
            Eq("a name with a space survives", "AutoHotkey (user)", parsed[0].Name);
            Eq("the id", "AutoHotkey.AutoHotkey", parsed[0].Id);
            Eq("a row with no source still reads", "", parsed[1].Source);
            Eq("and keeps its version", "1.4.0", parsed[1].Version);
            Eq("the last id", "Microsoft.WindowsTerminal", parsed[2].Id);
        }

        Check("a truncated id is known to be truncated",
            new WingetInstalled("X", "Vendor.Something\u2026", "1.0", "winget").IdIsTruncated);

        // Merging the four sources into one list.
        var merged = InstalledApps.Merge(
        [
            App("Zephyrine Notetaker", "Zephyrine") with { RegistryKeyPath = @"HKEY_CURRENT_USER\SOFTWARE\x" },
            App("Zephyrine Notetaker", null) with { WingetId = "Zephyrine.Notetaker" },
            App("Something Else", "Elsewhere"),
        ]);

        Eq("two entries from three rows", 2, merged.Count);

        var one = merged.Find(a => a.NormalisedName == "zephyrinenotetaker");
        Check("the winget id was folded in", one?.WingetId == "Zephyrine.Notetaker");
        Check("and the registry key survived", one?.RegistryKeyPath is { Length: > 0 });

        var apart = InstalledApps.Merge([App("Chat", "One Vendor"), App("Chat", "Another Vendor")]);
        Eq("one name and two publishers stays two entries", 2, apart.Count);
    }

    /// <summary>
    /// The three things that cannot be proved without touching the machine.
    ///
    /// Each one is the promise a row on the page makes, and each one is a promise
    /// about a Win32 flag or a process that either worked or did not — there is no
    /// way to check <c>FOF_ALLOWUNDO</c> took except by recycling something and
    /// asking the bin whether it grew.
    ///
    /// Off unless the run was given <c>--live</c>, because the ordinary run
    /// promises to change nothing outside a throwaway folder under %TEMP%. What
    /// each one does, in full:
    ///
    ///   * Writes one small file under %TEMP% and sends it to the Recycle Bin.
    ///     The file stays in the bin: that is the evidence, and a check that
    ///     emptied it afterwards would have proved nothing.
    ///   * Creates one registry key of its own under HKCU\Software, named
    ///     Islet-Upkeep-Check-&lt;random&gt;, exports it, removes it, and removes it
    ///     again in the finally. Nothing else in the registry is written.
    ///   * Writes two files and one folder in this user's Startup folder, with
    ///     "delete-me" in their names, and removes all three. They are empty, so
    ///     nothing would start from them even if a crash left them behind.
    /// </summary>
    private static void LiveChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Things that need the real machine");

        if (!_live)
        {
            Skip("a leftover goes to the Recycle Bin (run with --live)");
            Skip("a registry key is exported before it is removed (run with --live)");
            Skip("a shortcut in Startup is allowed and nothing else is (run with --live)");
            Skip("the disk survey really recycles a leftover (run with --live)");
            return;
        }

        RecycleBinLiveCheck();
        RegistryExportLiveCheck();
        StartupShortcutLiveCheck();
        SurveyRemovalLiveCheck();
    }

    /// <summary>
    /// That a leftover goes to the Recycle Bin rather than being deleted.
    ///
    /// This is the promise the whole page rests on: a wrong match costs a trip to
    /// the Recycle Bin, not somebody's work. Checked by doing it.
    /// </summary>
    private static void RecycleBinLiveCheck()
    {
        var before = Recycler.Query();
        if (!before.Known)
        {
            Skip("a leftover goes to the Recycle Bin (Windows would not say what is in it)");
            return;
        }

        var sandbox = Path.Combine(Path.GetTempPath(), "islet-upkeep-recycle-" + Guid.NewGuid().ToString("N")[..8]);
        var file = Path.Combine(sandbox, "islet-upkeep-leftover-probe.htm");

        // The name a browser gives the pictures of a saved page. The shell takes it along
        // with the page unless it is told not to, and nobody ticked it.
        var beside = Path.Combine(sandbox, "islet-upkeep-leftover-probe_files");

        try
        {
            Directory.CreateDirectory(beside);
            File.WriteAllText(file, "A probe written by Islet's Upkeep checks. Safe to delete.");

            var accepted = Recycler.SendToRecycleBin([file]);

            Check("the shell accepted the batch", accepted);
            Check("the probe is no longer where it was", !File.Exists(file));
            Check("a saved page's folder stays when only the page was ticked", Directory.Exists(beside));

            var after = Recycler.Query();
            Check("a leftover goes to the Recycle Bin", after.Known && after.Items == before.Items + 1);

            Console.WriteLine($"        (left in the Recycle Bin on purpose: {Path.GetFileName(file)})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Skip($"a leftover goes to the Recycle Bin ({ex.GetType().Name})");
        }
        finally
        {
            try { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The export that is the undo.
    ///
    /// A registry key has no Recycle Bin, so the <c>.reg</c> file is the only way
    /// back and nothing is removed unless one was written. A key of this check's
    /// own is made, exported, read back and removed.
    /// </summary>
    private static void RegistryExportLiveCheck()
    {
        var leaf = "Islet-Upkeep-Check-" + Guid.NewGuid().ToString("N")[..8];
        var under = @"Software\" + leaf;
        var full = @"HKEY_CURRENT_USER\Software\" + leaf;
        var folder = Path.Combine(Path.GetTempPath(), "islet-upkeep-export-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(under))
            {
                key.SetValue("Probe", "zephyrine-was-here");
                using var child = key.CreateSubKey("Deeper");
                child.SetValue("Another", "also-here");
            }

            var file = RegistryLeftovers.Export(full, folder);
            Check("a registry key is exported before it is removed", file is not null && File.Exists(file));

            if (file is not null && File.Exists(file))
            {
                var text = File.ReadAllText(file);
                Check("the export names the key", text.Contains(leaf, StringComparison.OrdinalIgnoreCase));
                Check("the export holds the value", text.Contains("zephyrine-was-here", StringComparison.OrdinalIgnoreCase));
                Check("the export holds the subkey", text.Contains("Deeper", StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                Skip("the export names the key");
                Skip("the export holds the value");
                Skip("the export holds the subkey");
            }

            Check("the key is then removed", RegistryLeftovers.DeleteKey(full));
            Check("and is gone", Microsoft.Win32.Registry.CurrentUser.OpenSubKey(under) is null);

            // The gate again, at the moment of removing rather than of offering.
            Check("a shared key is refused at remove time",
                !RegistryLeftovers.DeleteKey(@"HKEY_CURRENT_USER\SOFTWARE\Microsoft"));
            Check("and is still there",
                Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft") is not null);
            Check("a key in another hive is refused at remove time",
                !RegistryLeftovers.DeleteKey(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Skip($"a registry key is exported before it is removed ({ex.GetType().Name})");
        }
        finally
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(under, throwOnMissingSubKey: false); }
            catch (ArgumentException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }

            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The positive half of the one hole cut in the never-touched set: that a
    /// plain shortcut sitting directly in this user's Startup folder is allowed,
    /// and that a folder, a file of another kind and anything a level down are
    /// not. The negative half needs no files and runs in the ordinary pass.
    /// </summary>
    private static void StartupShortcutLiveCheck()
    {
        var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if (string.IsNullOrWhiteSpace(startup) || !Directory.Exists(startup))
        {
            Skip("a shortcut in Startup is allowed and nothing else is (no Startup folder)");
            return;
        }

        var stem = "islet-upkeep-check-delete-me-" + Guid.NewGuid().ToString("N")[..8];
        var shortcut = Path.Combine(startup, stem + ".lnk");
        var notAShortcut = Path.Combine(startup, stem + ".txt");
        var folder = Path.Combine(startup, stem);
        var deeper = Path.Combine(folder, stem + ".lnk");

        try
        {
            File.WriteAllText(shortcut, string.Empty);
            File.WriteAllText(notAShortcut, string.Empty);
            Directory.CreateDirectory(folder);
            File.WriteAllText(deeper, string.Empty);

            Check("a shortcut in Startup is allowed and nothing else is",
                Allowlist.IsAllowedStartupShortcut(shortcut));
            Check("a .txt in Startup is refused", !Allowlist.IsAllowedStartupShortcut(notAShortcut));
            Check("a folder in Startup is refused", !Allowlist.IsAllowedStartupShortcut(folder));
            Check("a .lnk one level down is refused", !Allowlist.IsAllowedStartupShortcut(deeper));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Skip($"a shortcut in Startup is allowed and nothing else is ({ex.GetType().Name})");
        }
        finally
        {
            Remove(shortcut);
            Remove(notAShortcut);
            Remove(deeper);

            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void Remove(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // ---- small helpers for the uninstaller checks ----

    /// <summary>An application entry made up for a check, with nothing real behind it.</summary>
    private static InstalledApp App(string name, string? publisher) => new()
    {
        Name = name,
        Publisher = publisher,
        Version = "1.0.0",
    };

    /// <summary>Makes a folder with one file of a given size in it.</summary>
    private static void Fill(string folder, int bytes)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "data.bin"), new byte[bytes]);
    }

    /// <summary>
    /// Makes a directory link, preferring a junction.
    ///
    /// A symbolic link needs developer mode or elevation, so on an ordinary account
    /// it skips itself — and an ordinary account is what this module is built for,
    /// and a link out of a cache is the escape it most needs to refuse. A junction
    /// needs neither, and is what the tools people actually use make: npm, nuget and
    /// every "move this cache to another drive" guide. mklink is a cmd builtin.
    /// </summary>
    private static bool TryMakeLink(string link, string target)
    {
        try
        {
            using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                ArgumentList = { "/c", "mklink", "/J", link, target },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            mklink?.WaitForExit(10_000);
            if (Directory.Exists(link)) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
        }

        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? Combine(string? first, params string[] rest)
    {
        if (string.IsNullOrWhiteSpace(first)) return null;

        var path = first;
        foreach (var part in rest) path = Path.Combine(path, part);
        return path;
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
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }

    private static void Skip(string what)
    {
        _skipped++;
        Console.WriteLine($"  SKIP  {what}");
    }
}
