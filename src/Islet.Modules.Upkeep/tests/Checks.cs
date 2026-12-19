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
internal static class Checks
{
    private static int _passed;
    private static int _failed;
    private static int _skipped;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        RefusalChecks();
        DotDotChecks();
        ShallownessChecks();
        WithinChecks();
        JunctionChecks();
        AllowedChecks();
        WingetParsingChecks();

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
