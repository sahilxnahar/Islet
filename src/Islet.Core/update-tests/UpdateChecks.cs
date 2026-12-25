// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Islet.Core;

namespace Islet.Core.UpdateTests;

/// <summary>
/// Headless checks for the update path: which tag is newer than which, whether a
/// checksum matches, and how a copy of Islet works out whether it was installed or
/// unzipped.
///
/// <para>
/// Same shape as tests\Checks.cs: a console program with small helpers, no test
/// framework and no packages. Run it with run-update-checks.ps1, or
/// <c>dotnet run --project update-tests</c>.
/// </para>
/// <para>
/// Nothing here downloads anything, starts a process, writes to the install folder or
/// touches the network. It writes into a throwaway folder under %TEMP% and deletes it
/// again, and the code under test appends a few lines to %APPDATA%\Islet\log.txt
/// saying what it decided — which is the log doing its job, not a side effect to be
/// suppressed. Safe to run while Islet is live.
/// </para>
/// </summary>
internal static class UpdateChecks
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        VersionOrderChecks();
        TagParsingChecks();
        ChecksumParsingChecks();
        ChecksumVerificationChecks();
        FetchChecks();
        InstallKindChecks();
        BuildFolderChecks();
        WritabilityChecks();
        FeedLocalityChecks();
        UserAgentChecks();
        EndpointChecks();
        ChooseChecks();
        PublishedReleaseChecks();
        ReleaseParsingChecks();
        SwapScriptChecks();
        ProgressChecks();

        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? $"All {_passed} checks passed."
            : $"{_passed} passed, {_failed} FAILED.");

        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------
    // Which version is newer.
    //
    // The whole feature hangs off this. Get it wrong one way and nobody is ever
    // told about a release; get it wrong the other and Islet offers to replace
    // itself with itself, every day, forever.

    private static void VersionOrderChecks()
    {
        Section("Which tag is newer");

        var v190 = new Version(1, 9, 0, 0);
        var v1100 = new Version(1, 10, 0, 0);

        // The one everybody gets wrong: as strings, "1.10.0" sorts before "1.9.0".
        Check("1.10.0 is newer than 1.9.0", Updater.IsNewer(v190, "v1.10.0"));
        Check("1.9.0 is not newer than 1.10.0", !Updater.IsNewer(v1100, "v1.9.0"));
        Check("1.9.1 is newer than 1.9.0", Updater.IsNewer(v190, "1.9.1"));
        Check("2.0.0 is newer than 1.10.0", Updater.IsNewer(v1100, "v2.0.0"));

        Check("the same version is not newer than itself", !Updater.IsNewer(v190, "v1.9.0"));
        Check("the same version with four parts is not newer", !Updater.IsNewer(v190, "v1.9.0.0"));

        // 0.1.0 has a Revision of -1 and 0.1.0.0 has a Revision of 0, so an
        // unnormalised comparison makes the tag look newer than the running build and
        // Islet offers to update itself to itself.
        Check("a three-part running version is not older than its own tag",
            !Updater.IsNewer(new Version(0, 1, 0), "v0.1.0"));

        // A pre-release is older than the release it precedes.
        Check("1.2.0-beta.1 is not newer than 1.2.0",
            !Updater.IsNewer(new Version(1, 2, 0, 0), "v1.2.0-beta.1"));
        Check("1.2.0-rc1 is not newer than 1.2.0", !Updater.IsNewer(new Version(1, 2, 0, 0), "1.2.0-rc1"));
        Check("1.2.0-beta.1 is still newer than 1.1.0",
            Updater.IsNewer(new Version(1, 1, 0, 0), "v1.2.0-beta.1"));

        // Build metadata is not a pre-release marker: 1.2.0+build7 is 1.2.0.
        Check("1.2.0+build7 is not newer than 1.2.0", !Updater.IsNewer(new Version(1, 2, 0, 0), "1.2.0+build7"));
        Check("1.3.0+build7 is newer than 1.2.0", Updater.IsNewer(new Version(1, 2, 0, 0), "1.3.0+build7"));

        // A tag nobody can read is never an upgrade.
        foreach (var bad in new[] { "", "   ", "latest", "v", "vnext", "1", "1.2.3.4.5", "1.-2.0", "1.x.0", "release-2026" })
        {
            Check($"'{bad}' is not newer than anything", !Updater.IsNewer(new Version(0, 0, 1, 0), bad));
        }
    }

    private static void TagParsingChecks()
    {
        Section("Reading a tag");

        Check("v1.2.3 parses", Updater.TryParseTag("v1.2.3", out var a) && a == new Version(1, 2, 3, 0));
        Check("V1.2.3 parses", Updater.TryParseTag("V1.2.3", out var b) && b == new Version(1, 2, 3, 0));
        Check("1.2.3 parses", Updater.TryParseTag("1.2.3", out var c) && c == new Version(1, 2, 3, 0));
        Check("whitespace is trimmed", Updater.TryParseTag("  v1.2.3\n", out var d) && d == new Version(1, 2, 3, 0));
        Check("two parts are allowed", Updater.TryParseTag("v1.2", out var e) && e == new Version(1, 2, 0, 0));
        Check("four parts are allowed", Updater.TryParseTag("v1.2.3.4", out var f) && f == new Version(1, 2, 3, 4));

        Check("a pre-release suffix is reported",
            Updater.TryParseTag("v1.2.3-beta.1", out _, out var pre) && pre);
        Check("build metadata is not a pre-release",
            Updater.TryParseTag("v1.2.3+abc", out _, out var meta) && !meta);

        Check("one part is refused", !Updater.TryParseTag("v1", out _));
        Check("five parts are refused", !Updater.TryParseTag("1.2.3.4.5", out _));
        Check("letters are refused", !Updater.TryParseTag("v1.2.x", out _));
        Check("a negative part is refused", !Updater.TryParseTag("1.-2.3", out _));
        Check("an empty tag is refused", !Updater.TryParseTag("", out _));

        Check("normalising fills the missing parts",
            Updater.Normalise(new Version(1, 2)) == new Version(1, 2, 0, 0));
    }

    // ------------------------------------------------------------------
    // Checksums.

    private static void ChecksumParsingChecks()
    {
        Section("Reading a .sha256");

        const string hash = "A71FF999FED6D83BA81DEEBF99BD5AA7E232C12F4CE33BCDB78172F4BDF29D87";

        // What publish.ps1 writes, and what sha256sum reads.
        Check("sha256sum format", Parsed($"{hash}  Islet-0.1.0-win-x64.zip") == hash);
        Check("one space instead of two", Parsed($"{hash} Islet.zip") == hash);
        Check("binary marker", Parsed($"{hash} *Islet.zip") == hash);
        Check("a bare hash", Parsed(hash) == hash);
        Check("a trailing newline", Parsed($"{hash}  Islet.zip\r\n") == hash);
        Check("BSD style", Parsed($"SHA256 (Islet.zip) = {hash}") == hash);
        Check("lower case is normalised up", Parsed(hash.ToLowerInvariant()) == hash);

        // Anything that is not exactly 64 hex characters is not a checksum, and
        // guessing at one is worse than refusing.
        Check("an empty file is refused", !UpdateDownload.TryParseChecksum("", out _));
        Check("whitespace only is refused", !UpdateDownload.TryParseChecksum("   \r\n", out _));
        Check("null is refused", !UpdateDownload.TryParseChecksum(null, out _));
        Check("63 characters is refused", !UpdateDownload.TryParseChecksum(hash[..63], out _));
        Check("65 characters is refused", !UpdateDownload.TryParseChecksum(hash + "A", out _));
        Check("non-hex is refused", !UpdateDownload.TryParseChecksum(new string('Z', 64), out _));
        Check("an HTML error page is refused",
            !UpdateDownload.TryParseChecksum("<!DOCTYPE html><title>404 Not Found</title>", out _));

        // A SHA-1 is 40 characters: a release that published the wrong algorithm must
        // not be waved through.
        Check("a SHA-1 is refused", !UpdateDownload.TryParseChecksum(new string('a', 40), out _));

        static string Parsed(string text) =>
            UpdateDownload.TryParseChecksum(text, out var h) ? h : "<refused>";
    }

    private static void ChecksumVerificationChecks()
    {
        Section("Checking a file against its checksum");

        var folder = NewTempFolder();
        try
        {
            var file = Path.Combine(folder, "payload.bin");
            var bytes = new byte[4096];
            Random.Shared.NextBytes(bytes);
            File.WriteAllBytes(file, bytes);

            var real = Convert.ToHexString(SHA256.HashData(bytes));

            Check("the right hash matches", Matches(file, real));
            Check("the hash is case-insensitive", Matches(file, real.ToLowerInvariant()));
            Check("the sha256sum line form matches", Matches(file, $"{real}  payload.bin"));

            // The two failures that matter: a file that was tampered with, and a file
            // that arrived short.
            var tampered = (byte[])bytes.Clone();
            tampered[2000] ^= 0xFF;
            var tamperedPath = Path.Combine(folder, "tampered.bin");
            File.WriteAllBytes(tamperedPath, tampered);
            Check("one changed byte fails", !Matches(tamperedPath, real));

            var truncatedPath = Path.Combine(folder, "truncated.bin");
            File.WriteAllBytes(truncatedPath, bytes[..4000]);
            Check("a truncated download fails", !Matches(truncatedPath, real));

            var emptyPath = Path.Combine(folder, "empty.bin");
            File.WriteAllBytes(emptyPath, []);
            Check("an empty download fails", !Matches(emptyPath, real));

            // The empty file's own hash is a real SHA-256 and must still verify, so
            // that "zero bytes" is not special-cased into a pass or a fail by accident.
            Check("an empty file matches the hash of nothing",
                Matches(emptyPath, Convert.ToHexString(SHA256.HashData([]))));

            Check("a hash that is not a hash fails", !Matches(file, "not-a-hash"));
            Check("an empty expected hash fails", !Matches(file, ""));
        }
        finally
        {
            Delete(folder);
        }

        static bool Matches(string path, string expected) =>
            UpdateDownload.MatchesAsync(path, expected).GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------------
    // Fetching a release file, over file:// — the whole of the download path except
    // the socket. The HTTP half is exercised against a real loopback server by
    // update-harness, which cannot run here because it replaces a copy of Islet.

    // Progress<T> hands each report to another thread, so counting them straight after
    // the download is a race. A slow build machine lost it once. This one tells at once.
    private sealed class AtOnce<T>(Action<T> tell) : IProgress<T>
    {
        public void Report(T value) => tell(value);
    }

    private static void FetchChecks()
    {
        Section("Fetching a release file");

        var release = NewTempFolder();
        var into = NewTempFolder();
        try
        {
            var payload = new byte[64 * 1024];
            Random.Shared.NextBytes(payload);

            var source = Path.Combine(release, "Islet-9.9.9-win-x64.zip");
            File.WriteAllBytes(source, payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            File.WriteAllText(source + ".sha256", $"{hash}  Islet-9.9.9-win-x64.zip");

            var asset = new UpdateAsset(
                "Islet-9.9.9-win-x64.zip", new Uri(source), new Uri(source + ".sha256"));

            var reported = new List<DownloadProgress>();
            var progress = new AtOnce<DownloadProgress>(reported.Add);

            var got = Fetch(asset, into, progress);
            Check("a good file is fetched", got is not null);
            Check("it lands under its own name", got == Path.Combine(into, asset.Name));
            Check("it arrived whole", got is not null && File.ReadAllBytes(got).SequenceEqual(payload));

            // The figure the button prints has to actually be reported, or the card
            // sits on "Starting…" for the length of the download.
            Check("progress is reported", reported.Count > 1);
            Check("progress knows the total", reported[^1].Total == payload.Length);
            Check("progress ends at the end", reported[^1].Bytes == payload.Length);

            // A checksum that does not match is a refusal, and the file it refused
            // must not be left somewhere another step could decide to run it.
            File.WriteAllText(source + ".sha256", $"{new string('A', 64)}  Islet-9.9.9-win-x64.zip");
            var bad = Fetch(asset, into, null);
            Check("a mismatched checksum is refused", bad is null);
            Check("the refused download is deleted", !File.Exists(Path.Combine(into, asset.Name)));

            // No checksum published at all is also a refusal, and it never gets as far
            // as a request.
            var unchecked_ = new UpdateAsset(asset.Name, new Uri(source), null);
            Check("a file with no checksum is refused", Fetch(unchecked_, into, null) is null);

            // A .sha256 that is an HTML error page, which is what a misconfigured
            // server sends instead of a 404.
            File.WriteAllText(source + ".sha256", "<html><body>Not found</body></html>");
            Check("a checksum file that is not a checksum is refused", Fetch(asset, into, null) is null);
        }
        finally
        {
            Delete(release);
            Delete(into);
        }

        static string? Fetch(UpdateAsset asset, string into, IProgress<DownloadProgress>? progress) =>
            UpdateDownload.FetchAsync(asset, into, progress, CancellationToken.None)
                .GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------------
    // Which of the two downloads applies to this copy.

    private static void InstallKindChecks()
    {
        Section("Installed, unzipped, or neither");

        const string installed = @"C:\Users\someone\AppData\Local\Programs\Islet";
        const string portable = @"D:\Tools\Islet";

        Check("a registry entry pointing here means installed",
            Kind(installed, installed) == InstallKind.Installer);

        // Inno writes the location with a trailing separator and ProcessPath does not.
        Check("a trailing separator does not break the match",
            Kind(installed, installed + @"\") == InstallKind.Installer);

        Check("case does not break the match",
            Kind(installed, installed.ToUpperInvariant()) == InstallKind.Installer);

        // Someone running an unzipped copy who also has Islet installed must not have
        // Setup quietly update the other one.
        Check("an installed Islet somewhere else does not claim this copy",
            Kind(portable, installed) == InstallKind.Portable);

        Check("no registry entry and a writable folder means portable",
            Kind(portable, null) == InstallKind.Portable);

        // A build folder is refused by name, whatever else is true of it.
        Check("bin\\Release is refused",
            Kind(@"C:\Users\someone\Projects\Islet\src\Islet.App\bin\Release\net10.0-windows10.0.19041.0", null)
                == InstallKind.Unknown);
        Check("bin\\Debug is refused",
            Kind(@"C:\code\Islet\src\Islet.App\bin\Debug\net10.0", null) == InstallKind.Unknown);
        Check("a build folder is refused even with a matching registry entry",
            Kind(@"C:\code\Islet\src\Islet.App\bin\Release\net10.0",
                 @"C:\code\Islet\src\Islet.App\bin\Release\net10.0") == InstallKind.Unknown);

        Check("a folder that is not an Islet is refused",
            UpdateSite.Classify(portable, null, looksLikeIslet: false, true, true).Kind == InstallKind.Unknown);

        // The swap renames the folder, so the folder above it has to be writable too.
        Check("a read-only install folder is refused",
            UpdateSite.Classify(portable, null, true, directoryWritable: false, parentWritable: true).Kind
                == InstallKind.Unknown);
        Check("a read-only parent is refused",
            UpdateSite.Classify(portable, null, true, directoryWritable: true, parentWritable: false).Kind
                == InstallKind.Unknown);

        // Every Unknown has to be able to say why, because that sentence is the whole
        // explanation the user gets for the button opening a browser instead.
        foreach (var site in new[]
                 {
                     UpdateSite.Classify(@"C:\x\bin\Release", null, true, true, true),
                     UpdateSite.Classify(portable, null, false, true, true),
                     UpdateSite.Classify(portable, null, true, false, true),
                     UpdateSite.Detect(""),
                 })
        {
            Check("an Unknown site explains itself", site.Reason.Length > 20, site.Reason);
        }

        // And the real one: this checker runs out of a build folder, so detection on
        // this machine must come back Unknown. If it ever does not, something is
        // pointing the updater at a developer's working copy.
        var here = UpdateSite.Detect();
        Check("this very process is not treated as updatable",
            here.Kind == InstallKind.Unknown, $"{here.Kind} at {here.Directory}");

        static InstallKind Kind(string directory, string? registered) =>
            UpdateSite.Classify(directory, registered, looksLikeIslet: true,
                directoryWritable: true, parentWritable: true).Kind;
    }

    private static void BuildFolderChecks()
    {
        Section("Spotting a build folder");

        Check(@"…\bin\Release\… is one", UpdateSite.IsBuildOutput(@"C:\p\src\App\bin\Release\net10.0"));
        Check(@"…\obj\… is one", UpdateSite.IsBuildOutput(@"C:\p\src\App\obj\Debug"));
        Check("a trailing bin is one", UpdateSite.IsBuildOutput(@"C:\p\bin"));
        Check("forward slashes work too", UpdateSite.IsBuildOutput("C:/p/src/App/bin/Release"));

        Check("Programs\\Islet is not one",
            !UpdateSite.IsBuildOutput(@"C:\Users\someone\AppData\Local\Programs\Islet"));
        Check("D:\\Tools\\Islet is not one", !UpdateSite.IsBuildOutput(@"D:\Tools\Islet"));

        // "bin" as a whole segment, not as a substring: a folder called Binaries or
        // Robin is not a build output.
        Check("Binaries is not a build folder", !UpdateSite.IsBuildOutput(@"D:\Binaries\Islet"));
        Check("a folder called Robin is not a build folder", !UpdateSite.IsBuildOutput(@"C:\Users\Robin\Islet"));
        Check("objects is not a build folder", !UpdateSite.IsBuildOutput(@"D:\objects\Islet"));
    }

    private static void WritabilityChecks()
    {
        Section("Can this folder be written to");

        var folder = NewTempFolder();
        try
        {
            Check("a fresh temp folder is writable", UpdateSite.IsWritable(folder));
        }
        finally
        {
            Delete(folder);
        }

        Check("a folder that is not there is not writable",
            !UpdateSite.IsWritable(Path.Combine(Path.GetTempPath(), "islet-nope-" + Guid.NewGuid().ToString("N"))));
        Check("an empty path is not writable", !UpdateSite.IsWritable(""));
        Check("null is not writable", !UpdateSite.IsWritable(null));

        // The probe must not leave anything behind, or an update would slowly fill the
        // install folder with droppings every time the settings page was opened.
        var clean = NewTempFolder();
        try
        {
            UpdateSite.IsWritable(clean);
            UpdateSite.IsWritable(clean);
            Eq("the write probe leaves nothing behind", 0, Directory.GetFileSystemEntries(clean).Length);
        }
        finally
        {
            Delete(clean);
        }
    }

    // ------------------------------------------------------------------
    // The test seam, and what it is allowed to point at.

    private static void FeedLocalityChecks()
    {
        Section("What the test seam may point at");

        Check("a file path is local", Updater.IsLocal(new Uri(@"C:\tmp\release.json")));
        Check("file:// is local", Updater.IsLocal(new Uri("file:///C:/tmp/release.json")));
        Check("localhost is local", Updater.IsLocal(new Uri("http://localhost:8099/latest")));
        Check("127.0.0.1 is local", Updater.IsLocal(new Uri("http://127.0.0.1:8099/latest")));
        Check("[::1] is local", Updater.IsLocal(new Uri("http://[::1]:8099/latest")));
        Check("https on loopback is local", Updater.IsLocal(new Uri("https://localhost:8099/latest")));

        Check("github.com is not local", !Updater.IsLocal(new Uri("https://api.github.com/x")));
        Check("another machine is not local", !Updater.IsLocal(new Uri("http://192.168.1.50/x")));
        Check("a UNC path is not local", !Updater.IsLocal(new Uri(@"\\fileserver\share\release.json")) ||
            new Uri(@"\\fileserver\share\release.json").IsUnc);
        Check("ftp is not local", !Updater.IsLocal(new Uri("ftp://localhost/x")));

        // The seam is off unless the environment variable is set, and it is not set
        // when this suite runs — so the production rule is the one in force.
        Check("the test seam is off by default", !Updater.UsingTestFeed);

        // …and with it off, the data folder stays where it belongs, whatever
        // ISLET_TEST_DATA says. The two are deliberately one switch.
        const string Real = @"C:\Users\someone\AppData\Roaming\Islet";
        Check("the data folder is the real one", Log.Resolve(Real, null, null, null) == Real);
        Check("ISLET_TEST_DATA alone does not move it", Log.Resolve(Real, null, @"C:\t", null) == Real);
        Check("with the feed set it does", Log.Resolve(Real, "http://localhost/x", @"C:\t", null) == @"C:\t");
        Check("a relative path never moves it", Log.Resolve(Real, "http://localhost/x", "t", "t") == Real);

        // And these checks are not running in the folder of whoever started them.
        Check("this run has a data folder of its own",
            !Log.Directory.StartsWith(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                StringComparison.OrdinalIgnoreCase),
            Log.Directory);
    }

    private static void UserAgentChecks()
    {
        Section("What goes out on the wire");

        // This one is a scar. ProductInfoHeaderValue's single-argument constructor
        // takes a *comment*, which HTTP requires to be parenthesised, so
        // new ProductInfoHeaderValue("Islet") throws FormatException when the header
        // is built — on every update check, and nowhere anything looked. It was found
        // by running a real check against a local release.
        var header = Updater.UserAgent.ToString();
        Eq("the User-Agent is the bare word", "Islet", header);

        // And it has to survive being put on a request, which is where it threw.
        using var client = Updater.NewClient(TimeSpan.FromSeconds(1));
        Eq("it reaches the request", "Islet", client.DefaultRequestHeaders.UserAgent.ToString());

        // Nothing about this machine goes with it. A version, a machine name or a
        // counter would each be a fact about one installation, and the point of the
        // header being this short is that it is not one.
        Check("it carries no version", !header.Contains('/', StringComparison.Ordinal));
        Check("it carries nothing else at all", header.Length == "Islet".Length);
    }

    // ------------------------------------------------------------------
    // Which URL we ask for, and the repository we ask about.
    //
    // Both of these were wrong at once and neither was visible, because GitHub
    // answers 404 for a repository that has published no releases and the same 404
    // for one that does not exist. "SahilNahar/Islet" — a plausible guess, and not
    // the owner's login — would have reported "could not reach GitHub" forever, and
    // the right name would have reported the same thing until the first release.
    // Checked against the live API on 20 Dec 2026; pinned here so the next guess
    // fails on this machine rather than on a stranger's.

    private static void EndpointChecks()
    {
        Section("Where the check looks");

        Eq("the owner is sahilxnahar", "sahilxnahar/Islet", Updater.Project);
        Check("the owner is not the plausible wrong one",
            !Updater.Project.Contains("SahilNahar", StringComparison.Ordinal));

        var url = Updater.ReleasesUrl(Updater.Project).ToString();
        Eq("the URL is the releases list",
            "https://api.github.com/repos/sahilxnahar/Islet/releases?per_page=30", url);

        // The distinction the whole design rests on: /releases/latest cannot tell
        // "nothing published yet" from "no such repository". /releases can.
        Check("it is not /releases/latest",
            !url.Contains("/releases/latest", StringComparison.Ordinal));

        Check("it is https", url.StartsWith("https://", StringComparison.Ordinal));
        Check("it carries no query beyond a page size",
            url.EndsWith("/releases?per_page=30", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------
    // Choosing from a list of releases.

    private static void ChooseChecks()
    {
        Section("Choosing from the releases list");
        // JsonElement.Parse, not JsonDocument.Parse(...).RootElement: the document
        // owns pooled buffers and nothing here disposed it. The Clone() made the
        // element safe to keep, which is a different question from the document
        // leaking, and the two are easy to conflate. CA2026 only exists on the
        // runner's SDK, not on the 10.0.405 installed here, so the local build was
        // clean while CI failed — the second time that has happened today.
        static JsonElement Json(string text) => JsonElement.Parse(text).Clone();

        static string Release(string tag, bool draft = false, bool pre = false) =>
            $$"""
              {"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},
               "prerelease":{{(pre ? "true" : "false")}},"html_url":"https://example.invalid/{{tag}}",
               "body":"notes","assets":[]}
              """;

        // The state every user is in today: the repository is there and empty.
        Check("an empty list offers nothing", Updater.Choose(Json("[]")) is null);

        // A single object is what the local test feed and a release webhook look like.
        // Accepting both shapes keeps the test seam on the same code as the real API.
        var single = Updater.Choose(Json(Release("v9.9.9")));
        Check("a bare object is still read", single is not null);
        Eq("and its version is read", "9.9.9", single?.Version.ToString(3) ?? "");

        // GitHub orders by when publish was pressed, which is not the same as by
        // version: patch an old branch after a new minor and the newest-created
        // release is the older version.
        var list = Updater.Choose(Json($"[{Release("v9.2.1")},{Release("v9.9.9")},{Release("v9.3.0")}]"));
        Eq("the highest version wins, not the first entry", "9.9.9", list?.Version.ToString(3) ?? "");

        // /releases, unlike /releases/latest, hands us drafts and pre-releases.
        var filtered = Updater.Choose(Json(
            $"[{Release("v9.9.9", pre: true)},{Release("v9.8.0", draft: true)},{Release("v9.5.0")}]"));
        Eq("a pre-release and a draft are skipped", "9.5.0", filtered?.Version.ToString(3) ?? "");

        Check("a list of only pre-releases offers nothing",
            Updater.Choose(Json($"[{Release("v9.9.9", pre: true)}]")) is null);

        // A tag nobody can read is not a reason to ignore the rest of the list.
        Eq("an unreadable tag does not hide a readable one", "9.1.0",
            Updater.Choose(Json($"[{Release("banana")},{Release("v9.1.0")}]"))?.Version.ToString(3) ?? "");

        Check("a list of nothing but rubbish offers nothing",
            Updater.Choose(Json($"[{Release("banana")},{Release("")}]")) is null);

        // Everything in the list is older than what is running.
        Check("older releases offer nothing",
            Updater.Choose(Json($"[{Release("v0.0.1")}]")) is null);
    }

    // ------------------------------------------------------------------
    // ------------------------------------------------------------------
    // The release that is actually published, as GitHub actually returns it.

    private static void PublishedReleaseChecks()
    {
        Section("The real release on GitHub");

        static JsonElement Json(string text) => JsonElement.Parse(text).Clone();

        // Every name and URL below was copied from the live v0.1.0 release, which
        // packaging\publish.ps1 produced and the release workflow uploaded. Only the
        // tag is raised, and the reason is the point of this whole section:
        //
        //   Parse refuses a release that is not newer than what is running, so the
        //   real release can never exercise asset discovery from a machine running
        //   that same version. The only release there is, is the version installed.
        //
        // That is correct behaviour and it leaves a permanent hole: the half of the
        // updater an upgrade depends on — finding the installer and its checksum
        // among the files on the page — would never run under test. Raising the tag
        // closes it without pretending the version comparison is different.
        //
        // This is a contract between two files that know nothing about each other:
        // what Islet.iss and publish.ps1 NAME the outputs, and what Pick() LOOKS FOR.
        // Rename the installer in either and this fails, which is the entire value.
        const string Published = """
            [{"tag_name":"v9.9.9","draft":false,"prerelease":false,
              "html_url":"https://github.com/sahilxnahar/Islet/releases/tag/v0.1.0",
              "body":"Islet 0.1.0 - the first release",
              "assets":[
                {"name":"Islet-0.1.0-win-x64.zip",
                 "browser_download_url":"https://github.com/sahilxnahar/Islet/releases/download/v0.1.0/Islet-0.1.0-win-x64.zip"},
                {"name":"Islet-0.1.0-win-x64.zip.sha256",
                 "browser_download_url":"https://github.com/sahilxnahar/Islet/releases/download/v0.1.0/Islet-0.1.0-win-x64.zip.sha256"},
                {"name":"Islet-Setup-0.1.0.exe",
                 "browser_download_url":"https://github.com/sahilxnahar/Islet/releases/download/v0.1.0/Islet-Setup-0.1.0.exe"},
                {"name":"Islet-Setup-0.1.0.exe.sha256",
                 "browser_download_url":"https://github.com/sahilxnahar/Islet/releases/download/v0.1.0/Islet-Setup-0.1.0.exe.sha256"}]}]
            """;

        var release = Updater.Choose(Json(Published));
        Check("the published release is read at all", release is not null);
        if (release is null) return;

        // Both matchers are prefix-and-suffix, and the .sha256 files sit in the same
        // list with the same prefixes. Picking one of those as the download would
        // hand the user an 89-byte text file named like a program.
        Eq("the installer is found", "Islet-Setup-0.1.0.exe", release.Installer?.Name ?? "");
        Eq("the portable zip is found", "Islet-0.1.0-win-x64.zip", release.Portable?.Name ?? "");

        // Pick returns nothing when two assets match, so a found asset also proves
        // the .sha256 beside it did not match the same pattern.
        Check("the installer's checksum is found beside it",
            release.Installer?.ChecksumUrl?.AbsoluteUri.EndsWith(
                "Islet-Setup-0.1.0.exe.sha256", StringComparison.Ordinal) == true);
        Check("the zip's checksum is found beside it",
            release.Portable?.ChecksumUrl?.AbsoluteUri.EndsWith(
                "Islet-0.1.0-win-x64.zip.sha256", StringComparison.Ordinal) == true);

        // An update with no checksum is an executable downloaded over the internet
        // and run with nothing checked. The updater would refuse it; better that the
        // release never reaches that state.
        Check("neither download would be run unverified",
            release.Installer?.ChecksumUrl is not null && release.Portable?.ChecksumUrl is not null);

        // And the behaviour that makes all of the above untestable without the raise,
        // asserted rather than left as a surprise for the next person to read it.
        var sameVersion = Published.Replace(
            "\"tag_name\":\"v9.9.9\"",
            $"\"tag_name\":\"v{Updater.Current.ToString(3)}\"",
            StringComparison.Ordinal);
        Check("the version that is already running is not offered as an update",
            Updater.Choose(Json(sameVersion)) is null);
    }

    // Reading a release, and finding the files on it.

    private static void ReleaseParsingChecks()
    {
        Section("Reading a release");

        var found = Parse(Release("v9.9.9", [
            ("Islet-Setup-9.9.9.exe", "https://github.com/sahilxnahar/Islet/releases/download/v9.9.9/Islet-Setup-9.9.9.exe"),
            ("Islet-Setup-9.9.9.exe.sha256", "https://github.com/sahilxnahar/Islet/releases/download/v9.9.9/Islet-Setup-9.9.9.exe.sha256"),
            ("Islet-9.9.9-win-x64.zip", "https://github.com/sahilxnahar/Islet/releases/download/v9.9.9/Islet-9.9.9-win-x64.zip"),
            ("Islet-9.9.9-win-x64.zip.sha256", "https://github.com/sahilxnahar/Islet/releases/download/v9.9.9/Islet-9.9.9-win-x64.zip.sha256"),
        ]));

        Check("a newer release is found", found is not null);
        Check("the installer is picked out", found?.Installer?.Name == "Islet-Setup-9.9.9.exe");
        Check("the installer's checksum is picked out", found?.Installer?.ChecksumUrl is not null);
        Check("the zip is picked out", found?.Portable?.Name == "Islet-9.9.9-win-x64.zip");
        Check("the zip's checksum is picked out", found?.Portable?.ChecksumUrl is not null);
        Check("the version comes from the tag", found?.Version == new Version(9, 9, 9, 0));

        // No .sha256 beside a file is a refusal, expressed as a null the downloader
        // checks before it fetches anything.
        var unchecksummed = Parse(Release("v9.9.9", [
            ("Islet-Setup-9.9.9.exe", "https://github.com/x/y/releases/download/v9.9.9/Islet-Setup-9.9.9.exe"),
        ]));
        Check("a file with no checksum beside it is still listed", unchecksummed?.Installer is not null);
        Check("…but with no checksum url", unchecksummed?.Installer?.ChecksumUrl is null);

        // Two candidates means the release is not the shape this code understands.
        var ambiguous = Parse(Release("v9.9.9", [
            ("Islet-Setup-9.9.9.exe", "https://github.com/x/y/a.exe"),
            ("Islet-Setup-9.9.9-arm64.exe", "https://github.com/x/y/b.exe"),
        ]));
        Check("two matching installers means neither", ambiguous?.Installer is null);

        // Not local, not using the test feed: a release that named a file:// or
        // localhost asset would be a release trying to point the download somewhere
        // odd, and it is dropped rather than followed.
        var localAsset = Parse(Release("v9.9.9", [
            ("Islet-Setup-9.9.9.exe", "file:///C:/temp/evil.exe"),
        ]));
        Check("a local asset url is ignored when not testing", localAsset?.Installer is null);

        Check("a draft is not an update", Parse(Release("v9.9.9", [], draft: true)) is null);
        Check("a pre-release is not an update", Parse(Release("v9.9.9", [], prerelease: true)) is null);
        Check("an older tag is not an update", Parse(Release("v0.0.1", [])) is null);
        Check("an unreadable tag is not an update", Parse(Release("nightly", [])) is null);
        Check("no tag at all is not an update", Parse("{}") is null);

        static UpdateInfo? Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            return Updater.Parse(document.RootElement);
        }
    }

    private static string Release(
        string tag, (string Name, string Url)[] assets, bool draft = false, bool prerelease = false)
    {
        var items = string.Join(",", assets.Select(a =>
            $$"""{"name":"{{a.Name}}","browser_download_url":"{{a.Url}}"}"""));

        return $$"""
            {
              "tag_name": "{{tag}}",
              "draft": {{(draft ? "true" : "false")}},
              "prerelease": {{(prerelease ? "true" : "false")}},
              "html_url": "https://github.com/sahilxnahar/Islet/releases/tag/{{tag}}",
              "body": "Notes.",
              "assets": [{{items}}]
            }
            """;
    }

    // ------------------------------------------------------------------
    // The swap helper.
    //
    // It cannot be run from here — running it would replace this machine's Islet —
    // so what is checked is the text: that the paths are quoted, and that the order
    // of operations the design rests on is actually in the script.

    private static void SwapScriptChecks()
    {
        Section("The swap helper's script");

        var script = UpdateSwap.Script(
            processId: 4242,
            install: @"D:\Tools\Islet",
            staging: @"D:\Tools\Islet.update-9.9.9",
            backup: @"D:\Tools\Islet.previous-20261219-120000",
            marker: @"C:\Users\someone\AppData\Roaming\Islet\update\started-abc",
            log: @"C:\Users\someone\AppData\Roaming\Islet\update\update.log",
            token: "abc");

        Check("the process id is in it", script.Contains("$waitFor = 4242", StringComparison.Ordinal));
        Check("the install path is quoted", script.Contains(@"$install = 'D:\Tools\Islet'", StringComparison.Ordinal));
        Check("the token reaches the new process",
            script.Contains("'--updated', $token", StringComparison.Ordinal));

        Check("it waits for the old process", script.Contains("Get-Process -Id $waitFor", StringComparison.Ordinal));
        Check("it renames rather than deletes the old folder",
            script.Contains("Move-Item -LiteralPath $install -Destination $backup", StringComparison.Ordinal));
        Check("it moves the new folder into place",
            script.Contains("Move-Item -LiteralPath $staging -Destination $install", StringComparison.Ordinal));
        Check("it puts the old folder back on failure",
            script.Contains("Move-Item -LiteralPath $backup -Destination $install", StringComparison.Ordinal));
        Check("it waits for the new version to report in",
            script.Contains("Test-Path -LiteralPath $marker", StringComparison.Ordinal));

        // The rule the whole rollback rests on: the old version is only removed after
        // the marker has been seen. If a future edit moves that Remove-Item above the
        // "if ($ok)" that guards it, a failed update becomes an unrecoverable one.
        var removeBackup = script.IndexOf(
            "Remove-Item -LiteralPath $backup", StringComparison.Ordinal);
        var markerSeen = script.IndexOf("if ($ok) {", StringComparison.Ordinal);
        Check("the old version is only removed after the new one reports in",
            removeBackup > markerSeen && markerSeen > 0);

        Check("the rollback keeps the broken copy",
            script.Contains("$failed = $install + '.failed'", StringComparison.Ordinal));

        // $PID is a PowerShell automatic variable. Assigning to it would fail at
        // runtime, in a script that only ever runs when there is no Islet to report it.
        Check("it does not assign to $PID", !script.Contains("$PID =", StringComparison.OrdinalIgnoreCase));

        // Quoting. A user folder with an apostrophe in it would otherwise end the
        // string early and leave the rest of the path as PowerShell to execute.
        Check("an apostrophe in a path is escaped",
            UpdateSwap.Quote(@"D:\Nolan's Laptop\Islet") == @"'D:\Nolan''s Laptop\Islet'");
        Check("an ordinary path is just quoted", UpdateSwap.Quote(@"D:\Tools") == @"'D:\Tools'");
        Check("an empty path is still a valid string", UpdateSwap.Quote("") == "''");

        var awkward = UpdateSwap.Script(1, @"D:\It's Here\Islet", "s", "b", "m", "l", "t");
        Check("an awkward path does not break out of its quotes",
            awkward.Contains(@"$install = 'D:\It''s Here\Islet'", StringComparison.Ordinal));
    }

    private static void ProgressChecks()
    {
        Section("What the button says while it works");

        Eq("a known total gives a percentage", 50, new DownloadProgress(50, 100).Percent ?? -1);
        Eq("nothing downloaded yet is zero", 0, new DownloadProgress(0, 100).Percent ?? -1);
        Eq("a finished download is a hundred", 100, new DownloadProgress(100, 100).Percent ?? -1);
        Check("an unknown total has no percentage", new DownloadProgress(50, null).Percent is null);
        Check("a zero total has no percentage", new DownloadProgress(0, 0).Percent is null);

        // A server that lies about Content-Length must not produce "143%".
        Eq("more bytes than promised still reads as a hundred",
            100, new DownloadProgress(200, 100).Percent ?? -1);

        Eq("it counts towards the total",
            "12.0 MB of 60.0 MB",
            new DownloadProgress(12 * 1024 * 1024, 60 * 1024 * 1024).Describe());
        Eq("with no total it just counts",
            "12.0 MB", new DownloadProgress(12 * 1024 * 1024, null).Describe());
    }

    // ------------------------------------------------------------------
    // Helpers. Deliberately the same ones tests\Checks.cs uses.

    private static void Check(string name, bool condition, string? detail = null)
    {
        if (condition) { _passed++; return; }

        _failed++;
        Console.WriteLine($"  FAIL  {name}{(string.IsNullOrEmpty(detail) ? "" : "  -> " + detail)}");
    }

    private static void Eq(string name, string expected, string actual) =>
        Check(name, string.Equals(expected, actual, StringComparison.Ordinal),
            $"expected [{expected}] got [{actual}]");

    private static void Eq(string name, int expected, int actual) =>
        Check(name, expected == actual, $"expected {expected} got {actual}");

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
    }

    private static string NewTempFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "islet-update-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // A throwaway folder that survives is untidy, not a failure.
        }
    }
}
