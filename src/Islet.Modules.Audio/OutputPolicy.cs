// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Audio;

/// <summary>Why the policy did or did not switch. Shown on the settings page and logged.</summary>
public enum OutputVerdict
{
    /// <summary>Nothing arrived and nothing left, so there is nothing to react to.</summary>
    NoDeviceChange = 0,

    /// <summary>Nobody has put anything in the priority list.</summary>
    ListEmpty = 1,

    /// <summary>None of the listed devices is here. Windows' own choice is left alone.</summary>
    NothingListedPresent = 2,

    /// <summary>The best listed device is already the default.</summary>
    AlreadyBest = 3,

    /// <summary>The user picked this device by hand and it is still here.</summary>
    HeldByUser = 4,

    /// <summary>Switch to a better device.</summary>
    Switch = 5,
}

/// <summary>What the policy decided, and the sentence explaining it.</summary>
/// <param name="Verdict">Which of the cases below applied.</param>
/// <param name="SwitchToId">
/// The device to make default, or null for every verdict but
/// <see cref="OutputVerdict.Switch"/>.
/// </param>
public sealed record OutputDecision(OutputVerdict Verdict, string? SwitchToId)
{
    public bool ShouldSwitch => Verdict == OutputVerdict.Switch && SwitchToId is not null;
}

/// <summary>
/// Everything the policy needs to know, gathered by the caller.
/// </summary>
/// <param name="Priority">
/// The user's order, best first. Device ids, not names: two identical headsets
/// share a name.
/// </param>
/// <param name="Present">The ids of every active output right now.</param>
/// <param name="CurrentDefault">What Windows is playing through, or null.</param>
/// <param name="UserChoice">
/// The device the user last selected by hand, if any. See
/// <see cref="OutputPolicy"/> for what "by hand" means and how long it lasts.
/// </param>
/// <param name="DeviceSetChanged">
/// True only when a device has arrived or left since the last decision. The
/// policy refuses to do anything when this is false, which is the single rule
/// that keeps it from fighting the user.
/// </param>
public sealed record OutputSituation(
    IReadOnlyList<string> Priority,
    IReadOnlyList<string> Present,
    string? CurrentDefault,
    string? UserChoice,
    bool DeviceSetChanged);

/// <summary>
/// Which output should be playing, given a ranked list and what is plugged in.
///
/// <para>This is a pure function with no COM in it, which is the point: the
/// decision is the part that can be wrong in a way nobody notices, and the part
/// that cannot be exercised on a machine with one speaker. The checks under
/// <c>tests\</c> walk it through every case, including the ones this laptop
/// cannot produce.</para>
///
/// <para><b>The rules, in the order they are applied.</b></para>
///
/// <list type="number">
/// <item><description><b>Only on arrival or departure.</b> If no device has come
/// or gone, do nothing at all. Without this rule the policy is a loop: the user
/// switches to the speakers, the policy sees the headphones ranked higher and
/// switches back, and the Sound flyout becomes unusable. Every other rule below
/// exists inside this one.</description></item>
///
/// <item><description><b>An empty list means off.</b> Somebody who has ranked
/// nothing has asked for nothing.</description></item>
///
/// <item><description><b>A hand-picked device holds while it is present.</b> If
/// the user went to the Sound flyout and chose the speakers while the headphones
/// were in, that is a deliberate instruction and outranks the list. It lapses the
/// moment that device goes away — at which point there is nothing left to
/// respect, and ranking resumes.</description></item>
///
/// <item><description><b>Otherwise the best present device wins.</b> First entry
/// in the list that is actually here. If none of them is here, Windows' own
/// choice is left exactly as it is: a list that mentions nothing currently
/// plugged in is a list with no opinion, not an instruction to pick
/// arbitrarily.</description></item>
/// </list>
///
/// <para><b>Why "while it is present" rather than a timer.</b> A thirty-second
/// grace period means the same unplug behaves differently depending on how long
/// ago the user touched the flyout, and nobody can predict it. Tying the
/// override to the device's presence gives one rule a person can hold in their
/// head: Islet will not move you off something you chose, and the moment that
/// thing is gone it goes back to the list.</para>
/// </summary>
public static class OutputPolicy
{
    /// <summary>Works out what, if anything, to do.</summary>
    public static OutputDecision Decide(OutputSituation situation)
    {
        ArgumentNullException.ThrowIfNull(situation);

        if (!situation.DeviceSetChanged) return new OutputDecision(OutputVerdict.NoDeviceChange, null);
        if (situation.Priority.Count == 0) return new OutputDecision(OutputVerdict.ListEmpty, null);

        // A hand-picked device beats the list, but only while it is still here.
        if (situation.UserChoice is { } chosen && Contains(situation.Present, chosen))
            return new OutputDecision(OutputVerdict.HeldByUser, null);

        var best = Best(situation.Priority, situation.Present);
        if (best is null) return new OutputDecision(OutputVerdict.NothingListedPresent, null);

        if (Same(best, situation.CurrentDefault)) return new OutputDecision(OutputVerdict.AlreadyBest, null);

        return new OutputDecision(OutputVerdict.Switch, best);
    }

    /// <summary>
    /// The highest-ranked device that is actually here, or null. Public because
    /// the settings page shows it: "right now this would pick …" is worth more
    /// than a paragraph explaining the rules.
    /// </summary>
    public static string? Best(IReadOnlyList<string> priority, IReadOnlyList<string> present)
    {
        ArgumentNullException.ThrowIfNull(priority);
        ArgumentNullException.ThrowIfNull(present);

        foreach (var id in priority)
        {
            if (Contains(present, id)) return id;
        }

        return null;
    }

    /// <summary>
    /// Whether a default-device change we did not ask for should be remembered as
    /// the user's own choice.
    ///
    /// Three things can move the default: the user, us, and another program. We
    /// know what we asked for, so anything else is somebody else — and treating
    /// another program's switch as a user choice is the right mistake to make,
    /// because the alternative is Islet and that program taking turns.
    /// </summary>
    /// <param name="changedTo">The device Windows has just made default.</param>
    /// <param name="weAskedFor">
    /// What we last asked for, or null if we have not asked for anything since.
    /// </param>
    public static bool IsUserChoice(string? changedTo, string? weAskedFor) =>
        changedTo is not null && !Same(changedTo, weAskedFor);

    private static bool Contains(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (Same(ids[i], id)) return true;
        }

        return false;
    }

    /// <summary>
    /// Endpoint ids come back from Windows in a consistent case, but they are
    /// also saved to a settings file a person can edit, and an id that differs
    /// only in case would silently stop matching.
    /// </summary>
    private static bool Same(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
