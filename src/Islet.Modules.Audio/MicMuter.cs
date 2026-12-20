// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;
using Islet.Core.Audio;

namespace Islet.Modules.Audio;

/// <summary>What happened to one microphone.</summary>
/// <param name="Id">The endpoint id.</param>
/// <param name="Name">What the Sound control panel calls it.</param>
/// <param name="Wanted">The state we asked for.</param>
/// <param name="Confirmed">
/// What Windows said when we read it back, or null when the device could not be
/// read at all. Null is not "unmuted": it is "we do not know", and the two must
/// never be collapsed, because one of them means somebody is still audible.
/// </param>
public sealed record MicResult(string Id, string Name, bool Wanted, bool? Confirmed)
{
    public bool Worked => Confirmed == Wanted;
}

/// <summary>Every microphone's answer to one request.</summary>
/// <param name="Results">One entry per device found.</param>
/// <param name="Muted">The state that was asked for.</param>
public sealed record MicMuteReport(IReadOnlyList<MicResult> Results, bool Muted)
{
    public int Total => Results.Count;

    public int Worked
    {
        get
        {
            var n = 0;
            foreach (var r in Results)
            {
                if (r.Worked) n++;
            }

            return n;
        }
    }

    /// <summary>
    /// True only when every microphone did what was asked. One that did not is
    /// the difference between a safe meeting and an embarrassing one, so the
    /// badge and the log both key off this rather than off "we sent the call".
    /// </summary>
    public bool Complete => Total > 0 && Worked == Total;

    public string Summary()
    {
        if (Total == 0) return "no microphones found";

        var verb = Muted ? "muted" : "unmuted";
        return Complete
            ? string.Create(CultureInfo.InvariantCulture, $"{Total} microphone(s) {verb}")
            : string.Create(CultureInfo.InvariantCulture, $"{Worked} of {Total} microphone(s) {verb} — the rest did not take");
    }
}

/// <summary>
/// Mutes every microphone, not just the default one.
///
/// <para>This is the gap Windows leaves. The mute key on a keyboard, the Win+Alt+K
/// shortcut and the Sound flyout all act on <i>the default capture device</i>. On
/// a call with a laptop sitting open and a headset plugged in, both microphones
/// are live and only one of them goes quiet — and the one that stays live is
/// usually the laptop's, pointed at the room. Teams and Zoom mute inside their
/// own app, which does nothing about the other six programs with the microphone
/// open.</para>
///
/// <para><b>Read back, always.</b> <c>SetMute</c> returning S_OK means the call
/// reached the endpoint, not that the endpoint is muted: a device can be
/// disconnected between the enumeration and the call, and some drivers accept
/// mute on an endpoint that has a hardware switch overriding it. Every device is
/// read back afterwards and the report says what was confirmed. A feature whose
/// whole value is certainty cannot report success on the strength of an HRESULT.
/// </para>
/// </summary>
public static class MicMuter
{
    /// <summary>Sets every active microphone to <paramref name="mute"/> and checks.</summary>
    public static MicMuteReport Set(bool mute)
    {
        var devices = AudioEndpoints.List(AudioDirection.Input);
        var results = new List<MicResult>(devices.Count);

        foreach (var device in devices)
        {
            AudioEndpoints.SetMute(device.Id, mute);

            // Read back from Windows rather than trusting the HRESULT above.
            var confirmed = AudioEndpoints.IsMuted(device.Id);
            results.Add(new MicResult(device.Id, device.Name, mute, confirmed));
        }

        var report = new MicMuteReport(results, mute);
        Log.Write($"audio: {report.Summary()}");

        foreach (var result in results)
        {
            if (!result.Worked)
            {
                Log.Write($"audio:   {result.Name} did not take (asked {mute}, read {Describe(result.Confirmed)})");
            }
        }

        return report;
    }

    /// <summary>
    /// Whether every microphone is currently muted. Used to decide which way the
    /// shortcut should go, and to keep the badge honest if something else — the
    /// keyboard key, Teams — changes the state behind our back.
    ///
    /// A device that cannot be read counts as not muted, deliberately. The cost
    /// of being wrong that way is a badge shown when it need not be; the other
    /// way it is a person who thinks they are muted and is not.
    /// </summary>
    public static bool AllMuted()
    {
        var devices = AudioEndpoints.List(AudioDirection.Input);
        if (devices.Count == 0) return false;

        foreach (var device in devices)
        {
            if (AudioEndpoints.IsMuted(device.Id) != true) return false;
        }

        return true;
    }

    /// <summary>Flips the lot: mutes unless they are all already muted.</summary>
    public static MicMuteReport Toggle() => Set(!AllMuted());

    private static string Describe(bool? value) => value switch
    {
        true => "muted",
        false => "not muted",
        null => "unreadable",
    };
}
