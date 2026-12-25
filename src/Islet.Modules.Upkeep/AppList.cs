// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Islet.Modules.Upkeep;

/// <summary>What was in a saved list of apps, and how much of it could not be used.</summary>
internal sealed record AppListFile(IReadOnlyList<string> Ids, int Refused);

/// <summary>
/// Reading the list <c>winget export</c> writes.
///
/// The file comes from another computer, and may have come from another person. So
/// nothing in it is trusted further than "somebody would like this package": only
/// packages from winget's own source are read, an id has to look like one, and what
/// comes out is a list to tick and not something that installs itself.
/// </summary>
internal static class AppList
{
    /// <summary>winget's own limit for an id. Anything longer is not one.</summary>
    internal const int LongestId = 128;

    /// <summary>More than anybody has, and few enough for one page.</summary>
    internal const int Most = 1000;

    /// <summary>
    /// A publisher, a dot and a name, in the letters winget allows. The first
    /// character has to be a letter or a digit, so that no id can be read by winget
    /// as one of its own options.
    /// </summary>
    internal static bool IsPackageId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > LongestId) return false;
        if (!char.IsLetterOrDigit(id[0]) || !id.Contains('.', StringComparison.Ordinal)) return false;

        foreach (var c in id)
        {
            if (!char.IsLetterOrDigit(c) && c is not ('.' or '-' or '_' or '+')) return false;
        }

        return true;
    }

    /// <summary>The packages in a list, once each and in its order. Null when it is not a list.</summary>
    internal static AppListFile? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            using var document = JsonDocument.Parse(json);

            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("Sources", out var sources) ||
                sources.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var ids = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var refused = 0;

            foreach (var source in sources.EnumerateArray())
            {
                if (source.ValueKind != JsonValueKind.Object ||
                    !source.TryGetProperty("Packages", out var packages) ||
                    packages.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var ours = IsWinget(source);

                foreach (var package in packages.EnumerateArray())
                {
                    var id = package.ValueKind == JsonValueKind.Object &&
                             package.TryGetProperty("PackageIdentifier", out var found) &&
                             found.ValueKind == JsonValueKind.String
                        ? found.GetString()
                        : null;

                    if (!ours || !IsPackageId(id) || ids.Count >= Most) refused++;
                    else if (seen.Add(id!)) ids.Add(id!);
                }
            }

            return new AppListFile(ids, refused);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The names of the apps winget said it was leaving out, once each. It prints a
    /// line for each one: a sentence in Windows' language, a colon, and the name.
    /// </summary>
    internal static List<string> LeftOut(string? said)
    {
        var names = new List<string>();
        if (string.IsNullOrWhiteSpace(said)) return names;

        foreach (var line in WingetTable.Clean(said))
        {
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon < 0) continue;

            var name = line[(colon + 2)..].Trim();
            if (name.Length > 0 && !name.EndsWith('\u2026')) names.Add(name);
        }

        return [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The same list with more packages in it. Still winget's own format, so that
    /// <c>winget import</c> reads it too.
    /// </summary>
    internal static string With(string json, IEnumerable<string> more)
    {
        var root = JsonNode.Parse(json);
        var known = new HashSet<string>(Read(json)?.Ids ?? [], StringComparer.OrdinalIgnoreCase);

        if (root?["Sources"] is JsonArray sources &&
            sources.FirstOrDefault(s => (string?)s?["SourceDetails"]?["Name"] == "winget")?["Packages"] is JsonArray packages)
        {
            foreach (var id in more)
            {
                if (IsPackageId(id) && known.Add(id)) packages.Add(new JsonObject { ["PackageIdentifier"] = id });
            }
        }

        return root?.ToJsonString(Indented) ?? json;
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>
    /// Whether these packages are from winget's own source. A file can name any
    /// source it likes, with any address, and installing from one nobody here has
    /// heard of is not something a list should be able to ask for.
    /// </summary>
    private static bool IsWinget(JsonElement source) =>
        source.TryGetProperty("SourceDetails", out var details) &&
        details.ValueKind == JsonValueKind.Object &&
        details.TryGetProperty("Name", out var name) &&
        name.ValueKind == JsonValueKind.String &&
        string.Equals(name.GetString(), "winget", StringComparison.OrdinalIgnoreCase);
}
