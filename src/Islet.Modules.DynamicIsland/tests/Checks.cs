// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.DynamicIsland.Tests;

/// <summary>
/// Headless checks for the things the island notices on its own.
///
/// Same shape as tests\Checks.cs in Islet.Core, Islet.Modules.Display and
/// Islet.Modules.Watch: a console program, no framework, no packages. Nothing here
/// opens a window, downloads anything, walks the device list, writes to %APPDATA% or
/// goes near the network. The settings round trip works inside a throwaway folder
/// under %TEMP% and deletes it again. Safe to run while Islet is live.
///
/// What it is for is the two decisions, because both of them are wrong in ways
/// nobody notices until it matters. A completion rule that is slightly too eager
/// announces a half-written file, which looks exactly like a correct announcement
/// until somebody clicks it. A warning rule that re-arms on its own noise tells you
/// about your mouse nine times in an hour, which looks like a working feature for
/// the first two. Neither can be found by downloading one file and looking at the
/// island — and neither needs a real file or a real device to find here, because
/// both are state machines over snapshots and the snapshots can be typed out.
///
/// The one thing that genuinely cannot be checked here is whether
/// DEVPKEY_Device_BatteryLevel returns anything on a given machine. That was
/// answered by running against the real device list; the answer, and the two APIs
/// that returned nothing, are in this module's README.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        PartialNameChecks();
        SettleChecks();
        ExclusiveOpenChecks();
        RenameChecks();
        BaselineChecks();
        SizeFormatChecks();
        WarnOnceChecks();
        ReArmChecks();
        UnpluggedChecks();
        LedgerChecks();
        OptionsChecks();
        TimelineChecks();
        ProgressTextChecks();
        LoudnessChecks();
        BarChecks();
        ListeningChecks();
        TimerChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------
    // When a file counts as finished.

    private static void PartialNameChecks()
    {
        Section("Names that mean 'still being written'");

        True("Chromium .crdownload", DownloadDetector.IsPartial(@"C:\d\holiday.zip.crdownload"));
        True("Chromium's unconfirmed name", DownloadDetector.IsPartial(@"C:\d\Unconfirmed 418312.crdownload"));
        True("Firefox .part", DownloadDetector.IsPartial(@"C:\d\installer.exe.part"));
        True("pre-Chromium Edge .partial", DownloadDetector.IsPartial(@"C:\d\report.pdf.partial"));
        True("Opera .opdownload", DownloadDetector.IsPartial(@"C:\d\film.mkv.opdownload"));
        True("a plain .tmp", DownloadDetector.IsPartial(@"C:\d\x.tmp"));
        True("case does not matter", DownloadDetector.IsPartial(@"C:\d\x.CRDOWNLOAD"));
        True("a hidden working file", DownloadDetector.IsPartial(@"C:\d\.anything"));
        True("an office lock file", DownloadDetector.IsPartial(@"C:\d\~$notes.docx"));

        False("a real zip", DownloadDetector.IsPartial(@"C:\d\holiday.zip"));
        False("a real installer", DownloadDetector.IsPartial(@"C:\d\installer.exe"));
        False("a file with no extension at all", DownloadDetector.IsPartial(@"C:\d\LICENSE"));

        // The marker has to be the LAST extension. A file somebody genuinely named
        // this way is a real file and announcing it is right.
        False("a marker in the middle of the name", DownloadDetector.IsPartial(@"C:\d\report.crdownload.pdf"));
    }

    private static void SettleChecks()
    {
        Section("A file has to stop growing before it is finished");

        var detector = new DownloadDetector(TimeSpan.FromSeconds(2));
        var t = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

        detector.Seed([]);

        var growing = File(@"C:\d\big.iso", 1_000, t);
        Eq("first sight announces nothing", 0, detector.Examine([growing], t, Always).Count);

        // Still growing, twenty seconds in: long past the settle period, and still
        // nothing, because the settle clock restarts from every change.
        for (var i = 1; i <= 10; i++)
        {
            var later = t.AddSeconds(i * 2);
            var bigger = File(@"C:\d\big.iso", 1_000 + (i * 50_000), later);
            Eq($"growing at +{i * 2}s announces nothing", 0, detector.Examine([bigger], later, Always).Count);
        }

        // It stops. The pass that first sees the final size is the one that starts
        // the settle clock, and the announcement comes a settle period after that —
        // so the last write and the announcement are three passes apart, not one.
        var done = File(@"C:\d\big.iso", 520_000, t.AddSeconds(21));
        Eq("the pass that first sees the final size is too early", 0, detector.Examine([done], t.AddSeconds(22), Always).Count);
        Eq("one second later is still too early", 0, detector.Examine([done], t.AddSeconds(23), Always).Count);

        var finished = detector.Examine([done], t.AddSeconds(24), Always);
        Eq("a full settle period later it is finished", 1, finished.Count);
        Eq("and it is the right file", @"C:\d\big.iso", finished.Count > 0 ? finished[0].Path : "");

        Eq("announced once, not twice", 0, detector.Examine([done], t.AddSeconds(30), Always).Count);
        Eq("nor on any later pass", 0, detector.Examine([done], t.AddSeconds(300), Always).Count);
    }

    private static void ExclusiveOpenChecks()
    {
        Section("A file nobody else has open");

        var detector = new DownloadDetector(TimeSpan.FromSeconds(2));
        var t = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);
        detector.Seed([]);

        // A stalled download: the size is not moving, and the browser still has it.
        // This is the case that size settling alone gets wrong.
        var stalled = File(@"C:\d\paused.bin", 4_096, t);
        detector.Examine([stalled], t, Never);
        Eq("settled but locked is not finished", 0, detector.Examine([stalled], t.AddSeconds(5), Never).Count);
        Eq("still not, a minute later", 0, detector.Examine([stalled], t.AddSeconds(65), Never).Count);

        // The browser lets go. Nothing had to re-arm: the next pass simply finds it
        // settled and unlocked.
        Eq("finished the pass after the handle goes", 1, detector.Examine([stalled], t.AddSeconds(70), Always).Count);

        // And the other order: unlocked between chunks, but not settled. A browser
        // closing and reopening its handle must not be enough on its own.
        var detector2 = new DownloadDetector(TimeSpan.FromSeconds(2));
        detector2.Seed([]);
        detector2.Examine([File(@"C:\d\chunky.bin", 1_000, t)], t, Always);
        Eq("unlocked but still growing is not finished",
            0, detector2.Examine([File(@"C:\d\chunky.bin", 2_000, t.AddSeconds(3))], t.AddSeconds(3), Always).Count);
    }

    private static void RenameChecks()
    {
        Section("The Chromium rename at the end of a download");

        var detector = new DownloadDetector(TimeSpan.FromSeconds(2));
        var t = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);
        detector.Seed([]);

        // Chrome writes holiday.zip.crdownload, growing.
        for (var i = 0; i < 5; i++)
        {
            var at = t.AddSeconds(i * 2);
            var partial = File(@"C:\d\holiday.zip.crdownload", 10_000 * (i + 1), at);
            Eq($"the .crdownload is never announced ({i})", 0, detector.Examine([partial], at, Always).Count);
        }

        True("and the folder counts as busy while it is there", detector.Busy);

        // Then it renames. The final name is a file nobody has seen before, and it is
        // already complete — so it settles on the next pass and goes out.
        var final = File(@"C:\d\holiday.zip", 50_000, t.AddSeconds(10));
        Eq("the renamed file is not announced instantly", 0, detector.Examine([final], t.AddSeconds(10), Always).Count);

        var finished = detector.Examine([final], t.AddSeconds(13), Always);
        Eq("it is announced a settle period later", 1, finished.Count);
        Eq("under its real name", @"C:\d\holiday.zip", finished.Count > 0 ? finished[0].Path : "");
        Eq("with its real size", 50_000L, finished.Count > 0 ? finished[0].Length : 0);

        False("and the folder is quiet again", detector.Busy);
    }

    private static void BaselineChecks()
    {
        Section("Nothing that was already there");

        var detector = new DownloadDetector(TimeSpan.FromSeconds(2));
        var t = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

        var old1 = File(@"C:\d\last-year.pdf", 900, t.AddYears(-1));
        var old2 = File(@"C:\d\also-old.zip", 900, t.AddYears(-1));
        detector.Seed([old1, old2]);

        detector.Examine([old1, old2], t, Always);
        Eq("a year of downloads is not replayed", 0, detector.Examine([old1, old2], t.AddSeconds(60), Always).Count);

        // Deleted and downloaded again is a new arrival, and should be said so: the
        // alternative is silently swallowing the second copy.
        detector.Examine([old2], t.AddSeconds(70), Always);
        detector.Examine([old2, old1], t.AddSeconds(80), Always);
        Eq("but the same name, downloaded again, is new",
            1, detector.Examine([old2, old1], t.AddSeconds(83), Always).Count);
    }

    private static void SizeFormatChecks()
    {
        Section("Sizes somebody can read at a glance");

        Eq("bytes", "900 bytes", DownloadWatcher.Describe(900));
        Eq("a kilobyte", "1.0 KB", DownloadWatcher.Describe(1024));
        Eq("a few hundred kilobytes", "500 KB", DownloadWatcher.Describe(512_000));
        Eq("a megabyte and a half", "1.5 MB", DownloadWatcher.Describe(1_572_864));
        Eq("a gigabyte and a half", "1.5 GB", DownloadWatcher.Describe(1_610_612_736L));
        Eq("nothing at all", "0 bytes", DownloadWatcher.Describe(0));
    }

    // ------------------------------------------------------------------
    // When a device is worth saying something about.

    private static void WarnOnceChecks()
    {
        Section("Once per device per discharge, not once per poll");

        var warner = new BatteryWarner(20);
        var mouse = new DeviceBattery("HID\\MOUSE", "Arc Mouse", 18);

        Eq("first sight never warns", 0, warner.Examine([mouse]).Count);

        var warned = warner.Examine([mouse]);
        Eq("the second low poll warns", 1, warned.Count);
        Eq("about the right device", "Arc Mouse", warned.Count > 0 ? warned[0].Name : "");

        Eq("the third does not", 0, warner.Examine([mouse]).Count);
        Eq("nor the fourth", 0, warner.Examine([mouse]).Count);
        Eq("nor one at a lower level still",
            0, warner.Examine([mouse with { Percent = 4 }]).Count);
        Eq("nor one at zero", 0, warner.Examine([mouse with { Percent = 0 }]).Count);

        // A single low reading between healthy ones is a driver being odd, not a
        // battery going flat.
        var warner2 = new BatteryWarner(20);
        warner2.Examine([mouse with { Percent = 80 }]);
        Eq("one stray low reading warns nobody",
            0, warner2.Examine([mouse with { Percent = 2 }]).Count);
        Eq("and the healthy reading after it does not either",
            0, warner2.Examine([mouse with { Percent = 80 }]).Count);
    }

    private static void ReArmChecks()
    {
        Section("Re-arming takes a real charge, not a wobble");

        var warner = new BatteryWarner(20);
        var pad = new DeviceBattery("BTH\\PAD", "Controller", 15);

        warner.Examine([pad]);
        Eq("warned once", 1, warner.Examine([pad]).Count);

        // Sitting on the threshold, wobbling. This is the pattern that turns a
        // useful warning into something people switch off.
        for (var percent = 19; percent <= 29; percent++)
        {
            Eq($"{percent}% does not re-arm", 0, warner.Examine([pad with { Percent = percent }]).Count);
        }

        // Threshold plus the margin. Now it has genuinely been charged.
        Eq("30% re-arms silently", 0, warner.Examine([pad with { Percent = 30 }]).Count);
        Eq("still silent while healthy", 0, warner.Examine([pad with { Percent = 90 }]).Count);

        warner.Examine([pad with { Percent = 19 }]);
        Eq("and warns again on the next discharge",
            1, warner.Examine([pad with { Percent = 18 }]).Count);
    }

    private static void UnpluggedChecks()
    {
        Section("Never for something that has just been unplugged");

        var warner = new BatteryWarner(20);
        var dongle = new DeviceBattery("USB\\DONGLE", "Wireless Keyboard", 12);

        // Seen once, then gone. The second poll — the one that would have warned —
        // never happens, because the device is not in the list.
        warner.Examine([dongle]);
        Eq("an absent device warns about nothing", 0, warner.Examine([]).Count);
        Eq("nor on the poll after that", 0, warner.Examine([]).Count);

        // It comes back, still low. It has to earn its two consecutive polls again.
        Eq("coming back does not warn immediately", 0, warner.Examine([dongle]).Count);
        Eq("it warns on its second poll back", 1, warner.Examine([dongle]).Count);

        // One missed poll is a Bluetooth device blinking, not a device that has gone:
        // the latch has to survive it, or every blip warns again.
        var warner2 = new BatteryWarner(20);
        var buds = new DeviceBattery("BTHLE\\BUDS", "Earbuds", 10);
        warner2.Examine([buds]);
        Eq("warned", 1, warner2.Examine([buds]).Count);
        warner2.Examine([]);
        Eq("one blink does not reset the latch", 0, warner2.Examine([buds]).Count);
        Eq("nor does a second low poll after it", 0, warner2.Examine([buds]).Count);
    }

    private static void LedgerChecks()
    {
        Section("The warned-device ledger, which survives a restart");

        var warner = new BatteryWarner(20);
        var mouse = new DeviceBattery("HID\\MOUSE", "Arc Mouse", 11);

        warner.Examine([mouse]);
        warner.Examine([mouse]);
        Eq("the warned device is in the ledger", 1, warner.Warned.Count);
        True("the ledger changed when it warned", warner.LedgerChanged);

        Eq("by instance id, not by name", "HID\\MOUSE", warner.Warned.Count > 0 ? warner.Warned[0] : "");

        warner.Examine([mouse]);
        False("and does not change when nothing happens", warner.LedgerChanged);

        // Islet restarts — which it does every time the island's settings are applied
        // — and the ledger comes back with it. The same flat mouse must stay quiet.
        var restarted = new BatteryWarner(20, ["HID\\MOUSE"]);
        Eq("a remembered device does not warn again", 0, restarted.Examine([mouse]).Count);
        Eq("nor on the poll after that", 0, restarted.Examine([mouse]).Count);
        Eq("nor once it is really flat", 0, restarted.Examine([mouse with { Percent = 1 }]).Count);

        // But charging it still re-arms, and the ledger empties.
        restarted.Examine([mouse with { Percent = 95 }]);
        Eq("charging empties the ledger", 0, restarted.Warned.Count);
        True("and that counts as a change worth saving", restarted.LedgerChanged);

        restarted.Examine([mouse with { Percent = 14 }]);
        Eq("and it can warn once more", 1, restarted.Examine([mouse with { Percent = 13 }]).Count);
    }

    // ------------------------------------------------------------------

    private static void OptionsChecks()
    {
        Section("The settings file");

        var fresh = new IslandExtrasOptions();
        False("downloads are off until asked for", fresh.WatchDownloads);
        False("so are device batteries", fresh.WatchDeviceBatteries);
        Eq("the default threshold", 20, fresh.DeviceBatteryThreshold);
        Eq("the default settle", 2, fresh.SettleSeconds);

        var folder = Path.Combine(Path.GetTempPath(), "islet-island-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            // The round trip, through the same serializer the module uses, without
            // going anywhere near %APPDATA%.
            var options = new JsonSerializerOptions { WriteIndented = true };
            var written = new IslandExtrasOptions
            {
                WatchDownloads = true,
                WatchDeviceBatteries = true,
                DeviceBatteryThreshold = 15,
                DownloadFolder = folder,
                WarnedDevices = ["HID\\MOUSE", "BTH\\PAD"],
            };

            var path = Path.Combine(folder, "island-extras.json");
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(written, options));

            var read = JsonSerializer.Deserialize<IslandExtrasOptions>(System.IO.File.ReadAllText(path), options);
            True("it comes back", read is not null);
            Eq("with the threshold", 15, read?.DeviceBatteryThreshold ?? -1);
            Eq("with the folder", folder, read?.DownloadFolder ?? "");
            Eq("with the ledger", 2, read?.WarnedDevices.Count ?? 0);

            Eq("a real folder resolves to itself", folder, written.ResolveFolder());

            // A folder that has been deleted since it was chosen falls back rather
            // than watching nothing in silence.
            var gone = new IslandExtrasOptions { DownloadFolder = Path.Combine(folder, "not-here") };
            Eq("a missing folder falls back to Downloads",
                IslandExtrasOptions.DefaultFolder(), gone.ResolveFolder());
            Eq("and so does an empty setting",
                IslandExtrasOptions.DefaultFolder(), new IslandExtrasOptions().ResolveFolder());

            True("which is a real path", Path.IsPathFullyQualified(IslandExtrasOptions.DefaultFolder()));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    // ------------------------------------------------------------------
    // How far through the track.
    //
    // Every case below is one the machine will not produce to order. A player that
    // stamped its position four minutes ago and said nothing since is a player that
    // has been killed; a position past its own end is what a player publishes in
    // the half-second after a track changes; a stamp in the future is a clock that
    // moved. Playing music and watching the island shows none of them.

    private static void TimelineChecks()
    {
        Section("How far through the track");

        var now = new DateTimeOffset(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);

        Eq("nothing published at all shows nothing",
            null, TrackClock.Read(TrackTime.Unknown, playing: true, now));

        Eq("a player reporting all zeroes shows nothing",
            null, TrackClock.Read(new TrackTime(Zero, Zero, Zero, now), playing: true, now));

        // Paused: the position is exactly what the player said, with nothing added.
        var paused = TrackClock.Read(
            new TrackTime(Zero, Secs(60), Secs(180), now - Secs(4)), playing: false, now);

        Eq("paused, elapsed is the published position", Secs(60), paused?.Elapsed);
        Eq("paused, remaining is the rest of it", Secs(120), paused?.Remaining);
        Eq("paused, the bar is a third of the way", Round(1d / 3), Round(paused?.Fraction));

        // Playing: the same position, four seconds older, is four seconds further on.
        var playing = TrackClock.Read(
            new TrackTime(Zero, Secs(60), Secs(180), now - Secs(4)), playing: true, now);

        Eq("playing, the stamp's age is added", Secs(64), playing?.Elapsed);
        Eq("playing, remaining comes down with it", Secs(116), playing?.Remaining);

        // The counter must not run off the end of a track whose player has gone
        // quiet. Ten seconds from the end, stamped a minute ago.
        var overrun = TrackClock.Read(
            new TrackTime(Zero, Secs(170), Secs(180), now - Secs(60)), playing: true, now);

        Eq("a player that stopped talking does not run past the end", Secs(180), overrun?.Elapsed);
        Eq("and there is nothing left rather than a negative", Zero, overrun?.Remaining);
        Eq("and the bar is full, not overfull", 1d, Round(overrun?.Fraction));

        // A live stream: a position and no end at all.
        var stream = TrackClock.Read(
            new TrackTime(Zero, Secs(90), Zero, now), playing: true, now);

        False("a stream has no length", stream?.HasLength ?? true);
        Eq("a stream's elapsed time is still real", Secs(90), stream?.Elapsed);
        Eq("a stream has no time remaining to invent", Zero, stream?.Remaining);
        Eq("and no fraction to fill a bar with", 0d, stream?.Fraction);

        // A stream has no end to clamp against, so the drift cap is the only thing
        // between a dead player and a counter reading four hours.
        var abandoned = TrackClock.Read(
            new TrackTime(Zero, Secs(10), Zero, now - TimeSpan.FromMinutes(40)), playing: true, now);

        Eq("a stream whose player died stops ten minutes on",
            Secs(10) + TimeSpan.FromMinutes(10), abandoned?.Elapsed);

        // A stamp from the future. The clock moved, or the player has its own.
        var future = TrackClock.Read(
            new TrackTime(Zero, Secs(60), Secs(180), now + Secs(30)), playing: true, now);

        Eq("a stamp in the future stands still rather than going backwards",
            Secs(60), future?.Elapsed);

        // Never stamped. Zero here is the default value, not a moment in 1601.
        var unstamped = TrackClock.Read(
            new TrackTime(Zero, Secs(60), Secs(180), default), playing: true, now);

        Eq("an unstamped timeline is not extrapolated from", Secs(60), unstamped?.Elapsed);

        // StartTime is not always zero: a chapter inside a longer file sets it.
        var chapter = TrackClock.Read(
            new TrackTime(Secs(30), Secs(90), Secs(230), now), playing: false, now);

        Eq("elapsed is measured from the start, not from zero", Secs(60), chapter?.Elapsed);
        Eq("and so is the length", Secs(140), chapter?.Remaining);

        var before = TrackClock.Read(
            new TrackTime(Secs(30), Secs(10), Secs(230), now), playing: false, now);

        Eq("a position before the start reads as the start", Zero, before?.Elapsed);
    }

    private static void ProgressTextChecks()
    {
        Section("Saying how far through it is");

        Eq("under a minute", "0:05", Progress(Secs(5), Secs(100)).ElapsedText);
        Eq("minutes and seconds", "1:23", Progress(Secs(83), Secs(300)).ElapsedText);
        Eq("seconds are padded", "2:03", Progress(Secs(123), Secs(300)).ElapsedText);
        Eq("past an hour the hours appear",
            "1:02:03", Progress(Secs(3723), Secs(7200)).ElapsedText);

        Eq("the time left carries a minus sign, not a hyphen",
            "\u22122:14", Progress(Secs(83), Secs(217)).RemainingText);

        Eq("a stream has no time left to show", "", Stream(Secs(83)).RemainingText);

        // The figures on screen are unreadable aloud: a screen reader says "1:23" as
        // a time of day, and the minus sign as nothing whatever.
        Eq("the words a screen reader gets",
            "1 minute 23 seconds in, 2 minutes 14 seconds left", Progress(Secs(83), Secs(217)).Spoken);

        Eq("one second is not one seconds", "1 second", TrackProgress.Words(Secs(1)));
        Eq("one minute is not one minutes", "1 minute", TrackProgress.Words(Secs(60)));
        Eq("zero says something rather than nothing", "0 seconds", TrackProgress.Words(Zero));
        Eq("hours drop the seconds, which nobody listens that long for",
            "1 hour 2 minutes", TrackProgress.Words(Secs(3723)));
        Eq("a stream says only how far in it is", "1 minute 23 seconds in", Stream(Secs(83)).Spoken);
    }

    // ------------------------------------------------------------------
    // The bars.
    //
    // Four things stand between the meter and the screen and the row looks like
    // noise without any one of them. Each is checked against a signal written out
    // here, because the alternative is playing music and deciding by eye whether it
    // looked right, which is not a check.

    private static void LoudnessChecks()
    {
        Section("Peak to something the ear would recognise");

        Eq("full scale is the top", 1d, Round(LevelBars.Loudness(1)));
        Eq("silence is the bottom", 0d, Round(LevelBars.Loudness(0)));
        Eq("below the 60 dB floor is silence too", 0d, Round(LevelBars.Loudness(0.0005)));
        Eq("a negative peak cannot happen and is silence anyway", 0d, Round(LevelBars.Loudness(-1)));

        // −20 dB is a tenth of full amplitude and two thirds of the way up a 60 dB
        // scale. It is the number that shows why the scale is there at all: on a
        // linear bar the same signal would be a tenth of the way up.
        Eq("a tenth of full scale is two thirds of the way up",
            0.6667, Round(LevelBars.Loudness(0.1), 4));

        Eq("a hundredth is a third of the way up", 0.3333, Round(LevelBars.Loudness(0.01), 4));
    }

    private static void BarChecks()
    {
        Section("Bars that move with the sound");

        // Silence stays silent. Without the floor under the automatic gain this is
        // the check that fails: the ceiling would decay towards whatever noise was
        // there and amplify it into a light show.
        var quiet = new LevelBars();
        for (var i = 0; i < 200; i++) quiet.Push(0f);

        Eq("two hundred readings of silence leave the row flat",
            0d, Round(quiet.Heights.Max()));

        Eq("and every one of them is counted", 200, quiet.SilentTicks);

        quiet.ClearSilence();
        Eq("the silence count can be cleared", 0, quiet.SilentTicks);
        Eq("without disturbing the bars", 0d, Round(quiet.Heights.Max()));

        // The point of the automatic gain: a quiet track and a loud one both use the
        // whole height. These two differ by 33 dB at the endpoint.
        var soft = Settled(0.02f);
        var loud = Settled(0.9f);

        Eq("a quiet track fills the bars", 1d, Round(soft));
        Eq("a loud track fills them no more than that", 1d, Round(loud));

        // And the other half of that bargain, which the two above do not test
        // because silence is zero whatever the gain does to it. A signal 57 dB down
        // is not quiet music, it is the noise under it. Take the floor out from
        // under the automatic gain and this one reaches the top of the row.
        True("but near-silence is not amplified into a light show", Settled(0.0014f) < 0.3);

        // Rising fast and falling slowly is what makes a meter look like a meter.
        var attack = new LevelBars();
        attack.Push(1f);
        var afterOneLoud = attack.Heights[^1];

        var decay = new LevelBars();
        for (var i = 0; i < 60; i++) decay.Push(1f);
        var atTheTop = decay.Heights[^1];
        decay.Push(0f);
        var afterOneQuiet = atTheTop - decay.Heights[^1];

        True("one loud reading moves the bar most of the way up", afterOneLoud > 0.5);
        True("one quiet reading takes much less of it away", afterOneQuiet < afterOneLoud / 2);

        // The row is a second of history, not seven copies of one instant. A single
        // spike has to travel along it.
        var travel = new LevelBars();
        travel.Push(1f);

        True("a spike arrives at the right-hand end", travel.Heights[^1] > 0.5);
        Eq("and nowhere else yet", 0d, Round(travel.Heights[^2]));

        for (var i = 0; i < 3; i++) travel.Push(0f);

        True("three ticks later it is one bar along", travel.Heights[^2] > 0.5);
        True("and the right-hand end has moved on", travel.Heights[^1] < travel.Heights[^2]);

        // No meter at all is not the same as silence, and must not leave the bars
        // sitting at whatever they were showing when the endpoint went away.
        var lost = new LevelBars();
        for (var i = 0; i < 40; i++) lost.Push(0.5f);
        for (var i = 0; i < 60; i++) lost.Push(null);

        // Not exactly zero — the decay is exponential and never arrives — so the
        // claim is the one that matters: nothing left that a pixel could show. The
        // bars are 16 pixels tall.
        True("a meter that disappears fades the row below a pixel",
            lost.Heights.Max() * 16 < 0.1);
        Eq("and a missing reading is not counted as silence", 0, lost.SilentTicks);

        var back = new LevelBars();
        for (var i = 0; i < 40; i++) back.Push(0.5f);
        back.Reset();

        Eq("putting the bars away and bringing them back starts from nothing",
            0d, Round(back.Heights.Max()));

        // The frame rate is a cost knob, not a tuning knob. Dropping it from 20 a
        // second to 10 halves what the row costs and must not change how it
        // behaves: the same second of sound has to leave the bars in the same
        // place. Without rescaling the smoothing this fails by a mile — the slower
        // row is still climbing when the faster one has arrived.
        var fast = new LevelBars(20);
        var slow = new LevelBars(10);

        // Half a second of silence after a loud start, at both rates.
        for (var i = 0; i < 20; i++) fast.Push(i < 10 ? 1f : 0f);
        for (var i = 0; i < 10; i++) slow.Push(i < 5 ? 1f : 0f);

        True("ten a second lands where twenty does after the same half-second",
            Math.Abs(fast.Heights[^1] - slow.Heights[^1]) < 0.02);

        // And the row still covers about a second of sound at either rate, so the
        // beat travels across it at the same speed.
        Eq("the row spans about a second at twenty a second", 0.9, Round(fast.Span(20).TotalSeconds, 2));
        Eq("and about a second at ten a second", 1.2, Round(slow.Span(10).TotalSeconds, 2));
    }

    /// <summary>The newest bar once a steady tone has been running for a while.</summary>
    private static double Settled(float peak)
    {
        var bars = new LevelBars();
        for (var i = 0; i < 120; i++) bars.Push(peak);
        return bars.Heights[^1];
    }

    private static TimeSpan Zero => TimeSpan.Zero;

    private static TimeSpan Secs(double seconds) => TimeSpan.FromSeconds(seconds);

    private static TrackProgress Progress(TimeSpan elapsed, TimeSpan length) =>
        new(elapsed, length - elapsed, elapsed / length, HasLength: true);

    private static TrackProgress Stream(TimeSpan elapsed) =>
        new(elapsed, TimeSpan.Zero, 0, HasLength: false);

    private static double Round(double? value, int places = 6) =>
        value is null ? double.NaN : Math.Round(value.Value, places);

    // ------------------------------------------------------------------

    private static FileSnapshot File(string path, long length, DateTime written) =>
        new(path, length, written);

    /// <summary>Stands in for a file nobody else has open.</summary>
    private static bool Always(string path) => true;

    /// <summary>Stands in for a file a browser is still writing.</summary>
    private static bool Never(string path) => false;

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
    }

    private static void True(string what, bool actual) => Eq(what, true, actual);

    private static void False(string what, bool actual) => Eq(what, false, actual);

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
}
