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

            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"audio: settings unreadable ({ex.GetType().Name}), using defaults");
            return new AudioOptions();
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
