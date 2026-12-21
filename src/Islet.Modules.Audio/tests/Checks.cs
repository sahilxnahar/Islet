// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Islet.Modules.Audio.Tests;

/// <summary>
/// Headless checks for the Audio module.
///
/// Same shape as tests\Checks.cs in Islet.Core and in Islet.Modules.Display: a
/// console program, no framework, no packages. Nothing here opens a window,
/// touches a sound device, changes a volume, mutes anything or goes near the
/// network. The settings round trip works inside a throwaway folder under %TEMP%
/// and deletes it again. Safe to run while Islet is live and while somebody is
/// on a call.
///
/// <para><b>What it is really for.</b> The machine this was written on has one
/// speaker and one microphone array. The output priority list is a feature about
/// several devices appearing and disappearing, and the duck is a feature about
/// what happens between two of them — so on this hardware neither can be
/// exercised at all. Both were therefore written as pure functions over a
/// described situation, and these checks walk them through the cases the laptop
/// cannot produce: three devices ranked and two present, the listed device
/// unplugged mid-call, the user overruling the list by hand, an empty list, and
/// the unplug itself.</para>
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    // Readable stand-ins for endpoint ids. The real ones look like
    // "{0.0.0.00000000}.{f212697e-…}" and would make every case unreadable.
    private const string Headphones = "dev-headphones";
    private const string Monitor = "dev-monitor";
    private const string Speakers = "dev-speakers";
    private const string Headset = "dev-usb-headset";

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        PolicyBasics();
        PolicyPresence();
        PolicyManualSwitch();
        PolicyEdges();
        DuckArming();
        DuckRestoring();
        DuckRelease();
        OptionsChecks();
        EndpointPathChecks();
        RoutePlanChecks();
        RouteOptionChecks();
        RouteSummaryChecks();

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
    // The priority policy
    // ------------------------------------------------------------------

    private static void PolicyBasics()
    {
        Section("Which device wins, for a list and a set present");

        // The ordinary case: all three ranked, all three here, the best one wins.
        Switches(
            "the top of the list wins when everything is plugged in",
            priority: [Headphones, Monitor, Speakers],
            present: [Headphones, Monitor, Speakers],
            current: Speakers,
            expected: Headphones);

        // Ranking is by the list, not by what arrived.
        Switches(
            "the second choice wins when the first is absent",
            priority: [Headphones, Monitor, Speakers],
            present: [Monitor, Speakers],
            current: Speakers,
            expected: Monitor);

        Switches(
            "the last choice wins when it is all there is",
            priority: [Headphones, Monitor, Speakers],
            present: [Speakers],
            current: null,
            expected: Speakers);

        // Already right: no switch, and in particular no switch *to the same
        // device*, which would raise another default-changed event and could
        // loop.
        Verdict(
            "nothing happens when the best device is already in use",
            priority: [Headphones, Monitor, Speakers],
            present: [Headphones, Speakers],
            current: Headphones,
            expected: OutputVerdict.AlreadyBest);

        // An unranked device being in use is not a reason to stay on it.
        Switches(
            "an unranked device in use is replaced by a ranked one",
            priority: [Headphones],
            present: [Headphones, Headset],
            current: Headset,
            expected: Headphones);
    }

    private static void PolicyPresence()
    {
        Section("When nothing on the list is here");

        // The important negative. Islet must not pick something arbitrary, and
        // must not switch to a listed device that is not plugged in — that would
        // move the machine to silence.
        Verdict(
            "none of the listed devices present leaves Windows' choice alone",
            priority: [Headphones, Monitor],
            present: [Speakers, Headset],
            current: Speakers,
            expected: OutputVerdict.NothingListedPresent);

        Verdict(
            "nothing present at all leaves Windows' choice alone",
            priority: [Headphones, Monitor],
            present: [],
            current: null,
            expected: OutputVerdict.NothingListedPresent);

        // And it must not invent a device: the decision carries no id.
        var decision = OutputPolicy.Decide(new OutputSituation(
            [Headphones], [Speakers], Speakers, null, DeviceSetChanged: true));

        True("no device is named when none of the listed ones is here", decision.SwitchToId is null);
        True("and it does not ask for a switch", !decision.ShouldSwitch);
    }

    private static void PolicyManualSwitch()
    {
        Section("Not fighting a switch the user just made by hand");

        // The scenario: headphones are in and ranked first, and the user has
        // deliberately gone to the Sound flyout and picked the speakers. Then
        // something else is plugged in. Islet must leave them on the speakers.
        Verdict(
            "a hand-picked device is not overridden when another device arrives",
            priority: [Headphones, Monitor, Speakers],
            present: [Headphones, Monitor, Speakers],
            current: Speakers,
            userChoice: Speakers,
            expected: OutputVerdict.HeldByUser);

        // Even when the hand-picked device is bottom of the list.
        Verdict(
            "a hand-picked device at the bottom of the list still holds",
            priority: [Headphones, Monitor, Speakers],
            present: [Headphones, Speakers],
            current: Speakers,
            userChoice: Speakers,
            expected: OutputVerdict.HeldByUser);

        // The override lapses when that device goes. There is nothing left to
        // respect, so ranking resumes.
        Switches(
            "the override lapses when the hand-picked device is unplugged",
            priority: [Headphones, Monitor, Speakers],
            present: [Headphones, Monitor],
            current: Monitor,
            userChoice: Headset,
            expected: Headphones);

        // Telling our own switch from somebody else's. This is what stops the
        // policy recording its own work as a user choice and then refusing to
        // act ever again.
        True(
            "a switch we asked for is not a user choice",
            !OutputPolicy.IsUserChoice(Headphones, weAskedFor: Headphones));

        True(
            "a switch we did not ask for is a user choice",
            OutputPolicy.IsUserChoice(Speakers, weAskedFor: Headphones));

        True(
            "a switch when we have asked for nothing is a user choice",
            OutputPolicy.IsUserChoice(Speakers, weAskedFor: null));

        True(
            "the default going away entirely is not a user choice",
            !OutputPolicy.IsUserChoice(null, weAskedFor: Headphones));

        // Ids are compared without regard to case, because the settings file can
        // be edited by hand and an id that differs only in case would silently
        // stop matching.
        True(
            "a hand-picked device matches regardless of case",
            OutputPolicy.Decide(new OutputSituation(
                [Headphones, Speakers], [Headphones, "DEV-SPEAKERS"], Speakers, Speakers, true)).Verdict
            == OutputVerdict.HeldByUser);
    }

    private static void PolicyEdges()
    {
        Section("The cases that must do nothing at all");

        // The single rule the whole feature rests on. Without it the policy
        // fights every manual switch: the user moves to the speakers, the policy
        // sees the headphones ranked higher, and moves them straight back.
        Verdict(
            "no device arrived or left, so nothing is done",
            priority: [Headphones, Monitor, Speakers],
            present: [Headphones, Monitor, Speakers],
            current: Speakers,
            userChoice: null,
            deviceSetChanged: false,
            expected: OutputVerdict.NoDeviceChange);

        // Even with a device plugged in that outranks the current one by miles.
        Verdict(
            "and not even when the current device is bottom of the list",
            priority: [Headphones, Speakers],
            present: [Headphones, Speakers],
            current: Speakers,
            userChoice: null,
            deviceSetChanged: false,
            expected: OutputVerdict.NoDeviceChange);

        Verdict(
            "an empty list does nothing",
            priority: [],
            present: [Headphones, Speakers],
            current: Speakers,
            expected: OutputVerdict.ListEmpty);

        Verdict(
            "an empty list does nothing even with nothing plugged in",
            priority: [],
            present: [],
            current: null,
            expected: OutputVerdict.ListEmpty);

        // Order of the rules: "nothing changed" is checked before "the list is
        // empty", because the first is the reason not to be here at all.
        Verdict(
            "no change outranks an empty list",
            priority: [],
            present: [Speakers],
            current: Speakers,
            userChoice: null,
            deviceSetChanged: false,
            expected: OutputVerdict.NoDeviceChange);

        // Best() on its own, since the settings page shows it.
        Eq("Best picks the first present entry", Monitor,
            OutputPolicy.Best([Headphones, Monitor, Speakers], [Speakers, Monitor]));

        Eq("Best is null when nothing listed is present", null,
            OutputPolicy.Best([Headphones], [Speakers]));

        Eq("Best is null for an empty list", null,
            OutputPolicy.Best([], [Speakers]));

        Throws("a null situation is refused", () => OutputPolicy.Decide(null!));
    }

    // ------------------------------------------------------------------
    // The duck
    // ------------------------------------------------------------------

    private static void DuckArming()
    {
        Section("Arming the duck before the unplug, not after it");

        // Headphones are the default and the speakers are sitting at 80%. The
        // speakers must come down to the duck level *now*, while nothing is
        // coming out of them, so that the unplug has nothing to race.
        var outcome = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headphones] = 0.6f, [Speakers] = 0.8f }),
            DefaultId: Headphones,
            PreviousDefaultId: Headphones,
            PreviousDefaultStillPresent: true,
            Remembered: Empty(),
            DuckLevel: 0.1f));

        Eq("one device is lowered", 1, outcome.Changes.Count);
        Eq("and it is the one not in use", Speakers, outcome.Changes[0].DeviceId);
        Near("to the duck level", 0.1f, outcome.Changes[0].Level);
        Near("and its real level is remembered", 0.8f, outcome.Remember[Speakers]);
        True("the device in use is not touched", !Mentions(outcome, Headphones));

        // Now the unplug. The speakers are already at 0.1 and become the default.
        var after = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Speakers] = 0.1f }),
            DefaultId: Speakers,
            PreviousDefaultId: Headphones,
            PreviousDefaultStillPresent: false,
            Remembered: outcome.Remember,
            DuckLevel: 0.1f));

        Eq("nothing has to be done at the moment of the unplug", 0, after.Changes.Count);
        True("because the speakers were already quiet", !after.Remember.ContainsKey(Speakers));

        // A device that is already quieter than the duck level is left alone
        // rather than turned up to it.
        var quiet = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headphones] = 0.6f, [Speakers] = 0.03f }),
            Headphones, Headphones, true, Empty(), 0.1f));

        Eq("a device quieter than the duck level is left alone", 0, quiet.Changes.Count);
        True("and not remembered", !quiet.Remember.ContainsKey(Speakers));

        // Several idle devices all get armed.
        var many = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headphones] = 0.6f, [Speakers] = 0.9f, [Monitor] = 0.7f, [Headset] = 0.5f }),
            Headphones, Headphones, true, Empty(), 0.1f));

        Eq("every idle output is armed", 3, many.Changes.Count);
        Eq("and three levels are remembered", 3, many.Remember.Count);

        // Running twice must not re-record the level: that would capture the
        // ducked value and lose the real one for ever.
        var twice = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headphones] = 0.6f, [Speakers] = 0.1f }),
            Headphones, Headphones, true, outcome.Remember, 0.1f));

        Near("a second pass keeps the original level", 0.8f, twice.Remember[Speakers]);
        Eq("and does nothing", 0, twice.Changes.Count);

        // Unless something else moved the volume back up, in which case re-arm.
        var moved = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headphones] = 0.6f, [Speakers] = 0.75f }),
            Headphones, Headphones, true, outcome.Remember, 0.1f));

        Eq("a device turned up behind our back is re-armed", 1, moved.Changes.Count);
        Near("back to the duck level", 0.1f, moved.Changes[0].Level);
        Near("and the original level is still the original", 0.8f, moved.Remember[Speakers]);
    }

    private static void DuckRestoring()
    {
        Section("Giving the volume back — and not giving it back");

        var armed = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { [Speakers] = 0.8f };

        // The user chose the speakers while the headphones were still plugged in.
        // That is a deliberate instruction, so they get their volume back.
        var chosen = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headphones] = 0.6f, [Speakers] = 0.1f }),
            DefaultId: Speakers,
            PreviousDefaultId: Headphones,
            PreviousDefaultStillPresent: true,
            Remembered: armed,
            DuckLevel: 0.1f));

        True("the chosen device is turned back up", Mentions(chosen, Speakers));
        Near("to exactly where it was", 0.8f, LevelFor(chosen, Speakers));
        True("and is no longer remembered", !chosen.Remember.ContainsKey(Speakers));

        // The headphones, now idle, are armed in the same pass.
        True("the device just left behind is armed", chosen.Remember.ContainsKey(Headphones));

        // The same situation but the headphones are gone: this is the unplug, and
        // the speakers must stay quiet. This is the single most important case in
        // the file, because getting it backwards is the 3 a.m. failure.
        var pulled = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Speakers] = 0.1f }),
            DefaultId: Speakers,
            PreviousDefaultId: Headphones,
            PreviousDefaultStillPresent: false,
            Remembered: armed,
            DuckLevel: 0.1f));

        True("after an unplug the speakers are NOT turned back up", !Mentions(pulled, Speakers));
        Eq("nothing at all is changed", 0, pulled.Changes.Count);
        True("and Islet stops claiming to know the old level", !pulled.Remember.ContainsKey(Speakers));

        // A device we never ducked becoming the default changes nothing.
        var untouched = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headset] = 0.5f }),
            Headset, Headphones, false, Empty(), 0.1f));

        Eq("a device we never ducked is left alone", 0, untouched.Changes.Count);

        // A remembered device that is currently unplugged keeps its entry, so
        // that plugging the same headset back in still knows its old volume.
        var away = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Speakers] = 0.1f }),
            Speakers, Speakers, true,
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { [Headset] = 0.65f },
            0.1f));

        Near("an absent device keeps its remembered level", 0.65f, away.Remember[Headset]);
    }

    private static void DuckRelease()
    {
        Section("Switching the module off puts everything back");

        var remembered = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            [Speakers] = 0.8f,
            [Monitor] = 0.45f,
        };

        var release = DuckPlan.Release(remembered);

        Eq("both devices are restored", 2, release.Changes.Count);
        Near("the speakers to 80%", 0.8f, LevelFor(release, Speakers));
        Near("the monitor to 45%", 0.45f, LevelFor(release, Monitor));
        Eq("and nothing is remembered afterwards", 0, release.Remember.Count);

        Eq("releasing nothing does nothing", 0, DuckPlan.Release(Empty()).Changes.Count);

        // The duck level cannot be set to silence: a speaker at zero reads as
        // broken rather than quiet.
        var floored = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headphones] = 0.6f, [Speakers] = 0.8f }),
            Headphones, Headphones, true, Empty(), DuckLevel: 0f));

        True("a duck level of zero is lifted to something audible",
            LevelFor(floored, Speakers) >= DuckPlan.MinimumLevel);

        var over = DuckPlan.Decide(new DuckSituation(
            Present(new() { [Headphones] = 0.6f, [Speakers] = 0.8f }),
            Headphones, Headphones, true, Empty(), DuckLevel: 4f));

        Eq("a duck level above full does not lower anything", 0, over.Changes.Count);

        Throws("a null situation is refused", () => DuckPlan.Decide(null!));
        Throws("a null map is refused", () => DuckPlan.Release(null!));
    }

    // ------------------------------------------------------------------
    // Settings
    // ------------------------------------------------------------------

    private static void OptionsChecks()
    {
        Section("Settings round trip");

        var fresh = new AudioOptions();
        Eq("the priority list starts empty", 0, fresh.OutputPriority.Count);
        True("the duck is on", fresh.DuckOnUnplug);
        Eq("at 10%", 10, fresh.DuckPercent);
        Near("which is 0.1 as a scalar", 0.1f, fresh.DuckLevel);
        True("the badge is on", fresh.ShowMutedBadge);

        // A hand-edited file with the same device twice would have the policy
        // deciding between a device and itself.
        var json = """
            {
              "outputPriority": [
                { "id": "A", "name": "First" },
                { "id": "a", "name": "First again" },
                { "id": "", "name": "Nameless" },
                { "id": "B", "name": "Second" }
              ],
              "duckPercent": 400
            }
            """;

        var loaded = RoundTrip(json);
        Eq("a duplicate id is dropped", 2, loaded.OutputPriority.Count);
        Eq("the first of the pair is kept", "A", loaded.OutputPriority[0].Id);
        Eq("and the order of the rest survives", "B", loaded.OutputPriority[1].Id);
        Eq("an out-of-range duck level is clamped", 100, loaded.DuckPercent);

        Eq("a corrupt file falls back to defaults", 0, RoundTrip("{ not json").OutputPriority.Count);
        Eq("an empty file falls back to defaults", 10, RoundTrip("").DuckPercent);
        True("a file from a newer version keeps what it understands",
            RoundTrip("""{ "duckPercent": 25, "somethingFromTheFuture": true }""").DuckPercent == 25);

        // The ids the policy is handed must be in the order shown on the page.
        var ordered = new AudioOptions();
        ordered.OutputPriority.Add(new AudioOptions.RankedDevice { Id = Headphones, Name = "H" });
        ordered.OutputPriority.Add(new AudioOptions.RankedDevice { Id = Speakers, Name = "S" });

        Eq("PriorityIds keeps the order", Headphones, ordered.PriorityIds[0]);
        Eq("and its length", 2, ordered.PriorityIds.Count);

        Near("a 1% duck is allowed", 0.01f, new AudioOptions { DuckPercent = 1 }.DuckLevel);

        // The write path as well as the read one, through AtomicFile.
        ordered.DuckPercent = 35;
        ordered.ShowMutedBadge = false;
        ordered.BadgePosition = BadgeCorner.BottomRight;

        var saved = SaveAndLoad(ordered);
        Eq("a saved list comes back the same length", 2, saved.OutputPriority.Count);
        Eq("in the same order", Headphones, saved.OutputPriority[0].Id);
        Eq("with the names", "S", saved.OutputPriority[1].Name);
        Eq("the duck level survives a save", 35, saved.DuckPercent);
        True("the badge switch survives", !saved.ShowMutedBadge);
        Eq("the badge corner survives", BadgeCorner.BottomRight, saved.BadgePosition);
    }

    /// <summary>
    /// Writes the given text into a throwaway folder under %TEMP% and loads it
    /// through the module's own loader, so the clamping and de-duplication are
    /// exercised rather than re-implemented here. The real
    /// <c>%APPDATA%\Islet\audio-settings.json</c> is never read or written.
    /// </summary>
    private static AudioOptions RoundTrip(string json)
    {
        var folder = Path.Combine(Path.GetTempPath(), "islet-audio-checks-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "audio-settings.json");
            File.WriteAllText(file, json);
            return AudioOptions.LoadFrom(file);
        }
        finally
        {
            // A checker must not fail over its own litter.
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Saves through <c>AtomicFile</c> and reads back, so the write path is
    /// covered too — a loader that works against a file nothing ever wrote is
    /// half a check.
    /// </summary>
    private static AudioOptions SaveAndLoad(AudioOptions options)
    {
        var folder = Path.Combine(Path.GetTempPath(), "islet-audio-checks-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "audio-settings.json");
            options.SaveTo(file);
            return AudioOptions.LoadFrom(file);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    // ------------------------------------------------------------------
    // Per-application output: the endpoint path
    // ------------------------------------------------------------------

    // A real endpoint id, copied off this machine, because the conversion is
    // about the exact shape of the real thing.
    private const string RealId = "{0.0.0.00000000}.{f212697e-1bea-4476-8686-a1bf07b53859}";

    private const string RealPath =
        @"\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{f212697e-1bea-4476-8686-a1bf07b53859}" +
        "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    /// <summary>
    /// The one translation between what the settings file says and what the
    /// undocumented call demands.
    ///
    /// <para>Worth checking carefully because getting it wrong does not look
    /// like getting it wrong: the call returns <c>E_INVALIDARG</c>, which is the
    /// same thing it returns for a device that is unplugged, a process that has
    /// gone, and a vtable slot that is off by one. Two of those are ordinary and
    /// one is a catastrophe, and the HRESULT does not tell them apart.</para>
    /// </summary>
    private static void EndpointPathChecks()
    {
        Section("The device-interface path the undocumented call insists on");

        Eq("an endpoint id becomes the path Windows accepted", RealPath, EndpointPath.For(RealId));
        Eq("and comes back out of it unchanged", RealId, EndpointPath.DeviceId(RealPath));
        Eq("round trip, the other way round", RealPath, EndpointPath.For(EndpointPath.DeviceId(RealPath)));
        True("and the path is recognised as one", EndpointPath.IsEndpointPath(RealPath));

        Eq("nothing is not an endpoint id", null, EndpointPath.For(null));
        Eq("nor is an empty string", null, EndpointPath.For(""));
        Eq("nor is whitespace", null, EndpointPath.For("   "));

        // A '#' would split the path into a different number of fields, and the
        // call would be told about a device nobody meant.
        Eq("an id containing a hash is refused rather than mangled",
            null, EndpointPath.For("{0.0.0.0}.{aaa}#extra"));

        Eq("something that is not an id at all is refused", null, EndpointPath.For("speakers"));
        Eq("surrounding space is trimmed, not rejected", RealPath, EndpointPath.For("  " + RealId + "  "));

        Eq("a path with the wrong prefix is not one", null, EndpointPath.DeviceId(@"\\?\WRONG#" + RealId));
        Eq("a path with the capture interface is not one",
            null,
            EndpointPath.DeviceId(
                @"\\?\SWD#MMDEVAPI#" + RealId + "#{2eef81be-33fa-4800-9670-1cd474972c3f}"));

        Eq("a path with nothing between the hashes is not one",
            null, EndpointPath.DeviceId(@"\\?\SWD#MMDEVAPI##{e6327cad-dcec-4949-ae8a-991e976a79d2}"));

        Eq("rubbish is not one", null, EndpointPath.DeviceId("hello"));
        Eq("and neither is nothing", null, EndpointPath.DeviceId(null));
        True("nor is nothing an endpoint path", !EndpointPath.IsEndpointPath(null));

        // Windows is not consistent about the case of these, and a pairing that
        // stopped matching after a reboot would be maddening to diagnose.
        Eq("the prefix is matched without regard to case",
            RealId.ToUpperInvariant(),
            EndpointPath.DeviceId(RealPath.ToUpperInvariant()));
    }

    // ------------------------------------------------------------------
    // Per-application output: the plan
    // ------------------------------------------------------------------

    private const string Vlc = @"C:\Program Files\VideoLAN\VLC\vlc.exe";
    private const string Teams = @"C:\Users\someone\AppData\Local\Teams\Teams.exe";

    /// <summary>
    /// What to do to each running application, for a given set of pairings and
    /// a given set of devices.
    ///
    /// <para>Every case below is one this machine cannot produce. It has a
    /// single active output, so "music on the speakers, call on the headset"
    /// cannot happen here at all, and neither can a paired device being
    /// unplugged. The planner was written as a pure function for exactly that
    /// reason.</para>
    /// </summary>
    private static void RoutePlanChecks()
    {
        Section("Which applications to move, and where");

        var pair = new[] { new RoutePairing(Vlc, Speakers) };

        // The ordinary case: paired, running, device here, not there yet.
        var plan = AppRoutePlan.For(
            pair, [], [Speakers, Headset], [new RunningApp(10, Vlc, null)]);

        Eq("one paired app gives one action", 1, plan.Count);
        Eq("and the action is to move it", RouteVerdict.Apply, plan[0].Verdict);
        Eq("to the device it was paired with", Speakers, plan[0].DeviceId);
        Eq("talking to the right process", 10u, plan[0].ProcessId);

        Eq("an app already on its device is left alone",
            RouteVerdict.AlreadyRouted,
            AppRoutePlan.For(pair, [], [Speakers], [new RunningApp(10, Vlc, Speakers)])[0].Verdict);

        Eq("and case in the id does not make it look wrong",
            RouteVerdict.AlreadyRouted,
            AppRoutePlan.For(pair, [], [Speakers], [new RunningApp(10, Vlc, Speakers.ToUpperInvariant())])[0].Verdict);

        Eq("an app pinned somewhere else is moved",
            RouteVerdict.Apply,
            AppRoutePlan.For(pair, [], [Speakers], [new RunningApp(10, Vlc, Headset)])[0].Verdict);

        // THE UNPLUGGED HEADSET. The pairing must survive: somebody pulling a
        // cable has not asked Islet to forget what belongs to that device.
        var unplugged = AppRoutePlan.For(
            [new RoutePairing(Vlc, Headset)], [], [Speakers], [new RunningApp(10, Vlc, null)]);

        Eq("a paired device that is not plugged in gives one action", 1, unplugged.Count);
        Eq("and the action is to do nothing", RouteVerdict.DeviceMissing, unplugged[0].Verdict);
        Eq("while still naming the device it is waiting for", Headset, unplugged[0].DeviceId);
        True("and nothing in the plan clears the pairing",
            !Mentions(unplugged, RouteVerdict.Clear));

        // A saved id for a device that has been gone so long it is not even in
        // the priority list any more is the same case, and must not throw.
        Eq("a saved id for a device that no longer exists at all does nothing",
            RouteVerdict.DeviceMissing,
            AppRoutePlan.For(
                [new RoutePairing(Vlc, "dev-sold-on-ebay")], [], [Speakers],
                [new RunningApp(10, Vlc, null)])[0].Verdict);

        Eq("an app that is not running produces no action at all",
            0,
            AppRoutePlan.For(pair, [], [Speakers], []).Count);

        Eq("an unpaired app that is running is not touched",
            0,
            AppRoutePlan.For(pair, [], [Speakers], [new RunningApp(11, Teams, null)]).Count);

        // Several processes, one application. Chrome does this constantly.
        var many = AppRoutePlan.For(
            pair, [], [Speakers],
            [new RunningApp(10, Vlc, null), new RunningApp(11, Vlc, null)]);

        Eq("one application with two processes gets told twice", 2, many.Count);
        Eq("the second one too", 11u, many[1].ProcessId);

        Eq("the executable is matched without regard to case",
            RouteVerdict.Apply,
            AppRoutePlan.For(pair, [], [Speakers], [new RunningApp(10, Vlc.ToUpperInvariant(), null)])[0].Verdict);

        // Defensive: a hand-edited file.
        Eq("a pairing with no device is not a pairing",
            0,
            AppRoutePlan.For([new RoutePairing(Vlc, "  ")], [], [Speakers], [new RunningApp(10, Vlc, null)]).Count);

        Eq("a pairing with no application is not a pairing",
            0,
            AppRoutePlan.For([new RoutePairing("", Speakers)], [], [Speakers], [new RunningApp(10, Vlc, null)]).Count);

        Eq("the same application listed twice is paired once, the first winning",
            Speakers,
            AppRoutePlan.For(
                [new RoutePairing(Vlc, Speakers), new RoutePairing(Vlc, Headset)],
                [], [Speakers, Headset], [new RunningApp(10, Vlc, null)])[0].DeviceId);

        Eq("an app with no path at all is skipped",
            0,
            AppRoutePlan.For(pair, [], [Speakers], [new RunningApp(10, "", null)]).Count);

        Throws("a null pairing list is a mistake, not a default",
            () => AppRoutePlan.For(null!, [], [], []));
        Throws("and so is a null list of running apps",
            () => AppRoutePlan.For([], [], [], null!));
    }

    /// <summary>
    /// Going back to the default — the half that is easy to get silently wrong.
    /// </summary>
    private static void RouteClearChecks()
    {
        Section("Going back to the default");

        Eq("an app waiting to be released is released",
            RouteVerdict.Clear,
            AppRoutePlan.For([], [Vlc], [Speakers], [new RunningApp(10, Vlc, Speakers)])[0].Verdict);

        // Clearing passes a null device, not today's default. Pinning the app to
        // whatever is default right now looks identical on the day and breaks
        // the moment the default changes, which is the bug this feature exists
        // to avoid.
        Eq("and is told no device, rather than today's default",
            null,
            AppRoutePlan.For([], [Vlc], [Speakers], [new RunningApp(10, Vlc, Speakers)])[0].DeviceId);

        Eq("an app waiting to be released that is not running waits",
            0,
            AppRoutePlan.For([], [Vlc], [Speakers], []).Count);

        Eq("releasing does not depend on any device being plugged in",
            RouteVerdict.Clear,
            AppRoutePlan.For([], [Vlc], [], [new RunningApp(10, Vlc, Headset)])[0].Verdict);

        // Unpair, then pair again before the app is next seen. Honouring the
        // clear would carry out the first instruction after the second.
        Eq("pairing an app again beats a release that had not happened yet",
            RouteVerdict.Apply,
            AppRoutePlan.For(
                [new RoutePairing(Vlc, Speakers)], [Vlc], [Speakers],
                [new RunningApp(10, Vlc, null)])[0].Verdict);

        Eq("an empty entry in the pending list is ignored",
            0,
            AppRoutePlan.For([], ["  "], [Speakers], [new RunningApp(10, Vlc, Speakers)]).Count);

        Eq("releasing matches the executable without regard to case",
            RouteVerdict.Clear,
            AppRoutePlan.For([], [Vlc.ToUpperInvariant()], [], [new RunningApp(10, Vlc, Speakers)])[0].Verdict);
    }

    // ------------------------------------------------------------------
    // Per-application output: the saved pairings
    // ------------------------------------------------------------------

    private static void RouteOptionChecks()
    {
        RouteClearChecks();

        Section("Saved pairings");

        var fresh = new AudioOptions();
        Eq("no pairings to start with", 0, fresh.AppRoutes.Count);
        Eq("nothing waiting to be released", 0, fresh.PendingClears.Count);
        True("and the feature is on, so a pairing works the moment it is made", fresh.RouteApps);

        var json = """
            {
              "appRoutes": [
                { "executable": "C:\\a\\one.exe",  "name": "one", "deviceId": "dev-a", "deviceName": "A" },
                { "executable": "C:\\A\\ONE.EXE",  "name": "one again", "deviceId": "dev-b", "deviceName": "B" },
                { "executable": "",                "name": "nameless", "deviceId": "dev-c", "deviceName": "C" },
                { "executable": "C:\\a\\two.exe",  "name": "two", "deviceId": "",      "deviceName": "" },
                { "executable": "C:\\a\\three.exe","name": "three","deviceId": "dev-d", "deviceName": "D" }
              ],
              "pendingClears": [ "C:\\a\\four.exe", "C:\\A\\FOUR.EXE", "", "C:\\a\\one.exe" ]
            }
            """;

        var loaded = RoundTrip(json);

        Eq("one application listed twice is kept once", 2, loaded.AppRoutes.Count);
        Eq("the first of the pair wins", "dev-a", loaded.AppRoutes[0].DeviceId);
        Eq("a row with no application is dropped", @"C:\a\three.exe", loaded.AppRoutes[1].Executable);
        Eq("a row with no device is dropped too", "dev-d", loaded.AppRoutes[1].DeviceId);

        // A pending clear for an application that is also paired means somebody
        // unpaired and re-paired it; carrying out the clear would undo the
        // second instruction with the first.
        Eq("duplicate and empty pending clears are tidied away", 1, loaded.PendingClears.Count);
        Eq("and the one that survives is the real one", @"C:\a\four.exe", loaded.PendingClears[0]);

        Eq("a pairing cancels a release that was still pending for it",
            0,
            loaded.PendingClears.FindAll(p =>
                string.Equals(p, @"C:\a\one.exe", StringComparison.OrdinalIgnoreCase)).Count);

        Eq("the planner is handed the tidied pairings", 2, loaded.Pairings.Count);
        Eq("in the order the page shows them", @"C:\a\one.exe", loaded.Pairings[0].Executable);

        Eq("a file with no pairings section at all is fine",
            0, RoundTrip("""{ "duckPercent": 20 }""").AppRoutes.Count);

        Eq("and so is a corrupt one", 0, RoundTrip("{ not json").AppRoutes.Count);

        // The write path, through AtomicFile.
        var saving = new AudioOptions { RouteApps = false };
        saving.AppRoutes.Add(new AudioOptions.AppRoute
        {
            Executable = Vlc,
            Name = "vlc",
            DeviceId = RealId,
            DeviceName = "Speakers (Realtek(R) Audio)",
        });

        saving.PendingClears.Add(Teams);

        var saved = SaveAndLoad(saving);
        Eq("a saved pairing comes back", 1, saved.AppRoutes.Count);
        Eq("with the application it names", Vlc, saved.AppRoutes[0].Executable);
        Eq("and the device id exactly as written", RealId, saved.AppRoutes[0].DeviceId);
        Eq("and the device name, so the row still reads when it is unplugged",
            "Speakers (Realtek(R) Audio)", saved.AppRoutes[0].DeviceName);

        Eq("a pending release survives a restart", 1, saved.PendingClears.Count);
        Eq("naming the application it is waiting for", Teams, saved.PendingClears[0]);
        True("and the switch survives too", !saved.RouteApps);

        // The saved id has to survive the trip and still convert, or the pairing
        // is a row on a page that does nothing.
        Eq("and a saved id still converts to the path Windows wants",
            RealPath, EndpointPath.For(saved.AppRoutes[0].DeviceId));
    }

    // ------------------------------------------------------------------
    // Per-application output: what the page says happened
    // ------------------------------------------------------------------

    /// <summary>
    /// The wording, because "nothing to do" and "it is broken" look identical on
    /// a page if both of them say nothing.
    /// </summary>
    private static void RouteSummaryChecks()
    {
        Section("What the page says a pass did");

        Eq("a quiet pass still says something",
            "Everything paired is already where it should be.",
            new AppRouteReport(0, 0, 0, 0, "").Summary());

        Eq("one move", "Moved one app.", new AppRouteReport(1, 0, 0, 0, "").Summary());
        Eq("several moves", "Moved 3 apps.", new AppRouteReport(3, 0, 0, 0, "").Summary());
        Eq("one release", "Released one app.", new AppRouteReport(0, 1, 0, 0, "").Summary());

        Eq("a device that is not here is reported rather than hidden",
            "One app is waiting for its device to be plugged in.",
            new AppRouteReport(0, 0, 1, 0, "").Summary());

        Eq("and a refusal is not swallowed",
            "Windows refused one.",
            new AppRouteReport(0, 0, 0, 1, "").Summary());

        Eq("everything at once reads as a sentence",
            "Moved one app, released 2 apps, one app is waiting for its device to be plugged in, " +
            "Windows refused one.",
            new AppRouteReport(1, 2, 1, 1, "").Summary());
    }

    private static bool Mentions(IReadOnlyList<RouteAction> plan, RouteVerdict verdict)
    {
        foreach (var action in plan)
        {
            if (action.Verdict == verdict) return true;
        }

        return false;
    }

    // ------------------------------------------------------------------
    // Plumbing
    // ------------------------------------------------------------------

    private static Dictionary<string, float> Present(Dictionary<string, float> levels) =>
        new(levels, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, float> Empty() => new(StringComparer.OrdinalIgnoreCase);

    private static bool Mentions(DuckOutcome outcome, string id)
    {
        foreach (var change in outcome.Changes)
        {
            if (string.Equals(change.DeviceId, id, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static float LevelFor(DuckOutcome outcome, string id)
    {
        foreach (var change in outcome.Changes)
        {
            if (string.Equals(change.DeviceId, id, StringComparison.OrdinalIgnoreCase)) return change.Level;
        }

        return float.NaN;
    }

    private static void Switches(
        string what,
        string[] priority,
        string[] present,
        string? current,
        string expected,
        string? userChoice = null)
    {
        var decision = OutputPolicy.Decide(new OutputSituation(
            priority, present, current, userChoice, DeviceSetChanged: true));

        if (decision.Verdict == OutputVerdict.Switch && decision.SwitchToId == expected) Pass(what);
        else Fail(what, expected, $"{decision.Verdict} / {decision.SwitchToId ?? "nothing"}");
    }

    private static void Verdict(
        string what,
        string[] priority,
        string[] present,
        string? current,
        OutputVerdict expected,
        string? userChoice = null,
        bool deviceSetChanged = true)
    {
        var decision = OutputPolicy.Decide(new OutputSituation(
            priority, present, current, userChoice, deviceSetChanged));

        if (decision.Verdict == expected) Pass(what);
        else Fail(what, expected.ToString(), decision.Verdict.ToString());
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine("— " + title);
    }

    private static void Eq<T>(string what, T expected, T got)
    {
        if (EqualityComparer<T>.Default.Equals(expected, got)) Pass(what);
        else Fail(what, expected?.ToString() ?? "null", got?.ToString() ?? "null");
    }

    private static void Near(string what, float expected, float got)
    {
        if (Math.Abs(expected - got) < 0.0005f) Pass(what);
        else Fail(what, expected.ToString(CultureInfo.InvariantCulture), got.ToString(CultureInfo.InvariantCulture));
    }

    private static void True(string what, bool got)
    {
        if (got) Pass(what);
        else Fail(what, "true", "false");
    }

    private static void Throws(string what, Action action)
    {
        try
        {
            action();
            Fail(what, "an exception", "none");
        }
        catch (ArgumentException)
        {
            Pass(what);
        }
        catch (Exception ex)
        {
            Fail(what, "an ArgumentException", ex.GetType().Name);
        }
    }

    private static void Pass(string what)
    {
        _passed++;
        Console.WriteLine("  ok    " + what);
    }

    private static void Fail(string what, string expected, string got)
    {
        _failed++;
        Console.WriteLine("  FAIL  " + what);
        Console.WriteLine("          expected " + expected);
        Console.WriteLine("          got      " + got);
    }
}
