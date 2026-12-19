// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Islet.Core;

public sealed record UpdateInfo(Version Version, string Tag, string PageUrl, string Notes);

/// <summary>
/// Looks at the project's GitHub releases to see whether a newer Islet exists.
///
/// What this sends: an HTTP GET to api.github.com and a User-Agent reading
/// "Islet-UpdateCheck/&lt;version&gt;". No identifier, no machine name, no account, no
/// counter — nothing that could distinguish one user from another beyond the IP
/// address any HTTP request necessarily carries. That restraint is the point: an app
/// that claims no telemetry has to be able to survive someone reading this file.
///
/// It deliberately does not download or install anything. Replacing a running
/// executable on Windows needs a helper process and a restart dance, and a
/// half-built version of that is how update mechanisms brick installations. Until
/// that is written properly, Islet tells the user and opens the download page.
/// </summary>
public static class Updater
{
    /// <summary>Set once the repository exists. Empty disables checking entirely.</summary>
    public static string Repository { get; set; } = "";

    public static Version Current { get; } =
        typeof(Updater).Assembly.GetName().Version ?? new Version(0, 1, 0);

    public static async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(Repository)) return null;

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("Islet-UpdateCheck", Current.ToString(3)));
        http.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        var url = $"https://api.github.com/repos/{Repository}/releases/latest";

        using var response = await http.GetAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            Log.Write($"Update check returned {(int)response.StatusCode}");
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

        var root = json.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean()) return null;
        if (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) return null;

        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        if (!TryParseTag(tag, out var version)) return null;
        if (version <= Current) return null;

        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";

        Log.Write($"Update available: {version} (running {Current})");
        return new UpdateInfo(version, tag, page, notes);
    }

    /// <summary>Accepts "v1.2.3" and "1.2.3", with or without a trailing suffix.</summary>
    internal static bool TryParseTag(string tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;

        var text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];

        var cut = text.IndexOfAny(['-', '+']);
        if (cut >= 0) text = text[..cut];

        var parts = text.Split('.');
        if (parts.Length is < 2 or > 4) return false;

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                return false;
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }
}
