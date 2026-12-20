// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Islet.Core;

/// <summary>One downloadable file on a release, and the checksum published beside it.</summary>
/// <param name="Name">The file name as the release lists it, e.g. Islet-Setup-0.2.0.exe.</param>
/// <param name="Url">Where to fetch it.</param>
/// <param name="ChecksumUrl">
/// The matching <c>.sha256</c>, or null when the release does not carry one. A null
/// here is not a warning to show the user: it is a refusal. Nothing downloaded is
/// ever run without a checksum to compare it against.
/// </param>
public sealed record UpdateAsset(string Name, Uri Url, Uri? ChecksumUrl);

/// <summary>What a check found. Four answers, because three of them are not "no".</summary>
public enum UpdateOutcome
{
    /// <summary>No repository and no test feed: there is nothing to check against.</summary>
    NotConfigured = 0,

    /// <summary>The newest release is this one, or older, or not a release at all.</summary>
    UpToDate = 1,

    /// <summary>There is a newer release.</summary>
    Available = 2,

    /// <summary>
    /// The check did not get an answer — no network, a 404, a rate limit, a proxy. It
    /// is deliberately not folded into <see cref="UpToDate"/>: telling somebody they
    /// are on the latest version when nothing was actually checked is the one
    /// reassurance an updater must never give.
    /// </summary>
    Unreachable = 3,
}

public sealed record UpdateCheckResult(UpdateOutcome Outcome, UpdateInfo? Update);

/// <param name="Installer">The Inno Setup installer, for a copy that Setup installed.</param>
/// <param name="Portable">The zip, for a copy someone unzipped.</param>
public sealed record UpdateInfo(
    Version Version,
    string Tag,
    string PageUrl,
    string Notes,
    UpdateAsset? Installer,
    UpdateAsset? Portable);

/// <summary>
/// Looks at the project's GitHub releases to see whether a newer Islet exists, and
/// finds the files that release carries. Downloading, verifying and installing them
/// is <see cref="UpdateApply"/>'s job.
///
/// <para>
/// What this sends: an HTTP GET to api.github.com, carrying a User-Agent of the bare
/// word "Islet". GitHub rejects a request with no User-Agent at all, so that header
/// is the minimum the protocol demands and it is deliberately the minimum. It used
/// to read "Islet-UpdateCheck/0.1.0"; the version came out because a version string
/// is a fact about this machine's installation and the check does not need one. No
/// identifier, no machine name, no account, no counter, no query string — nothing
/// that could distinguish one user from another beyond the IP address any HTTP
/// request necessarily carries. That restraint is the point: an app that claims no
/// telemetry has to be able to survive someone reading this file.
/// </para>
/// <para>
/// Nothing here runs unless <see cref="Settings.CheckForUpdates"/> is on, which it is
/// not by default, or unless the user pressed a button.
/// </para>
/// </summary>
public static class Updater
{
    /// <summary>
    /// Where Islet lives. The owner is "sahilxnahar" — not "SahilNahar", which is what
    /// this said before anyone checked it against the live API, and which 404s exactly
    /// like a repository with no releases. It is a constant here, rather than a literal
    /// at the call site, so the checks can pin it.
    /// </summary>
    public const string Project = "sahilxnahar/Islet";

    /// <summary>Set once the repository exists. Empty disables checking entirely.</summary>
    public static string Repository { get; set; } = "";

    /// <summary>
    /// The one URL Islet fetches. Built here so a check can read it without a socket.
    /// See <see cref="ReadReleaseAsync"/> for why it is not <c>/releases/latest</c>.
    /// </summary>
    internal static Uri ReleasesUrl(string repository) =>
        new($"https://api.github.com/repos/{repository}/releases?per_page=30");

    /// <summary>
    /// The running version, always four components.
    ///
    /// <para>
    /// The normalisation matters more than it looks. <c>new Version(0, 1, 0)</c> has a
    /// Revision of -1 and <c>new Version(0, 1, 0, 0)</c> has a Revision of 0, and
    /// <see cref="Version"/> compares those as different — so an unnormalised fallback
    /// would make the tag "v0.1.0" look newer than the 0.1.0 that is running, and
    /// Islet would offer to update itself to itself, forever.
    /// </para>
    /// </summary>
    public static Version Current { get; } =
        Normalise(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 1, 0));

    private static readonly Lazy<Uri?> FeedOverride = new(ReadFeedOverride);

    /// <summary>
    /// Where to read the release from, when it is not GitHub.
    ///
    /// <para>
    /// <b>This is a test seam, not a feature.</b> Nothing in the settings window sets
    /// it, nothing in settings.json stores it and no user is expected to know it
    /// exists. It is here because the whole update path — download, checksum, swap,
    /// restart — cannot be exercised at all until a real release exists on GitHub, and
    /// shipping an installer that has never once run is how installers brick machines.
    /// With this set, <c>packaging\test-release.ps1</c> serves a release off this
    /// machine and the entire path runs end to end.
    /// </para>
    /// <para>
    /// It is read from the environment variable <c>ISLET_UPDATE_FEED</c>, once, at
    /// first use, and it is honoured only when it points at a local file or at
    /// loopback. Anything else is ignored and logged. The reason for that restriction
    /// is narrow and worth stating: this variable chooses where Islet downloads an
    /// executable from, and a seam that let an arbitrary host be named would be a way
    /// to turn "can set an environment variable" into "can replace the program".
    /// Restricted to loopback and local files, it grants nothing to anybody who could
    /// not already overwrite Islet.exe directly.
    /// </para>
    /// <para>
    /// It has one companion, <c>ISLET_TEST_DATA</c>, which moves %APPDATA%\Islet for
    /// the copy under test and is read by <see cref="Log.Directory"/>. It is honoured
    /// only when this one is set, so the test seam is one switch rather than two.
    /// </para>
    /// </summary>
    public static Uri? Feed => FeedOverride.Value;

    /// <summary>True when the release is being read from the test seam rather than GitHub.</summary>
    public static bool UsingTestFeed => Feed is not null;

    private static Uri? ReadFeedOverride()
    {
        var raw = Environment.GetEnvironmentVariable("ISLET_UPDATE_FEED");
        if (string.IsNullOrWhiteSpace(raw)) return null;

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri))
        {
            // A bare path such as C:\tmp\release.json is the obvious thing to type.
            if (!Uri.TryCreate("file:///" + raw.Trim().Replace('\\', '/'), UriKind.Absolute, out uri))
            {
                Log.Write("ISLET_UPDATE_FEED is not a URL or a path; ignoring it.");
                return null;
            }
        }

        if (!IsLocal(uri))
        {
            Log.Write($"ISLET_UPDATE_FEED points at {uri.Host}, which is neither a local file nor " +
                      "loopback; ignoring it. The test seam is deliberately limited to this machine.");
            return null;
        }

        Log.Write($"Update feed overridden for testing: {uri}");
        return uri;
    }

    /// <summary>
    /// A file on this machine, or a server on this machine. The same rule gates the
    /// feed and every asset URL the feed names, so a local feed cannot hand Islet an
    /// internet URL to download an executable from.
    /// </summary>
    internal static bool IsLocal(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        if (uri.IsFile) return true;
        if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.Ordinal) &&
            !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.Ordinal))
        {
            return false;
        }

        return uri.IsLoopback;
    }

    public static async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (Feed is null && string.IsNullOrWhiteSpace(Repository))
        {
            return new UpdateCheckResult(UpdateOutcome.NotConfigured, null);
        }

        ReleaseFeed feed;
        try
        {
            feed = await ReadReleaseAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Write($"Update check failed: {ex.Message}");
            return new UpdateCheckResult(UpdateOutcome.Unreachable, null);
        }

        using (feed.Document)
        {
            switch (feed.Result)
            {
                case FeedResult.Unreachable:
                    return new UpdateCheckResult(UpdateOutcome.Unreachable, null);

                case FeedResult.NoReleases:
                    Log.Write("No releases published yet, so there is nothing newer to offer.");
                    return new UpdateCheckResult(UpdateOutcome.UpToDate, null);

                default:
                    var update = Choose(feed.Document!.RootElement);
                    if (update is null) return new UpdateCheckResult(UpdateOutcome.UpToDate, null);

                    Log.Write($"Update available: {update.Version.ToString(3)} (running {Current.ToString(3)})");
                    return new UpdateCheckResult(UpdateOutcome.Available, update);
            }
        }
    }

    /// <summary>What a release feed turned out to be. See <see cref="ReadReleaseAsync"/>.</summary>
    internal enum FeedResult
    {
        /// <summary>A feed was read. <see cref="ReleaseFeed.Document"/> holds it.</summary>
        Ok = 0,

        /// <summary>The repository answered, and it has published nothing.</summary>
        NoReleases = 1,

        /// <summary>Nobody answered, or the answer was not one we can use.</summary>
        Unreachable = 2,
    }

    internal readonly record struct ReleaseFeed(FeedResult Result, JsonDocument? Document);

    /// <summary>
    /// Fetches the release list.
    ///
    /// <para>
    /// This asks for <c>/releases</c> and not <c>/releases/latest</c>, which is the
    /// obvious endpoint and the wrong one. <c>/releases/latest</c> answers 404 for a
    /// repository that has published nothing — and 404, byte for byte the same body,
    /// for a repository that does not exist, is private, or whose name we got wrong.
    /// Those are opposite facts: the first means "you are up to date", the second means
    /// "Islet is looking in the wrong place and cannot tell you anything". Collapsing
    /// them would let a typo in <see cref="Repository"/> report "up to date" forever,
    /// which is the exact dishonesty <see cref="UpdateOutcome.Unreachable"/> exists to
    /// prevent. <c>/releases</c> separates them in the same single request: an empty
    /// array is a real answer meaning no releases, and 404 keeps its plain meaning.
    /// Verified against the live API on 20 Dec 2026, before any release existed.
    /// </para>
    /// <para>
    /// The cost is that <c>/releases</c>, unlike <c>/releases/latest</c>, includes
    /// pre-releases and drafts. <see cref="Parse"/> already refuses both, and
    /// <see cref="Choose"/> takes the highest version of what survives, so the filtering
    /// that endpoint did for us is done here instead, where it is visible.
    /// </para>
    /// <para>
    /// Unauthenticated callers get 60 requests an hour per IP address. A once-a-day
    /// check spends one. Rate limiting arrives as 403 or 429, which is Unreachable, and
    /// the scheduler has already stamped the clock by then, so a refusal waits a day
    /// rather than retrying.
    /// </para>
    /// </summary>
    private static async Task<ReleaseFeed> ReadReleaseAsync(CancellationToken cancellationToken)
    {
        if (Feed is { } feed)
        {
            if (feed.IsFile)
            {
                var text = await File.ReadAllTextAsync(feed.LocalPath, cancellationToken).ConfigureAwait(false);
                return new ReleaseFeed(FeedResult.Ok, JsonDocument.Parse(text));
            }

            using var local = NewClient(TimeSpan.FromSeconds(15));
            using var served = await local.GetAsync(feed, cancellationToken).ConfigureAwait(false);
            if (!served.IsSuccessStatusCode)
            {
                Log.Write($"Test feed returned {(int)served.StatusCode}");
                return new ReleaseFeed(FeedResult.Unreachable, null);
            }

            await using var fed = await served.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return new ReleaseFeed(
                FeedResult.Ok,
                await JsonDocument.ParseAsync(fed, cancellationToken: cancellationToken).ConfigureAwait(false));
        }

        using var http = NewClient(TimeSpan.FromSeconds(15));
        http.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        var url = ReleasesUrl(Repository);

        using var response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            Log.Write($"Update check returned {(int)response.StatusCode}");
            return new ReleaseFeed(FeedResult.Unreachable, null);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var document = await JsonDocument
            .ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (IsEmptyList(document.RootElement))
        {
            document.Dispose();
            return new ReleaseFeed(FeedResult.NoReleases, null);
        }

        return new ReleaseFeed(FeedResult.Ok, document);
    }

    private static bool IsEmptyList(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array && root.GetArrayLength() == 0;

    /// <summary>
    /// The one place an outbound request is built, so there is one place to read when
    /// someone wants to know what Islet sends. See the class remarks for why the
    /// User-Agent is a bare constant.
    /// </summary>
    internal static HttpClient NewClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.Add(UserAgent);
        return http;
    }

    /// <summary>
    /// The whole of what Islet says about itself: "Islet".
    ///
    /// <para>
    /// The two-argument constructor, with a null version, is not a style choice. The
    /// one-argument <c>ProductInfoHeaderValue("Islet")</c> means a <i>comment</i>,
    /// which HTTP requires to be parenthesised, so it throws FormatException — "The
    /// format of value 'Islet' is invalid" — at the moment the client is built, which
    /// is to say on every update check and nowhere a test would see it. It was found
    /// by running a real check against a local release, which is the entire argument
    /// for the test seam above.
    /// </para>
    /// </summary>
    internal static ProductInfoHeaderValue UserAgent { get; } = new("Islet", null);

    /// <summary>
    /// Reads whatever the feed turned out to be: the array <c>/releases</c> returns, or
    /// a single release object, which is what a release-event payload and the local test
    /// feed look like. Accepting both means the test seam exercises the same code as the
    /// real endpoint rather than a parallel path that could drift away from it.
    ///
    /// <para>
    /// From an array this takes the <i>highest version</i> that survives
    /// <see cref="Parse"/>, not the first entry. GitHub returns releases newest-created
    /// first, which is usually but not always highest-version first: publish 1.3.0, then
    /// go back and patch 1.2.x, and the newest-created release is the older version.
    /// Ordering by what the tag says beats ordering by when somebody pressed publish.
    /// </para>
    /// </summary>
    internal static UpdateInfo? Choose(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array) return Parse(root);

        UpdateInfo? best = null;
        foreach (var release in root.EnumerateArray())
        {
            if (Parse(release) is { } candidate && (best is null || candidate.Version > best.Version))
            {
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>Reads one GitHub release object. Separated out so the checks can feed it JSON.</summary>
    internal static UpdateInfo? Parse(JsonElement root)
    {
        if (IsTrue(root, "draft") || IsTrue(root, "prerelease")) return null;

        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        if (!TryParseTag(tag, out var version, out _)) return null;
        if (version <= Current) return null;

        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";

        var assets = ReadAssets(root);

        return new UpdateInfo(
            version, tag, page, notes,
            Installer: Pick(assets, "Islet-Setup-", ".exe"),
            Portable: Pick(assets, "Islet-", ".zip"));
    }

    private static bool IsTrue(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static List<(string Name, Uri Url)> ReadAssets(JsonElement root)
    {
        var assets = new List<(string Name, Uri Url)>();
        if (!root.TryGetProperty("assets", out var list) || list.ValueKind != JsonValueKind.Array) return assets;

        foreach (var asset in list.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)) continue;

            // A release read from the test seam may legitimately name file:// or
            // localhost assets; one read from GitHub may not. Without this, a feed
            // that was somehow tampered with could point the download anywhere, and
            // "where did this executable come from" would have no answer in the code.
            if (UsingTestFeed != IsLocal(parsed))
            {
                Log.Write($"Ignoring release asset '{name}': {parsed.Scheme} is not " +
                          (UsingTestFeed ? "local, and the test feed is in use." : "an internet download."));
                continue;
            }

            assets.Add((name, parsed));
        }

        return assets;
    }

    /// <summary>
    /// Finds the one asset whose name starts and ends as given, and the .sha256 beside
    /// it. Matching on shape rather than on the exact version string means a release
    /// whose tag and file names disagree still works; two matches means the release is
    /// not the shape this code understands, and guessing there would be worse than
    /// offering nothing.
    /// </summary>
    private static UpdateAsset? Pick(List<(string Name, Uri Url)> assets, string prefix, string suffix)
    {
        var matches = assets
            .Where(a => a.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                        a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matches.Count != 1)
        {
            if (matches.Count > 1)
            {
                Log.Write($"Release carries {matches.Count} files matching {prefix}*{suffix}; " +
                          "cannot tell which one to install.");
            }

            return null;
        }

        var (name, url) = matches[0];
        var checksumName = name + ".sha256";
        var checksum = assets.FirstOrDefault(
            a => string.Equals(a.Name, checksumName, StringComparison.OrdinalIgnoreCase));

        if (checksum.Url is null) Log.Write($"Release carries {name} but no {checksumName}.");

        return new UpdateAsset(name, url, checksum.Url);
    }

    /// <summary>
    /// Whether <paramref name="tag"/> names a version newer than <paramref name="current"/>.
    ///
    /// <para>
    /// A pre-release is not newer than the release it precedes: "v1.2.0-beta.1" parses
    /// to 1.2.0, which is not greater than 1.2.0, so it loses. That is semver's rule
    /// and it is the one that matters here — the alternative would offer someone
    /// running 1.2.0 a "newer" 1.2.0-beta.1 that is in fact older code.
    /// </para>
    /// <para>A tag that does not parse is never newer than anything.</para>
    /// </summary>
    public static bool IsNewer(Version current, string tag)
    {
        ArgumentNullException.ThrowIfNull(current);
        return TryParseTag(tag, out var version, out _) && version > Normalise(current);
    }

    /// <summary>Accepts "v1.2.3" and "1.2.3", with or without a trailing suffix.</summary>
    public static bool TryParseTag(string tag, out Version version) => TryParseTag(tag, out version, out _);

    internal static bool TryParseTag(string tag, out Version version, out bool isPreRelease)
    {
        version = new Version(0, 0, 0, 0);
        isPreRelease = false;

        if (string.IsNullOrWhiteSpace(tag)) return false;

        var text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];

        var cut = text.IndexOfAny(['-', '+']);
        if (cut >= 0)
        {
            // "+build" is metadata and does not make a version a pre-release; "-beta"
            // does. Both are stripped before the numbers are read either way.
            isPreRelease = text[cut] == '-';
            text = text[..cut];
        }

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

    /// <summary>Four components, so that 0.1.0 and 0.1.0.0 compare equal rather than not.</summary>
    public static Version Normalise(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return new Version(
            version.Major,
            version.Minor,
            Math.Max(version.Build, 0),
            Math.Max(version.Revision, 0));
    }
}
