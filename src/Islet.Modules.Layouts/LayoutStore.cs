// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>
/// Everything this module keeps: <c>layouts.json</c> in Islet's data folder.
///
/// The folder comes from <see cref="Log.Directory"/> and not from the known folder, so
/// that the checks, which are given a folder of their own, cannot reach the real one.
/// </summary>
internal sealed class LayoutStore
{
    /// <summary>Monitor sets remembered before the one used longest ago is dropped.</summary>
    internal const int MostMonitorSets = 12;

    internal const int LongestName = 60;

    /// <summary>Start programs a layout needs that are not running. Off: it opens things.</summary>
    public bool StartMissing { get; set; }

    /// <summary>Put windows back when a set of monitors returns. Off: it moves windows unasked.</summary>
    public bool FollowMonitors { get; set; }

    public List<SavedLayout> Layouts { get; set; } = [];

    /// <summary>
    /// What was open on each set of monitors, most recently used first. The set's key
    /// is in <see cref="SavedLayout.Name"/>.
    /// </summary>
    public List<SavedLayout> MonitorSets { get; set; } = [];

    /// <summary>
    /// True when the file is there and could not be read. Nothing is saved over it until
    /// it has been put aside, or one bad byte would cost every layout.
    /// </summary>
    [JsonIgnore]
    public bool WasUnreadable { get; private set; }

    internal static string FilePath => Path.Combine(Log.Directory, "layouts.json");

    internal static LayoutStore Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new LayoutStore();
            return Parse(File.ReadAllText(FilePath));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"layouts: the file could not be read ({ex.GetType().Name}); starting with none");
            return new LayoutStore { WasUnreadable = true };
        }
    }

    internal static LayoutStore Parse(string json)
    {
        var store = JsonSerializer.Deserialize(json, LayoutJson.Default.LayoutStore) ?? new LayoutStore();
        store.Tidy();
        return store;
    }

    internal string ToJson() => JsonSerializer.Serialize(this, LayoutJson.Default.LayoutStore);

    /// <summary>False when it could not be written, so that the page can say so.</summary>
    internal bool Save()
    {
        try
        {
            if (WasUnreadable && File.Exists(FilePath))
                File.Move(FilePath, FilePath + ".unreadable", overwrite: true);

            WasUnreadable = false;
            AtomicFile.WriteAllText(FilePath, ToJson());
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"layouts: not saved ({ex.GetType().Name})");
            return false;
        }
    }

    /// <summary>
    /// Makes a hand-edited file safe to use. JSON can put null anywhere, whatever the
    /// types say, and an id is part of a shortcut's name so two layouts cannot share one.
    /// </summary>
    private void Tidy()
    {
        Layouts = Clean(Layouts, nameFallback: "Layout");
        MonitorSets = Clean(MonitorSets, nameFallback: null);
        if (MonitorSets.Count > MostMonitorSets) MonitorSets.RemoveRange(MostMonitorSets, MonitorSets.Count - MostMonitorSets);
    }

    private static List<SavedLayout> Clean(List<SavedLayout>? layouts, string? nameFallback)
    {
        var kept = new List<SavedLayout>();
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var layout in layouts ?? [])
        {
            if (layout is null) continue;

            var name = layout.Name ?? "";
            if (string.IsNullOrWhiteSpace(name))
            {
                if (nameFallback is null) continue;
                name = nameFallback;
            }

            var id = layout.Id;
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
            {
                id = NewId();
                ids.Add(id);
            }

            kept.Add(layout with
            {
                Id = id,
                Name = name,
                Salt = layout.Salt ?? "",
                Screens = [.. (layout.Screens ?? []).Where(s => s is { Id: not null })],
                Windows = [.. (layout.Windows ?? []).Where(w => w is not null).Select(w => w with
                {
                    Program = w.Program ?? "",
                    AppId = w.AppId ?? "",
                    AppName = w.AppName ?? "",
                    Kind = w.Kind ?? "",
                    ScreenId = w.ScreenId ?? "",
                })],
            });
        }

        return kept;
    }

    internal static string NewId() => Guid.NewGuid().ToString("N")[..8];

    // ---- names ----

    /// <summary>A name as it will be kept: one line, trimmed, not endless.</summary>
    internal static string CleanName(string? name)
    {
        var words = (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var text = string.Join(' ', words);
        return text.Length <= LongestName ? text : text[..LongestName].TrimEnd();
    }

    internal SavedLayout? Find(string id) =>
        Layouts.Find(l => string.Equals(l.Id, id, StringComparison.Ordinal));

    internal SavedLayout? FindNamed(string name) =>
        Layouts.Find(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    IgnoreReadOnlyProperties = true,
    UseStringEnumConverter = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LayoutStore))]
internal sealed partial class LayoutJson : JsonSerializerContext;
