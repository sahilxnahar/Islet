// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Audio;

/// <summary>Where on the screen the muted badge sits.</summary>
public enum BadgeCorner
{
    TopCentre = 0,
    TopLeft = 1,
    TopRight = 2,
    BottomRight = 3,
}

/// <summary>
/// This module's settings, in <c>%APPDATA%\Islet\audio-settings.json</c>.
///
/// Its own file, like every other module's: a priority list of endpoint ids has
/// no business in the file the whole app parses at startup.
///
/// The priority list holds endpoint ids and the names they had when they were
/// added. The id is what matches; the name is only so the settings page can show
/// a row for a device that is not plugged in at the moment, which is most of the
/// point of having a list.
/// </summary>
internal sealed class AudioOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // This is a file people will open. A priority list is the one setting
        // here that is quicker to edit in a text editor than to click together,
        // and a key typed in the wrong case silently becoming a default is a bad
        // way to find that out.
        PropertyNameCaseInsensitive = true,
    };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "audio-settings.json");

    /// <summary>One remembered device in the output priority list.</summary>
    internal sealed class RankedDevice
    {
        public string Id { get; set; } = "";

        /// <summary>The name it had when it was added, for showing it while it is away.</summary>
        public string Name { get; set; } = "";
    }

    /// <summary>
    /// Outputs, best first. Empty by default, which switches the whole
    /// priority feature off: a list Islet guessed at would start moving sound
    /// between devices on first run, and nobody asked it to.
    /// </summary>
    public List<RankedDevice> OutputPriority { get; set; } = [];

    /// <summary>One application pinned to one output.</summary>
    internal sealed class AppRoute
    {
        /// <summary>
        /// Full path to the program. This is the identity, because it is the only
        /// thing about an application that does not change: a process id is
        /// recycled within minutes, and a window title changes with the song.
        /// It is also what Windows itself keys the override by.
        /// </summary>
        public string Executable { get; set; } = "";

        /// <summary>Something readable for the row — the process name, usually.</summary>
        public string Name { get; set; } = "";

        /// <summary>The endpoint id, in the same spelling the priority list uses.</summary>
        public string DeviceId { get; set; } = "";

        /// <summary>The device's name when it was paired, so the row still reads when it is unplugged.</summary>
        public string DeviceName { get; set; } = "";
    }

    /// <summary>
    /// Applications pinned to an output of their own. Empty by default: the
    /// feature does nothing until somebody pairs something.
    /// </summary>
    public List<AppRoute> AppRoutes { get; set; } = [];

    /// <summary>
    /// Applications whose override has to be taken off Windows the next time
    /// they are seen running.
    ///
    /// <para>Windows keeps the override, not Islet, and it is cleared through a
    /// call that needs a process id. Unpair an application that is closed and
    /// there is no process to say it to — so the intention is written down here
    /// and carried out when the application next appears. Without this, deleting
    /// a row would leave the application pinned for good with nothing on the page
    /// admitting it, which is the quietest kind of bug.</para>
    /// </summary>
    public List<string> PendingClears { get; set; } = [];

    /// <summary>Whether to apply the pairings at all.</summary>
    public bool RouteApps { get; set; } = true;

    /// <summary>Whether to follow the list at all.</summary>
    public bool FollowPriority { get; set; } = true;

    /// <summary>Lower the other outputs so an unplug cannot be loud.</summary>
    public bool DuckOnUnplug { get; set; } = true;

    /// <summary>Where a ducked output sits, as a percentage.</summary>
    public int DuckPercent { get; set; } = 10;

    /// <summary>Show the always-on-top badge while the microphones are muted.</summary>
    public bool ShowMutedBadge { get; set; } = true;

    /// <summary>Which corner the badge sits in.</summary>
    public BadgeCorner BadgePosition { get; set; } = BadgeCorner.TopCentre;

    /// <summary>The duck level as a scalar, clamped to something audible.</summary>
    internal float DuckLevel => Math.Clamp(DuckPercent / 100f, DuckPlan.MinimumLevel, 1f);

    /// <summary>Just the ids, in order, for <see cref="OutputPolicy"/>.</summary>
    internal IReadOnlyList<string> PriorityIds
    {
        get
        {
            var ids = new List<string>(OutputPriority.Count);
            foreach (var device in OutputPriority)
            {
                if (!string.IsNullOrWhiteSpace(device.Id)) ids.Add(device.Id);
            }

            return ids;
        }
    }

    internal static AudioOptions Load()
        => LoadFrom(FilePath);

    /// <summary>
    /// The real loader, taking the path.
    ///
    /// A seam rather than a convenience: the tidying below — clamping the duck
    /// level, dropping a device listed twice — is exactly the part that can be
    /// wrong without looking wrong, and the checks have to go through it rather
    /// than past it. A check that deserialises the JSON itself is checking
    /// <c>System.Text.Json</c>, which already works.
    /// </summary>
    internal static AudioOptions LoadFrom(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AudioOptions();

            var text = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<AudioOptions>(text, Json) ?? new AudioOptions();

            loaded.DuckPercent = Math.Clamp(loaded.DuckPercent, 1, 100);
            loaded.OutputPriority.RemoveAll(static d => string.IsNullOrWhiteSpace(d.Id));

            // A file edited by hand, or written by a future version, can list the
            // same device twice; the policy would then be deciding between a
            // device and itself.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            loaded.OutputPriority.RemoveAll(d => !seen.Add(d.Id));

            TidyRoutes(loaded);

            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"audio: settings unreadable ({ex.GetType().Name}), using defaults");
            return new AudioOptions();
        }
    }

    /// <summary>
    /// Makes the pairings coherent after a load.
    ///
    /// <para>A pairing with no application or no device is not a pairing. Two
    /// rows for one application would have the planner deciding between an
    /// application and itself, so the first wins — the same rule the priority
    /// list uses, because a file people edit should not have two different
    /// tie-breaks in it.</para>
    ///
    /// <para>The last rule is the interesting one: a pending clear for an
    /// application that also has a pairing is dropped. That state means somebody
    /// unpaired an application and then paired it again before it was next seen
    /// running. Honouring the clear would carry out the first instruction after
    /// the second, and the application would quietly fall back to the default
    /// minutes after being pointed at a device.</para>
    /// </summary>
    private static void TidyRoutes(AudioOptions loaded)
    {
        loaded.AppRoutes.RemoveAll(static r =>
            string.IsNullOrWhiteSpace(r.Executable) || string.IsNullOrWhiteSpace(r.DeviceId));

        var paired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        loaded.AppRoutes.RemoveAll(r => !paired.Add(r.Executable));

        var pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        loaded.PendingClears.RemoveAll(p =>
            string.IsNullOrWhiteSpace(p) || paired.Contains(p) || !pending.Add(p));
    }

    /// <summary>The pairings as the planner wants them.</summary>
    internal IReadOnlyList<RoutePairing> Pairings
    {
        get
        {
            var list = new List<RoutePairing>(AppRoutes.Count);
            foreach (var route in AppRoutes)
            {
                if (!string.IsNullOrWhiteSpace(route.Executable) && !string.IsNullOrWhiteSpace(route.DeviceId))
                    list.Add(new RoutePairing(route.Executable, route.DeviceId));
            }

            return list;
        }
    }

    internal void Save() => SaveTo(FilePath);

    internal void SaveTo(string path)
    {
        try
        {
            // Through AtomicFile, like the rest of the suite: a half-written
            // priority list on a power cut is a list that silently stops working.
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"audio: settings not saved ({ex.GetType().Name})");
        }
    }
}
