// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;

namespace Islet.Modules.Audio;

/// <summary>What should happen to one running application.</summary>
public enum RouteVerdict
{
    /// <summary>Send it to the paired device. <see cref="RouteAction.DeviceId"/> says which.</summary>
    Apply = 0,

    /// <summary>It is already going there. Leave Windows alone.</summary>
    AlreadyRouted = 1,

    /// <summary>
    /// The paired device is not plugged in. Do nothing, and <b>keep the
    /// pairing</b> — somebody's headset being unplugged is not them asking to
    /// forget which applications belong to it.
    /// </summary>
    DeviceMissing = 2,

    /// <summary>Take the override off: this application goes back to the default.</summary>
    Clear = 3,
}

/// <summary>One thing to do, to one process.</summary>
/// <param name="ProcessId">Who to say it to.</param>
/// <param name="Executable">Which application that process is, for the log and the page.</param>
/// <param name="Verdict">What to do.</param>
/// <param name="DeviceId">
/// The endpoint for <see cref="RouteVerdict.Apply"/>, the endpoint that is
/// missing for <see cref="RouteVerdict.DeviceMissing"/>, null otherwise.
/// </param>
public sealed record RouteAction(
    uint ProcessId,
    string Executable,
    RouteVerdict Verdict,
    string? DeviceId);

/// <summary>What one pass over the pairings did.</summary>
/// <param name="Applied">Applications moved to their paired device.</param>
/// <param name="Cleared">Overrides taken off.</param>
/// <param name="Missing">Pairings whose device is not plugged in. Kept, not dropped.</param>
/// <param name="Failed">Calls Windows refused.</param>
/// <param name="Sentence">The line for the settings page, filled in by the module.</param>
public sealed record AppRouteReport(int Applied, int Cleared, int Missing, int Failed, string Sentence)
{
    /// <summary>
    /// The pass in a sentence. Pure, so the wording is checked rather than
    /// eyeballed — and the quiet case matters most, because "nothing to do" and
    /// "it is broken" look identical on a page if both say nothing.
    /// </summary>
    public string Summary()
    {
        var parts = new List<string>(4);
        if (Applied > 0) parts.Add(Applied == 1 ? "moved one app" : $"moved {Applied} apps");
        if (Cleared > 0) parts.Add(Cleared == 1 ? "released one app" : $"released {Cleared} apps");
        if (Missing > 0)
        {
            parts.Add(Missing == 1
                ? "one app is waiting for its device to be plugged in"
                : $"{Missing} apps are waiting for their devices to be plugged in");
        }

        if (Failed > 0) parts.Add(Failed == 1 ? "Windows refused one" : $"Windows refused {Failed}");

        return parts.Count == 0
            ? "Everything paired is already where it should be."
            : char.ToUpperInvariant(parts[0][0]) + string.Join(", ", parts)[1..] + ".";
    }
}

/// <summary>An application that is running and holding an audio session.</summary>
/// <param name="ProcessId">Its process id.</param>
/// <param name="Executable">Its full path, which is its identity.</param>
/// <param name="CurrentDeviceId">
/// The endpoint Windows currently has it pinned to, or null for "no override,
/// follows the default". Read back from Windows rather than remembered, so a
/// pin somebody set in the Settings app is seen too.
/// </param>
public sealed record RunningApp(uint ProcessId, string Executable, string? CurrentDeviceId);

/// <summary>One saved pairing: this application plays through that device.</summary>
/// <param name="Executable">Full path to the program.</param>
/// <param name="DeviceId">The endpoint id it is pinned to.</param>
public sealed record RoutePairing(string Executable, string DeviceId);

/// <summary>
/// Turning the saved pairings into a list of things to do, as a pure function.
///
/// <para>Same shape and the same reason as <see cref="OutputPolicy"/> and
/// <see cref="DuckPlan"/>: the decision is the half that can be wrong without
/// looking wrong, and it is the half this machine cannot exercise. This laptop
/// has one active output, so "send the music to the speakers and leave the call
/// on the headset" cannot be performed here at all. Written this way, every case
/// the hardware cannot produce is still checked — a device that went away, an
/// application that is not running, a pairing removed while its application was
/// closed.</para>
///
/// <para><b>Why removing a pairing is not just deleting a row.</b> Windows does
/// the remembering, not Islet: <c>SetPersistedDefaultAudioEndpoint</c> writes the
/// override into the user's profile, keyed by the executable, and it stays there
/// after the application exits, after Islet exits, and across a reboot. So
/// deleting our row would leave the application pinned forever with nothing in
/// the settings page admitting it. The override has to be cleared through the
/// same API, and that needs a process id — which means the application has to be
/// running. When it is not, the clear is remembered as <i>pending</i> and issued
/// the next time the application is seen. That is what
/// <paramref name="pendingClears"/> is.</para>
///
/// <para><b>And why clearing is a clear, not a re-pin.</b> The tempting shortcut
/// is to pin the application to whatever the default happens to be. It looks
/// identical on the day and is wrong forever after: the application would stay
/// nailed to that device when the default changed, which is the exact bug the
/// feature exists to avoid. Clearing passes a null string, and Windows removes
/// the entry.</para>
/// </summary>
public static class AppRoutePlan
{
    /// <summary>
    /// Works out what to do to every running application. Applications with
    /// nothing saved and nothing pending do not appear in the result at all.
    /// </summary>
    /// <param name="pairings">The saved pairings.</param>
    /// <param name="pendingClears">Executables whose override is to be removed when next seen.</param>
    /// <param name="presentDeviceIds">Endpoint ids that are plugged in and active right now.</param>
    /// <param name="running">Applications currently holding an audio session.</param>
    public static IReadOnlyList<RouteAction> For(
        IReadOnlyList<RoutePairing> pairings,
        IReadOnlyList<string> pendingClears,
        IReadOnlyList<string> presentDeviceIds,
        IReadOnlyList<RunningApp> running)
    {
        ArgumentNullException.ThrowIfNull(pairings);
        ArgumentNullException.ThrowIfNull(pendingClears);
        ArgumentNullException.ThrowIfNull(presentDeviceIds);
        ArgumentNullException.ThrowIfNull(running);

        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pairing in pairings)
        {
            if (string.IsNullOrWhiteSpace(pairing.Executable) ||
                string.IsNullOrWhiteSpace(pairing.DeviceId))
            {
                continue;
            }

            // First wins, matching the settings loader, so a hand-edited file
            // listing one application twice behaves the same way here as there.
            wanted.TryAdd(pairing.Executable, pairing.DeviceId);
        }

        var clearing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var executable in pendingClears)
        {
            // A pairing beats a pending clear for the same application. That
            // combination means somebody removed a pairing and then added one
            // again before the application was next seen; honouring the clear
            // would quietly undo what they did second.
            if (!string.IsNullOrWhiteSpace(executable) && !wanted.ContainsKey(executable))
                clearing.Add(executable);
        }

        var present = new HashSet<string>(presentDeviceIds, StringComparer.OrdinalIgnoreCase);
        var actions = new List<RouteAction>();

        foreach (var app in running)
        {
            if (string.IsNullOrWhiteSpace(app.Executable)) continue;

            if (clearing.Contains(app.Executable))
            {
                actions.Add(new RouteAction(app.ProcessId, app.Executable, RouteVerdict.Clear, null));
                continue;
            }

            if (!wanted.TryGetValue(app.Executable, out var device)) continue;

            if (!present.Contains(device))
            {
                actions.Add(new RouteAction(app.ProcessId, app.Executable, RouteVerdict.DeviceMissing, device));
                continue;
            }

            var verdict = Same(app.CurrentDeviceId, device) ? RouteVerdict.AlreadyRouted : RouteVerdict.Apply;
            actions.Add(new RouteAction(app.ProcessId, app.Executable, verdict, device));
        }

        return actions;
    }

    private static bool Same(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Converting between an endpoint id and the string
/// <c>SetPersistedDefaultAudioEndpoint</c> insists on.
///
/// <para>Everything else in this module, and the whole priority list, speaks in
/// endpoint ids — <c>{0.0.0.00000000}.{f212697e-…}</c>. The per-application call
/// does not take one. It takes the device-interface path, which is that id
/// wrapped in a fixed prefix and the audio-render interface class:</para>
///
/// <code>
/// \\?\SWD#MMDEVAPI#{0.0.0.00000000}.{f212697e-…}#{e6327cad-dcec-4949-ae8a-991e976a79d2}
/// </code>
///
/// <para>This was not a guess. Handing the call a bare endpoint id was tried on
/// this machine and returned <c>E_INVALIDARG</c>; the wrapped form returned
/// <c>S_OK</c> and read back byte for byte. The settings file keeps the plain
/// id, because that is what the rest of the module and the rest of the file
/// already use, and one translation at the edge is better than two spellings of
/// the same device in one JSON file.</para>
/// </summary>
public static class EndpointPath
{
    private const string Prefix = @"\\?\SWD#MMDEVAPI#";

    /// <summary>DEVINTERFACE_AUDIO_RENDER. Outputs only; this feature does not route microphones.</summary>
    private const string RenderInterface = "{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    /// <summary>
    /// The device-interface path for an endpoint id, or null if the id could not
    /// be one. A <c>#</c> in the id would split the path into different fields,
    /// so an id containing one is refused rather than quietly mangled.
    /// </summary>
    public static string? For(string? endpointId)
    {
        if (string.IsNullOrWhiteSpace(endpointId)) return null;

        var id = endpointId.Trim();
        if (id.Contains('#', StringComparison.Ordinal)) return null;
        if (!id.StartsWith('{')) return null;

        return Prefix + id + "#" + RenderInterface;
    }

    /// <summary>
    /// The endpoint id inside a device-interface path, or null if the string is
    /// not one. The reverse of <see cref="For"/>, and the reason the pair can be
    /// checked without a sound card.
    /// </summary>
    public static string? DeviceId(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        var text = path.Trim();
        if (!text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;

        var suffix = "#" + RenderInterface;
        if (!text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return null;

        var id = text[Prefix.Length..^suffix.Length];
        return id.Length == 0 || id.Contains('#', StringComparison.Ordinal) ? null : id;
    }

    /// <summary>Whether <paramref name="path"/> is a device-interface path this module wrote.</summary>
    public static bool IsEndpointPath([NotNullWhen(true)] string? path) => DeviceId(path) is not null;
}
