// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>One saved rule, as it sits in the file.</summary>
internal sealed class StoredRule
{
    public string FolderKey { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public int OlderThanDays { get; set; } = 30;

    /// <summary>Kind names, so the file stays readable and survives the enum gaining members.</summary>
    public List<string> Kinds { get; set; } = [];
}

/// <summary>The file.</summary>
internal sealed class StoredRules
{
    public List<StoredRule> Rules { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(StoredRules))]
internal sealed partial class MessagingRulesJson : JsonSerializerContext;

/// <summary>
/// Where the rules live.
///
/// Its own file beside the settings, rather than a few more properties on
/// <see cref="Settings"/>: that class is shared by the whole suite and this is one
/// module's business. A corrupt or missing file means no rules, which means
/// nothing is removed — the failure mode of a settings file that will not parse
/// should never be "do the thing by default".
///
/// Three properties of this store are deliberate:
///
///   * A rule for a folder key nobody recognises is dropped on load, not kept and
///     not matched loosely. A key that no longer exists cannot be allowed to
///     attach itself to whichever folder sorts nearest.
///   * A rule for a folder the catalogue marks unsweepable is dropped on load, so
///     a hand-edited file cannot switch one on.
///   * A retention below <see cref="RetentionRule.MinimumDays"/> is raised to it on
///     load rather than honoured. A hand-edited "olderThanDays: 0" is a rule that
///     deletes everything that arrived this morning.
/// </summary>
internal static class MessagingRules
{
    private static string FilePath => Path.Combine(Log.Directory, "messaging-downloads.json");

    /// <summary>
    /// Reads the saved rules and pairs them with the folders on this machine. Every
    /// sweepable folder gets a rule object; the ones with nothing saved come back
    /// off, with the default retention and nothing ticked.
    /// </summary>
    internal static Dictionary<string, RetentionRule> Load(IReadOnlyList<MessagingFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);

        var rules = new Dictionary<string, RetentionRule>(StringComparer.Ordinal);

        foreach (var folder in folders)
        {
            if (!folder.Sweepable) continue;
            rules[folder.Key] = new RetentionRule { FolderKey = folder.Key };
        }

        StoredRules? stored = null;
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                stored = JsonSerializer.Deserialize(json, MessagingRulesJson.Default.StoredRules);
            }
        }
#pragma warning disable CA1031 // Nothing a bad file says may stop the page opening.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Write($"upkeep: could not read the messaging rules, using none: {ex.Message}");
            return rules;
        }

        if (stored?.Rules is null) return rules;

        foreach (var saved in stored.Rules)
        {
            if (string.IsNullOrEmpty(saved.FolderKey)) continue;
            if (!rules.TryGetValue(saved.FolderKey, out var rule)) continue;

            rule.OlderThanDays = Math.Max(RetentionRule.MinimumDays, saved.OlderThanDays);
            rule.Kinds.Clear();

            foreach (var name in saved.Kinds)
            {
                if (Enum.TryParse<MediaKind>(name, ignoreCase: true, out var kind)) rule.Kinds.Add(kind);
            }

            // Enabled last, and only if the rule means anything. A saved rule with
            // no kinds left after an enum rename would otherwise come back on and
            // match nothing — harmless today and exactly the sort of thing that
            // stops being harmless later.
            rule.Enabled = saved.Enabled && rule.Kinds.Count > 0;
        }

        return rules;
    }

    /// <summary>Writes the rules out. A failure is logged and swallowed; it is a preference file.</summary>
    internal static void Save(IEnumerable<RetentionRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        try
        {
            var stored = new StoredRules();

            foreach (var rule in rules)
            {
                stored.Rules.Add(new StoredRule
                {
                    FolderKey = rule.FolderKey,
                    Enabled = rule.Enabled,
                    OlderThanDays = rule.OlderThanDays,
                    Kinds = rule.Kinds.Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal).ToList(),
                });
            }

            AtomicFile.WriteAllText(
                FilePath,
                JsonSerializer.Serialize(stored, MessagingRulesJson.Default.StoredRules));
        }
#pragma warning disable CA1031 // A preference that will not save must not take the page down.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Write($"upkeep: could not save the messaging rules: {ex.Message}");
        }
    }
}
