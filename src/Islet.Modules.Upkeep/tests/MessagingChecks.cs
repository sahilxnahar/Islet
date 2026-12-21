// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;

namespace Islet.Modules.Upkeep.Tests;

/// <summary>
/// Checks for the messaging downloads feature.
///
/// Everything here works on files this file makes, in a throwaway folder under
/// %TEMP%, and nothing here points at a real WhatsApp, Telegram or Signal folder.
/// That is not squeamishness: the thing being tested deletes files, the machine it
/// is being tested on is somebody's own, and a check that proved the sweep works by
/// sweeping their actual messages would have proved it in the one way that is not
/// allowed to fail.
///
/// The awkward cases each have a check because each of them is a way the feature
/// could quietly do the wrong thing: a file dated in the future, a read-only file,
/// a file something else has open, a link pointing out of the folder, a folder with
/// tens of thousands of files in it, and a folder with none.
///
/// The one thing not done without <c>--live</c> is a successful trip to the Recycle
/// Bin, because that leaves something in the Recycle Bin, which is outside the
/// throwaway folder. The refusal path — a locked file that must be left alone and
/// reported rather than deleted another way — runs every time, since it puts
/// nothing anywhere.
/// </summary>
internal static partial class Checks
{
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Local);

    // ---- the rule ----

    private static void MessagingRuleChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Messaging — rules");

        var folder = TelegramFolder("C:\\Downloads\\Telegram Desktop");

        var rule = new RetentionRule
        {
            FolderKey = folder.Key,
            Enabled = true,
            OlderThanDays = 30,
            Kinds = { MediaKind.Video },
        };

        // The boundary, from both sides. A file exactly thirty days old is kept;
        // one a second older goes. This is the check that fails the moment somebody
        // changes the comparison to >=, which is the single most likely edit anyone
        // will ever make to that line.
        Check("a file exactly N days old is kept",
            !rule.Matches(Video(Now.AddDays(-30)), Now));

        Check("a file a second older than N days goes",
            rule.Matches(Video(Now.AddDays(-30).AddSeconds(-1)), Now));

        Check("a file a second younger than N days is kept",
            !rule.Matches(Video(Now.AddDays(-30).AddSeconds(1)), Now));

        Check("a file well over N days goes",
            rule.Matches(Video(Now.AddDays(-400)), Now));

        Check("a file from today is kept",
            !rule.Matches(Video(Now), Now));

        // A clock that was wrong, a camera with no battery, an hour that happened
        // twice: a file dated ahead of now has a negative age, and a rule that
        // treated that as a big number would take the newest thing in the folder.
        Check("a file dated in the future is kept",
            !rule.Matches(Video(Now.AddDays(10)), Now));

        Check("a file dated far in the future is kept",
            !rule.Matches(Video(Now.AddYears(5)), Now));

        Check("a kind the rule does not name is kept",
            !rule.Matches(Image(Now.AddDays(-400)), Now));

        var off = new RetentionRule
        {
            FolderKey = folder.Key,
            Enabled = false,
            OlderThanDays = 30,
            Kinds = { MediaKind.Video },
        };
        Check("a rule that is off takes nothing",
            !off.Matches(Video(Now.AddDays(-400)), Now));

        var noKinds = new RetentionRule { FolderKey = folder.Key, Enabled = true, OlderThanDays = 30 };
        Check("a rule with no kinds ticked takes nothing",
            !noKinds.Matches(Video(Now.AddDays(-400)), Now));

        var tooShort = new RetentionRule
        {
            FolderKey = folder.Key,
            Enabled = true,
            OlderThanDays = 1,
            Kinds = { MediaKind.Video },
        };
        Check("a retention below the floor takes nothing",
            !tooShort.Matches(Video(Now.AddDays(-400)), Now));

        // Kinds, by extension.
        Eq("mp4 is video", MediaKind.Video, Retention.KindOf("a\\b\\clip.mp4"));
        Eq("MOV is video whatever the case", MediaKind.Video, Retention.KindOf("CLIP.MOV"));
        Eq("jpg is an image", MediaKind.Image, Retention.KindOf("photo.jpg"));
        Eq("heic is an image", MediaKind.Image, Retention.KindOf("photo.heic"));
        Eq("opus is audio", MediaKind.Audio, Retention.KindOf("note.opus"));
        Eq("pdf is a document", MediaKind.Document, Retention.KindOf("invoice.pdf"));
        Eq("no extension is other", MediaKind.Other, Retention.KindOf("README"));
        Eq("an unknown extension is other", MediaKind.Other, Retention.KindOf("thing.sqlite3"));

        // The received-file marker, where there is one.
        var whatsapp = WhatsAppFolder("C:\\Users\\x\\Documents\\WhatsApp");
        Check("WhatsApp's own name is recognised",
            Retention.LooksReceived(whatsapp, "C:\\x\\IMG-20240115-WA0007.jpg"));
        Check("WhatsApp video names are recognised",
            Retention.LooksReceived(whatsapp, "C:\\x\\VID-20240115-WA0002.mp4"));
        Check("a file somebody put there themselves is not",
            !Retention.LooksReceived(whatsapp, "C:\\x\\holiday.jpg"));
        Check("Telegram has no marker, so every name passes",
            Retention.LooksReceived(folder, "C:\\x\\holiday.jpg"));
    }

    // ---- which paths may be on the list at all ----

    /// <summary>
    /// The admission rule, which is this feature's substitute for
    /// <c>Allowlist.IsSafeRoot</c> and therefore the thing most worth pinning down.
    ///
    /// Every refusal below is a path a plausible mistake would produce: a combine
    /// on an environment variable that came back empty, a catalogue entry that lost
    /// its last segment, a folder named one level too high.
    /// </summary>
    private static void MessagingAdmissionChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Messaging — which folders may be named");

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        if (string.IsNullOrWhiteSpace(profile)) { Skip("no profile folder to check against"); return; }

        // The real shapes, which have to pass or the feature does nothing.
        Check("a named folder under Downloads is allowed",
            MessagingFolders.IsAdmissible(Path.Combine(profile, "Downloads", "Telegram Desktop")));

        Check("a named folder under Documents is allowed",
            MessagingFolders.IsAdmissible(Path.Combine(profile, "Documents", "WhatsApp")));

        Check("a folder two below a package is allowed",
            MessagingFolders.IsAdmissible(Path.Combine(
                local, "Packages", "5319275A.WhatsAppDesktop_cv1g1gvanyjgm", "LocalCache", "EBWebView")));

        // And the refusals.
        Check("Downloads itself is refused",
            !MessagingFolders.IsAdmissible(Path.Combine(profile, "Downloads")));

        Check("Documents itself is refused",
            !MessagingFolders.IsAdmissible(documents));

        Check("the profile itself is refused",
            !MessagingFolders.IsAdmissible(profile));

        Check("Pictures is refused",
            !MessagingFolders.IsAdmissible(Path.Combine(profile, "Pictures")));

        Check("the Desktop is refused",
            !MessagingFolders.IsAdmissible(Path.Combine(profile, "Desktop")));

        Check("AppData is refused",
            !MessagingFolders.IsAdmissible(Path.Combine(profile, "AppData")));

        Check("Local AppData is refused",
            !MessagingFolders.IsAdmissible(local));

        Check("the Packages folder is refused",
            !MessagingFolders.IsAdmissible(Path.Combine(local, "Packages")));

        Check("a whole package is refused",
            !MessagingFolders.IsAdmissible(Path.Combine(local, "Packages", "SomeApp_abc123")));

        Check("one level inside a package is still refused",
            !MessagingFolders.IsAdmissible(Path.Combine(local, "Packages", "SomeApp_abc123", "LocalState")));

        Check("a drive root is refused", !MessagingFolders.IsAdmissible("C:\\"));
        Check("a shallow path is refused", !MessagingFolders.IsAdmissible("C:\\Users"));
        Check("another account is refused", !MessagingFolders.IsAdmissible("C:\\Users\\someone\\Downloads\\x"));
        Check("Windows is refused", !MessagingFolders.IsAdmissible("C:\\Windows\\Temp\\x"));
        Check("Program Files is refused", !MessagingFolders.IsAdmissible("C:\\Program Files\\App\\Media"));

        Check("a relative path is refused", !MessagingFolders.IsAdmissible("Downloads\\Telegram Desktop"));
        Check("an empty path is refused", !MessagingFolders.IsAdmissible(string.Empty));
        Check("a null path is refused", !MessagingFolders.IsAdmissible(null));
        Check("a path with .. in it is refused",
            !MessagingFolders.IsAdmissible(Path.Combine(profile, "Downloads", "..", "Documents")));

        // The catalogue itself: nothing on it may be unadmissible, and the ones
        // marked as the app's own data must stay that way.
        var catalogue = MessagingFolders.Build();
        Check("the catalogue is not empty", catalogue.Count > 0);

        foreach (var folder in catalogue)
        {
            Check($"the catalogue entry {folder.Key} is admissible",
                MessagingFolders.IsAdmissible(folder.Path));
        }

        Check("Signal's attachment store is never sweepable",
            catalogue.Where(f => f.Key == "signal-attachments").All(f => !f.Sweepable));

        Check("WhatsApp's Store profile is never sweepable",
            catalogue.Where(f => f.Key == "whatsapp-store-cache").All(f => !f.Sweepable));

        Check("every folder that is not sweepable says why",
            catalogue.Where(f => !f.Sweepable).All(f => !string.IsNullOrWhiteSpace(f.NotSweepableReason)));

        Check("every key on the list is distinct",
            catalogue.Select(f => f.Key).Distinct(StringComparer.Ordinal).Count() == catalogue.Count);

        // Saved rules may only ever attach to a sweepable folder.
        var rules = MessagingRules.Load(catalogue);
        Check("only sweepable folders get a rule",
            rules.Keys.All(k => catalogue.Single(f => f.Key == k).Sweepable));
    }

    // ---- the age bands ----

    private static void MessagingBucketChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Messaging — age bands");

        // One file per band, each exactly on a boundary, so the bands and the rules
        // can be shown to agree about which side of a boundary a file sits on.
        var files = new List<MessagingFile>
        {
            Video(Now.AddDays(-7)),    // exactly a week: in the first band
            Video(Now.AddDays(-30)),   // exactly a month: in the second
            Video(Now.AddDays(-90)),   // exactly three months: in the third
            Video(Now.AddDays(-365)),  // exactly a year: in the fourth
            Video(Now.AddDays(-366)),  // over a year: in the fifth
            Video(Now.AddDays(3)),     // dated in the future: its own band
        };

        var buckets = MessagingScanner.Buckets(files, Now);

        Eq("every band with something in it is shown", 6, buckets.Count);
        Eq("a file exactly a week old is in the first band", 1, CountIn(buckets, "In the last week"));
        Eq("a file exactly a month old is in the second", 1, CountIn(buckets, "A week to a month old"));
        Eq("a file exactly three months old is in the third", 1, CountIn(buckets, "One to three months old"));
        Eq("a file exactly a year old is in the fourth", 1, CountIn(buckets, "Three months to a year old"));
        Eq("a file older than a year is in the fifth", 1, CountIn(buckets, "Over a year old"));
        Eq("a file dated in the future gets its own band", 1, CountIn(buckets, "Dated in the future"));

        Check("an empty band is not shown",
            MessagingScanner.Buckets(new[] { Video(Now.AddDays(-1)) }, Now).Count == 1);

        Check("no files, no bands", MessagingScanner.Buckets([], Now).Count == 0);

        // The bands and the rule have to agree, or the page shows a file in a band
        // that the rule with the same number will not take.
        var older = MessagingScanner.OlderThan(files, 30, Now);
        Eq("older than thirty days counts the same files the rule would", 3, older.Files);

        var rule = new RetentionRule
        {
            FolderKey = "k",
            Enabled = true,
            OlderThanDays = 30,
            Kinds = { MediaKind.Video },
        };
        Eq("and the rule agrees with it", 3, files.Count(f => rule.Matches(f, Now)));
    }

    // ---- the refusals ----

    private static void MessagingRefusalChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Messaging — refusals");

        var scratch = NewScratch();

        try
        {
            var root = Allowlist.Resolve(scratch);
            if (root is null) { Skip("could not resolve the scratch folder"); return; }

            var folder = TelegramFolder(root);

            var plain = Path.Combine(root, "clip.mp4");
            File.WriteAllText(plain, "x");

            Eq("an ordinary old file is not refused",
                SkipReason.None,
                Retention.Refuse(folder, root, Stat(plain, Now.AddDays(-400))));

            // Read-only. Somebody set that bit; the Recycle Bin would take the file
            // without complaint, which is precisely why the refusal has to be ours.
            var readOnly = Path.Combine(root, "readonly.mp4");
            File.WriteAllText(readOnly, "x");
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);

            Eq("a read-only file is refused",
                SkipReason.ReadOnly,
                Retention.Refuse(folder, root, Stat(readOnly, Now.AddDays(-400))));

            File.SetAttributes(readOnly, FileAttributes.Normal);

            var hidden = Path.Combine(root, "hidden.mp4");
            File.WriteAllText(hidden, "x");
            File.SetAttributes(hidden, FileAttributes.Hidden);

            Eq("a hidden file is refused",
                SkipReason.Hidden,
                Retention.Refuse(folder, root, Stat(hidden, Now.AddDays(-400))));

            File.SetAttributes(hidden, FileAttributes.Normal);

            // A path that is simply somewhere else. This is the check that would
            // catch a plan built against one folder being handed to another.
            var outside = Path.Combine(Path.GetTempPath(), "islet-not-in-the-folder.mp4");
            Eq("a file outside the folder is refused",
                SkipReason.Escapes,
                Retention.Refuse(
                    folder,
                    root,
                    new MessagingFile(outside, 1, Now.AddDays(-400), MediaKind.Video, FileAttributes.Normal)));

            // The attribute on its own is enough, whatever the path says.
            Eq("anything carrying the link attribute is refused",
                SkipReason.Reparse,
                Retention.Refuse(
                    folder,
                    root,
                    new MessagingFile(plain, 1, Now.AddDays(-400), MediaKind.Video,
                        FileAttributes.Normal | FileAttributes.ReparsePoint)));

            // And a real one, made on this machine, pointing at a real file outside
            // the folder. Both locks are exercised: the link is refused for being a
            // link, and the thing it points at is somewhere this sweep may not go.
            var elsewhere = NewScratch();
            try
            {
                var target = Path.Combine(elsewhere, "somebody-elses.mp4");
                File.WriteAllText(target, "precious");

                var link = Path.Combine(root, "looks-like-a-clip.mp4");
                if (TryMakeFileLink(link, target))
                {
                    var stat = Stat(link, Now.AddDays(-400));

                    Check("a symlink out of the folder is refused",
                        Retention.Refuse(folder, root, stat) != SkipReason.None);

                    var rule = new RetentionRule
                    {
                        FolderKey = folder.Key,
                        Enabled = true,
                        OlderThanDays = 30,
                        Kinds = { MediaKind.Video },
                    };

                    var plan = Retention.Plan(folder, root, [stat], rule, Now);

                    Eq("and it never reaches the removal list", 0, plan.Removing.Count);
                    Eq("it is reported as left alone instead", 1, plan.Skipping.Count);

                    // A sweep handed that plan must leave the target where it is.
                    var outcome = MessagingSweeper.Sweep(plan, root);
                    Eq("sweeping it removes nothing", 0, outcome.Removed.Count);
                    Check("and the file it pointed at is still there", File.Exists(target));
                }
                else
                {
                    Skip("a file symlink out of the folder (needs developer mode or administrator)");
                }

                // The same escape by the other door, and this one needs no special
                // privilege, so it runs everywhere. A junction inside the folder
                // makes somebody else's file look like it lives here: the path
                // reads as being inside the downloads folder and resolves to a
                // file that is not. The file itself carries no link attribute —
                // the folder above it does — so only the resolve-then-compare
                // catches it, which is exactly why the check is written that way.
                var junction = Path.Combine(root, "linked");
                if (TryMakeLink(junction, elsewhere))
                {
                    try
                    {
                        var viaJunction = Path.Combine(junction, "somebody-elses.mp4");

                        Check("a file reached through a junction looks like it is inside the folder",
                            viaJunction.StartsWith(root, StringComparison.OrdinalIgnoreCase));

                        Check("and it really is there to be read",
                            File.Exists(viaJunction));

                        var stat = new MessagingFile(
                            viaJunction, 8, Now.AddDays(-400), MediaKind.Video, FileAttributes.Normal);

                        Eq("but it is refused for leading outside the folder",
                            SkipReason.Escapes,
                            Retention.Refuse(folder, root, stat));

                        var junctionRule = new RetentionRule
                        {
                            FolderKey = folder.Key,
                            Enabled = true,
                            OlderThanDays = 30,
                            Kinds = { MediaKind.Video },
                        };

                        var junctionPlan = Retention.Plan(folder, root, [stat], junctionRule, Now);
                        Eq("it never reaches the removal list", 0, junctionPlan.Removing.Count);
                        Eq("and is reported as left alone", 1, junctionPlan.Skipping.Count);

                        var junctionOutcome = MessagingSweeper.Sweep(junctionPlan, root);
                        Eq("sweeping that plan removes nothing", 0, junctionOutcome.Removed.Count);
                        Check("and the file on the other side is still there", File.Exists(target));
                    }
                    finally { try { Directory.Delete(junction); } catch (IOException) { } }
                }
                else
                {
                    Skip("an escape through a junction (mklink refused)");
                }
            }
            finally { RemoveScratch(elsewhere); }

            // A folder the catalogue marks as the app's own data gets an empty plan
            // whatever the rule says, and a sweep of it is blocked outright.
            var store = new MessagingFolder
            {
                Key = "signal-attachments",
                App = MessagingApp.Signal,
                Label = "Signal — attachment store",
                Path = root,
                Evidence = PathEvidence.Documented,
                Sweepable = false,
                Why = "test",
            };

            var onRule = new RetentionRule
            {
                FolderKey = store.Key,
                Enabled = true,
                OlderThanDays = 30,
                Kinds = { MediaKind.Video },
            };

            var storePlan = Retention.Plan(store, root, [Stat(plain, Now.AddDays(-400))], onRule, Now);
            Eq("an app's own store yields an empty plan however the rule is set", 0, storePlan.Removing.Count);

            // And the sweep refuses it a second time, from a plan built by hand as
            // though the first lock had failed.
            var forced = new RetentionPlan { Folder = store };
            forced.Removing.Add(Stat(plain, Now.AddDays(-400)));

            var blocked = MessagingSweeper.Sweep(forced, root);
            Check("and a sweep of it is blocked outright", blocked.Blocked);
            Eq("with nothing removed", 0, blocked.Removed.Count);
            Check("and the file is still there", File.Exists(plain));

            // No root, no sweep. A plan with nothing to compare paths against is a
            // plan that cannot prove its files are where it thinks they are.
            var rootless = new RetentionPlan { Folder = folder };
            rootless.Removing.Add(Stat(plain, Now.AddDays(-400)));

            var noRoot = MessagingSweeper.Sweep(rootless, null);
            Check("a sweep with no resolved root is blocked", noRoot.Blocked);
            Check("and leaves the file alone", File.Exists(plain));
        }
        finally { RemoveScratch(scratch); }
    }

    // ---- the walk ----

    private static void MessagingScanChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Messaging — measuring");

        // A folder that is not there is the normal case, not an error.
        var missing = new MessagingFolder
        {
            Key = "missing",
            App = MessagingApp.Telegram,
            Label = "Not installed",
            Path = Path.Combine(Path.GetTempPath(), "islet-no-such-folder-" + Guid.NewGuid().ToString("N")),
            Evidence = PathEvidence.Documented,
            Why = "test",
        };

        var absent = MessagingScanner.Measure(missing);
        Check("a folder that is not there is not an error", !absent.Exists);
        Eq("and holds nothing", 0, absent.Count);
        Eq("and measures nothing", 0L, absent.Bytes);

        var scratch = NewScratch();

        try
        {
            // An empty folder.
            var empty = MessagingScanner.Measure(TelegramFolder(scratch));
            Check("an empty folder exists", empty.Exists);
            Eq("and holds nothing", 0, empty.Count);

            // Files, in subfolders, of several kinds.
            File.WriteAllText(Path.Combine(scratch, "a.mp4"), new string('x', 100));
            File.WriteAllText(Path.Combine(scratch, "b.jpg"), new string('x', 50));
            Directory.CreateDirectory(Path.Combine(scratch, "inner"));
            File.WriteAllText(Path.Combine(scratch, "inner", "c.pdf"), new string('x', 25));

            var scan = MessagingScanner.Measure(TelegramFolder(scratch));
            Eq("every file is found, including the ones in subfolders", 3, scan.Count);
            Eq("and the bytes add up", 175L, scan.Bytes);
            Eq("video is counted as video", 1, scan.CountOf(MediaKind.Video));
            Eq("images as images", 1, scan.CountOf(MediaKind.Image));
            Eq("documents as documents", 1, scan.CountOf(MediaKind.Document));
            Check("the folder's real path is worked out", scan.ResolvedRoot is not null);

            // A junction inside the folder pointing somewhere else. Its contents
            // must not appear in the listing: a preview that showed somebody's
            // photo library because a link happened to be there is the failure this
            // feature is most afraid of.
            var elsewhere = NewScratch();
            try
            {
                File.WriteAllText(Path.Combine(elsewhere, "not-ours-1.mp4"), "x");
                File.WriteAllText(Path.Combine(elsewhere, "not-ours-2.mp4"), "x");

                var junction = Path.Combine(scratch, "linked");
                if (TryMakeLink(junction, elsewhere))
                {
                    var linked = MessagingScanner.Measure(TelegramFolder(scratch));
                    Eq("a junction inside the folder is not followed", 3, linked.Count);
                    Check("and is counted as stepped over", linked.LinksSkipped > 0);

                    foreach (var file in linked.Files)
                    {
                        Check("nothing from behind the junction is listed",
                            !file.Path.Contains("not-ours", StringComparison.OrdinalIgnoreCase));
                    }

                    Directory.Delete(junction);
                }
                else
                {
                    Skip("could not make a junction — mklink refused");
                }

                // The folder itself being a link is a refusal, not a redirection to
                // follow.
                var linkedRoot = Path.Combine(Path.GetTempPath(), "islet-linked-root-" + Guid.NewGuid().ToString("N"));
                if (TryMakeLink(linkedRoot, elsewhere))
                {
                    try
                    {
                        var viaLink = MessagingScanner.Measure(TelegramFolder(linkedRoot));
                        Eq("a folder that is itself a link is not walked", 0, viaLink.Count);
                        Check("and says so", viaLink.LinksSkipped > 0);
                    }
                    finally { try { Directory.Delete(linkedRoot); } catch (IOException) { } }
                }
                else
                {
                    Skip("could not make a junction for the root check");
                }
            }
            finally { RemoveScratch(elsewhere); }
        }
        finally { RemoveScratch(scratch); }

        MessagingBigFolderCheck();
    }

    /// <summary>
    /// Tens of thousands of files in one folder, which is what a few years of a
    /// busy group chat actually looks like. The point is that the walk finishes,
    /// gets the count right, and does not fall over enumerating a folder Explorer
    /// itself struggles with.
    /// </summary>
    private static void MessagingBigFolderCheck()
    {
        const int Many = 20_000;

        var scratch = NewScratch();

        try
        {
            var buffer = new byte[16];

            for (var i = 0; i < Many; i++)
            {
                File.WriteAllBytes(
                    Path.Combine(scratch, string.Create(CultureInfo.InvariantCulture, $"clip-{i:D6}.mp4")),
                    buffer);
            }

            var scan = MessagingScanner.Measure(TelegramFolder(scratch));

            Eq($"a folder with {Many:N0} files in it is walked completely", Many, scan.Count);
            Eq("and the bytes add up", (long)Many * buffer.Length, scan.Bytes);
            Check("and it is not reported as truncated", !scan.Truncated);

            // And a rule over that many files gives an answer in one pass.
            var rule = new RetentionRule
            {
                FolderKey = "telegram-downloads",
                Enabled = true,
                OlderThanDays = 30,
                Kinds = { MediaKind.Video },
            };

            var plan = Retention.Plan(
                TelegramFolder(scratch),
                Allowlist.Resolve(scratch) ?? scratch,
                scan.Files,
                rule,
                DateTime.Now);

            Eq("and nothing written a moment ago is old enough to go", 0, plan.Removing.Count);
        }
        catch (IOException ex)
        {
            Skip($"could not make {Many:N0} files: {ex.Message}");
        }
        finally { RemoveScratch(scratch); }
    }

    // ---- the sweep ----

    private static void MessagingSweepChecks()
    {
        Console.WriteLine();
        Console.WriteLine("Messaging — removing");

        var scratch = NewScratch();

        try
        {
            var root = Allowlist.Resolve(scratch);
            if (root is null) { Skip("could not resolve the scratch folder"); return; }

            var folder = TelegramFolder(root);

            // A file something else has open. The shell will not take it, and the
            // whole point of this check is what happens next: it must stay where it
            // is, be reported as left alone, and on no account be deleted by some
            // other route because the first one did not work.
            var locked = Path.Combine(root, "locked.mp4");
            File.WriteAllText(locked, "still in use");

            using (var hold = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var plan = new RetentionPlan { Folder = folder };
                plan.Removing.Add(Stat(locked, Now.AddDays(-400)));

                var outcome = MessagingSweeper.Sweep(plan, root);

                Check("a locked file is still there afterwards", File.Exists(locked));
                Eq("it is not counted as removed", 0, outcome.Removed.Count);
                Eq("no bytes are claimed as freed", 0L, outcome.BytesRemoved);
                Eq("it is reported as left alone", 1, outcome.Skipped.Count);
                Check("with a reason that says the shell would not take it",
                    outcome.Skipped[0].Reason is SkipReason.Refused);

                // The file still opens and still reads. If anything had reached for
                // File.Delete as a fallback, this would be the line that said so.
                hold.Seek(0, SeekOrigin.Begin);
                using var reader = new StreamReader(hold, leaveOpen: true);
                Check("and its contents are untouched", reader.ReadToEnd() == "still in use");
            }

            File.Delete(locked);

            // A read-only file is refused before the shell ever sees it, and the
            // read-only bit is left as it was rather than cleared to get at the file.
            var readOnly = Path.Combine(root, "readonly.mp4");
            File.WriteAllText(readOnly, "x");
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);

            try
            {
                var plan = new RetentionPlan { Folder = folder };
                plan.Removing.Add(Stat(readOnly, Now.AddDays(-400)));

                var outcome = MessagingSweeper.Sweep(plan, root);

                Check("a read-only file is still there afterwards", File.Exists(readOnly));
                Eq("it is not counted as removed", 0, outcome.Removed.Count);
                Eq("it is reported as left alone", 1, outcome.Skipped.Count);
                Eq("because it is read-only", SkipReason.ReadOnly, outcome.Skipped[0].Reason);
                Check("and the read-only bit was not cleared to get at it",
                    (File.GetAttributes(readOnly) & FileAttributes.ReadOnly) != 0);
            }
            finally
            {
                File.SetAttributes(readOnly, FileAttributes.Normal);
                File.Delete(readOnly);
            }

            // A file that went away between the plan and the sweep is neither an
            // error nor a removal — it was not ours to count.
            var vanished = new RetentionPlan { Folder = folder };
            vanished.Removing.Add(new MessagingFile(
                Path.Combine(root, "never-existed.mp4"), 999, Now.AddDays(-400), MediaKind.Video, FileAttributes.Normal));

            var gone = MessagingSweeper.Sweep(vanished, root);
            Eq("a file that has already gone is not counted as removed", 0, gone.Removed.Count);
            Eq("and not counted as skipped either", 0, gone.Skipped.Count);

            // The whole way through, with real files, only when asked. This is the
            // one check that puts something in the Recycle Bin.
            if (_live) MessagingLiveSweep(folder, root);
            else Skip("the end-to-end sweep into the Recycle Bin (needs --live)");
        }
        finally { RemoveScratch(scratch); }
    }

    /// <summary>
    /// The removal path from end to end, against files this check made a moment
    /// ago. Leaves three small files in the Recycle Bin, which is why it is behind
    /// <c>--live</c>.
    /// </summary>
    private static void MessagingLiveSweep(MessagingFolder folder, string root)
    {
        var old = new List<string>();

        for (var i = 0; i < 3; i++)
        {
            var path = Path.Combine(root, string.Create(CultureInfo.InvariantCulture, $"islet-check-old-{i}.mp4"));
            File.WriteAllText(path, new string('x', 64));
            File.SetLastWriteTime(path, DateTime.Now.AddDays(-400));
            File.SetCreationTime(path, DateTime.Now.AddDays(-400));
            old.Add(path);
        }

        var young = Path.Combine(root, "islet-check-new.mp4");
        File.WriteAllText(young, "x");

        var scan = MessagingScanner.Measure(folder);

        var rule = new RetentionRule
        {
            FolderKey = folder.Key,
            Enabled = true,
            OlderThanDays = 30,
            Kinds = { MediaKind.Video },
        };

        var plan = Retention.Plan(folder, root, scan.Files, rule, DateTime.Now);

        Eq("live: the plan takes the three old files", 3, plan.Removing.Count);

        var outcome = MessagingSweeper.Sweep(plan, root);

        Eq("live: three files went to the Recycle Bin", 3, outcome.Removed.Count);
        Eq("live: nothing was left behind", 0, outcome.Skipped.Count);
        Eq("live: the bytes freed are the bytes of those three", 192L, outcome.BytesRemoved);

        foreach (var path in old) Check("live: it really is gone from the disk", !File.Exists(path));

        Check("live: the file that was too young is untouched", File.Exists(young));

        Console.WriteLine("        (three small files were put in the Recycle Bin; you can empty or restore them)");
    }

    // ---- helpers ----

    private static MessagingFolder TelegramFolder(string path) => new()
    {
        Key = "telegram-downloads",
        App = MessagingApp.Telegram,
        Label = "Telegram Desktop — downloads",
        Path = path,
        Evidence = PathEvidence.Documented,
        Why = "test",
    };

    private static MessagingFolder WhatsAppFolder(string path) => new()
    {
        Key = "whatsapp-documents",
        App = MessagingApp.WhatsApp,
        Label = "WhatsApp Desktop — saved media",
        Path = path,
        Evidence = PathEvidence.Documented,
        Why = "test",
    };

    private static MessagingFile Video(DateTime stamp) =>
        new("C:\\Downloads\\Telegram Desktop\\clip.mp4", 1024, stamp, MediaKind.Video, FileAttributes.Normal);

    private static MessagingFile Image(DateTime stamp) =>
        new("C:\\Downloads\\Telegram Desktop\\photo.jpg", 1024, stamp, MediaKind.Image, FileAttributes.Normal);

    /// <summary>A real file on disk, described as though it were that old.</summary>
    private static MessagingFile Stat(string path, DateTime stamp)
    {
        var info = new FileInfo(path);
        return new MessagingFile(
            info.FullName,
            info.Exists ? info.Length : 0,
            stamp,
            Retention.KindOf(path),
            info.Exists ? info.Attributes : FileAttributes.Normal);
    }

    private static int CountIn(IReadOnlyList<AgeBucket> buckets, string label)
    {
        foreach (var bucket in buckets)
        {
            if (string.Equals(bucket.Label, label, StringComparison.Ordinal)) return bucket.Files;
        }

        return 0;
    }

    private static string NewScratch()
    {
        var path = Path.Combine(Path.GetTempPath(), "islet-messaging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void RemoveScratch(string path)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>A file symlink, if this machine will make one. It usually will not without developer mode.</summary>
    private static bool TryMakeFileLink(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return File.Exists(link);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}
