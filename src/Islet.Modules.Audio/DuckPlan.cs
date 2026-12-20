// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Audio;

/// <summary>One volume to set, and why.</summary>
/// <param name="DeviceId">The output to change.</param>
/// <param name="Level">Where to put it, 0.0 to 1.0.</param>
/// <param name="Reason">A line for the log.</param>
public sealed record VolumeChange(string DeviceId, float Level, string Reason);

/// <summary>
/// What the duck wants done, and what it must remember afterwards.
/// </summary>
/// <param name="Changes">Volumes to set now, in order.</param>
/// <param name="Remember">
/// Device id to the level it was at before we touched it. The whole map, not a
/// delta: the caller stores it verbatim, so a plan can forget a device by
/// leaving it out.
/// </param>
public sealed record DuckOutcome(IReadOnlyList<VolumeChange> Changes, IReadOnlyDictionary<string, float> Remember);

/// <summary>
/// Everything the duck needs to decide, gathered by the caller.
/// </summary>
/// <param name="Present">Every active output, with its current volume.</param>
/// <param name="DefaultId">Which one Windows is playing through now.</param>
/// <param name="PreviousDefaultId">Which one it was playing through before.</param>
/// <param name="PreviousDefaultStillPresent">
/// Whether the device we just moved off is still plugged in. This is the whole
/// question: if it is, somebody chose to move; if it is not, it was pulled out.
/// </param>
/// <param name="Remembered">Levels recorded before we lowered anything.</param>
/// <param name="DuckLevel">Where a ducked device should sit, 0.0 to 1.0.</param>
public sealed record DuckSituation(
    IReadOnlyDictionary<string, float> Present,
    string? DefaultId,
    string? PreviousDefaultId,
    bool PreviousDefaultStillPresent,
    IReadOnlyDictionary<string, float> Remembered,
    float DuckLevel);

/// <summary>
/// Keeping the speakers quiet, so that pulling the headphones out at three in
/// the morning does not wake the house.
///
/// <para><b>The race you cannot win, and why this does not try to.</b></para>
///
/// <para>The obvious design is reactive: hear the unplug, turn the volume down.
/// It does not work, and it cannot be made to work. When a jack is pulled,
/// Windows' audio engine reroutes the stream to the new default endpoint itself,
/// from inside the engine, and only tells user-mode code about it afterwards.
/// By the time <c>IMMNotificationClient</c> runs on our thread the engine has
/// already been feeding the speakers for however long the notification took.
/// Nothing in user mode is ahead of that. A reactive duck is a bet that the
/// notification beats the first buffer, and on a quiet night the person loses
/// the bet at full volume.</para>
///
/// <para><b>So the duck is armed, not fired.</b> While the headphones hold the
/// default, every other output is already sitting at the duck level — their
/// volume was lowered at leisure, seconds or hours earlier, while nothing was
/// coming out of them. When the jack is pulled there is no race, because there
/// is nothing left to do: the speakers were quiet before the question was
/// asked. The reactive path is still there as a second line, for a device that
/// appeared after the arming or whose volume something else moved, but it is a
/// backstop and not the mechanism.</para>
///
/// <para><b>Giving the volume back.</b> A device that becomes the default while
/// the old default is <i>still present</i> was chosen, so its remembered level
/// is restored — the user asked for the speakers and should get them at the
/// volume they left them. A device that becomes the default because the old one
/// <i>vanished</i> stays ducked, because that is the entire feature. Islet
/// forgets the remembered level at that point: the person now owns that slider,
/// and restoring it later from under them would be the same rudeness in the
/// other direction.</para>
///
/// <para>Pure, like <see cref="OutputPolicy"/>, and for the same reason — this
/// laptop has one speaker, so none of it could otherwise be exercised at
/// all.</para>
/// </summary>
public static class DuckPlan
{
    /// <summary>
    /// The level below which ducking is pointless — at zero the user thinks the
    /// speaker is broken rather than quiet, and a duck that cannot be heard
    /// cannot be understood.
    /// </summary>
    public const float MinimumLevel = 0.01f;

    /// <summary>Works out what to lower, what to restore, and what to remember.</summary>
    public static DuckOutcome Decide(DuckSituation situation)
    {
        ArgumentNullException.ThrowIfNull(situation);

        var changes = new List<VolumeChange>();
        var remember = new Dictionary<string, float>(situation.Remembered, StringComparer.OrdinalIgnoreCase);
        var duckTo = Math.Clamp(situation.DuckLevel, MinimumLevel, 1f);

        // 1. The device that just became the default, if it is one we had ducked.
        if (situation.DefaultId is { } now && remember.TryGetValue(now, out var saved))
        {
            if (situation.PreviousDefaultStillPresent &&
                situation.PreviousDefaultId is not null &&
                !Same(situation.PreviousDefaultId, now))
            {
                // Chosen, not inherited. Give the volume back.
                remember.Remove(now);
                changes.Add(new VolumeChange(now, saved, $"restored to {Percent(saved)} — you chose this device"));
            }
            else
            {
                // Inherited from a device that is gone. Stay quiet, and stop
                // claiming to know what the level used to be.
                remember.Remove(now);
            }
        }

        // 2. Arm every other present output.
        foreach (var (id, level) in situation.Present)
        {
            if (Same(id, situation.DefaultId)) continue;

            // Already armed. Do not re-record the level: that would capture the
            // ducked value and lose the real one for ever.
            if (remember.ContainsKey(id))
            {
                if (level > duckTo + 0.005f)
                {
                    changes.Add(new VolumeChange(id, duckTo, $"re-armed at {Percent(duckTo)}"));
                }

                continue;
            }

            if (level <= duckTo + 0.005f) continue; // Already quieter than the duck.

            remember[id] = level;
            changes.Add(new VolumeChange(id, duckTo, $"armed at {Percent(duckTo)}, was {Percent(level)}"));
        }

        // 3. A device we were remembering that is no longer here keeps its entry:
        //    unplug a headset and plug it back in and it should still know what
        //    its volume was. Nothing to do.

        return new DuckOutcome(changes, remember);
    }

    /// <summary>
    /// Everything back where it was, for switching the module off. A feature that
    /// leaves the speakers at 10% after it is disabled is a bug report about
    /// broken sound.
    /// </summary>
    public static DuckOutcome Release(IReadOnlyDictionary<string, float> remembered)
    {
        ArgumentNullException.ThrowIfNull(remembered);

        var changes = new List<VolumeChange>(remembered.Count);
        foreach (var (id, level) in remembered)
        {
            changes.Add(new VolumeChange(id, level, $"put back to {Percent(level)}"));
        }

        return new DuckOutcome(changes, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase));
    }

    private static bool Same(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Percent(float level) =>
        ((int)Math.Round(level * 100)).ToString(CultureInfo.InvariantCulture) + "%";
}
