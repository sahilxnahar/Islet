// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Automations;

/// <summary>
/// The few things about other modules' commands that a command does not say about itself.
///
/// One id can be a pair of opposites: <c>power.battery-mode</c> is "Turn battery mode on" or
/// "Turn battery mode off", whichever would change something now. That is right in a list
/// somebody reads and presses, and wrong in a rule: "when unplugged, turn battery mode on"
/// would turn it off if it was on already. So a rule remembers the words it was given, and
/// does not run a command that now says something else.
///
/// The pairs are written down here so that both can be chosen, whichever is on offer at the
/// time. A pair that is not here is still safe, only less handy. The checks read the other
/// modules' source and fail when one of these sentences is no longer in it.
/// </summary>
internal static class KnownCommands
{
    /// <summary>Every way a command can read, where that changes what it does.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> Ways = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["audio.mute-microphones"] = ["Mute every microphone", "Unmute every microphone"],
        ["bluetooth.on-sleep"] = ["Disconnect your Bluetooth devices on sleep", "Keep Bluetooth devices connected on sleep"],
        ["camera.toggle"] = ["Show the camera preview", "Hide the camera preview"],
        ["capture.record-pause"] = ["Pause recording", "Go on recording"],
        ["clipboard.collect"] = ["Collect copies to paste in order", "Stop collecting copies"],
        ["dictation.press"] = ["Start dictating", "Finish dictating and type it"],
        ["display.dim"] = ["Dim every screen", "Stop dimming the screens"],
        ["eye-breaks.pause"] = ["Pause eye breaks", "Carry on with eye breaks"],
        ["focus-guard.toggle"] = ["Guard my focus", "Stop guarding this focus block"],
        ["mixer.toggle"] = ["Show the volume mixer", "Hide the volume mixer"],
        ["planner.notes"] = ["Show the sticky notes", "Hide the sticky notes"],
        ["pomodoro.toggle"] = ["Start a focus block", "Pause the focus block", "Carry on with the focus block"],
        ["power.battery-mode"] = ["Turn battery mode on", "Turn battery mode off"],
        ["presenter.dim"] = ["Dim everything but the window in use", "Stop dimming the other windows"],
        ["presenter.draw"] = ["Draw on the screen", "Stop drawing and keep what is drawn"],
        ["presenter.keys"] = ["Show the shortcut keys I press", "Stop showing the shortcut keys"],
        ["presenter.pointer"] = ["Show a ring round the pointer", "Stop showing a ring round the pointer"],
        ["presenter.toolbar"] = ["Show the presenter toolbar", "Hide the presenter toolbar"],
        ["presenter.zoom"] = ["Zoom in on the screen", "Zoom back out"],
        ["quick-panel.toggle"] = ["Show the quick panel", "Hide the quick panel"],
        ["text-tools.pause"] = ["Pause the reading", "Go on reading aloud"],
        ["timers.stopwatch"] = ["Start the stopwatch", "Pause the stopwatch", "Carry on with the stopwatch"],
        ["usage.pause"] = ["Pause counting time in apps", "Carry on counting time in apps"],
        ["watch.show"] = ["Watch the same window again", "Stop watching"],
    };

    /// <summary>Has a number or a name in its title. The words change and what it does does not.</summary>
    private static readonly HashSet<string> SameWhateverItSays = new(StringComparer.Ordinal)
    {
        "desk.show-hidden-windows", "layouts.open-stop", "layouts.undo", "planner.done-due", "timers.answer", "timers.snooze",
    };

    /// <summary>The same, for an id that ends in which one it is.</summary>
    private static readonly string[] SamePrefixes = ["layouts.open.", "layouts.restore."];

    /// <summary>Does something to one window, so the rule has to say whose.</summary>
    private static readonly HashSet<string> ForAWindow = new(StringComparer.Ordinal)
    {
        "clipboard.all", "clipboard.history", "clipboard.next", "desk.hide-window", "desk.keep-on-top", "dictation.press", "snap.tabs.add",
        "text-tools.read", "text-tools.show",
    };

    /// <summary>
    /// Switches a camera, a microphone or a recording on. A rule from another PC that does one
    /// of these waits to be allowed here, like one that opens something.
    /// </summary>
    private static readonly HashSet<string> Listening = new(StringComparer.Ordinal)
    {
        "camera.toggle", "dictation.press", "capture.record", "capture.record-screen", "capture.record-window",
    };

    /// <summary>Every whole id written down here apart from the pairs, for the checks to look for.</summary>
    internal static IEnumerable<string> Named => SameWhateverItSays.Concat(ForAWindow).Concat(Listening).Distinct();

    internal static bool ActsOnAWindow(string id) =>
        ForAWindow.Contains(id) ||
        id.StartsWith("text-tools.do.", StringComparison.Ordinal) ||
        (id.StartsWith("snap.", StringComparison.Ordinal) && id is not "snap.switcher" and not "snap.tabs.clear");

    internal static bool WatchesOrListens(string id) => Listening.Contains(id);

    internal static bool MeansTheSame(string id, string chosen, string now) =>
        chosen == now || SameWhateverItSays.Contains(id) || SamePrefixes.Any(p => id.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Whether both of these are ways this command is known to read.</summary>
    internal static bool AreBothWays(string id, string chosen, string now) =>
        Ways.TryGetValue(id, out var ways) && ways.Contains(chosen) && ways.Contains(now);
}
