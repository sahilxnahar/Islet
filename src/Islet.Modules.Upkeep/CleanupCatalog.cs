// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep;

/// <summary>How a category's contents leave.</summary>
internal enum Removal
{
    /// <summary>To the Recycle Bin, where it can be fetched back.</summary>
    Recycle = 0,

    /// <summary>
    /// Deleted. Only for things where the Recycle Bin would be theatre: moving five
    /// gigabytes of temporary files into the Recycle Bin frees nothing at all, it
    /// just puts the same bytes somewhere else and reports a number.
    /// </summary>
    Outright = 1,
}

/// <summary>
/// One place a category clears, and — when the folder holds more than cache — the
/// fixed list of file names it is allowed to take from it.
/// </summary>
/// <param name="Root">The folder. Its own contents go; the folder itself stays.</param>
/// <param name="FileNames">
/// Null to clear everything inside <paramref name="Root"/>. Otherwise the only
/// top-level names that may be removed, as literal names or a single leading or
/// trailing <c>*</c>. This is not a heuristic about what looks like junk: it is
/// a written-down list of the four file names Windows uses for its thumbnail and
/// icon caches, in a folder that also holds things that are not caches.
/// </param>
internal sealed record CleanupTarget(string Root, IReadOnlyList<string>? FileNames = null);

/// <summary>A tickable line on the cleanup page.</summary>
internal sealed class CleanupCategory
{
    internal required string Key { get; init; }

    internal required string Label { get; init; }

    /// <summary>What it is and what losing it costs, in a sentence.</summary>
    internal required string Why { get; init; }

    internal required Removal Removal { get; init; }

    internal required IReadOnlyList<CleanupTarget> Targets { get; init; }

    /// <summary>
    /// A category that is correct to offer but expensive to accept — everything in
    /// it comes back over the network. Shown apart from the rest.
    /// </summary>
    internal bool Redownloads { get; init; }

    /// <summary>The Recycle Bin is not a folder walk; it has its own two calls.</summary>
    internal bool IsRecycleBin { get; init; }
}

/// <summary>
/// The list. Everything this module will ever delete is named here, and nothing
/// that is not named here can be reached: <see cref="Allowlist"/> is built from
/// these roots and from nothing else.
///
/// What is deliberately absent is as much the point as what is present:
///
///   * No "files older than N days" anywhere. A sweep over arbitrary folders by age
///     is how cleaners eat work in progress.
///   * No glob of the home directory, no scan for folders named "cache", no
///     scoring of what looks temporary.
///   * No RAM cleaner. See the README; the short version is that it is a lie with
///     a progress bar.
///   * No registry cleaning, no "system junk", no prefetch. The first two are
///     snake oil and the third makes the machine slower for a week.
///
/// Every root below is somewhere a program puts bytes it is prepared to lose, and
/// every one was checked for existence and writability on a real machine before it
/// was written down. Several are not reachable without administrator rights, which
/// this module does not ask for and will not have; those show on the page as
/// unavailable, with the reason, rather than quietly vanishing.
/// </summary>
internal static class CleanupCatalog
{
    /// <summary>The browser cache folders, by name. Fixed list, not a search.</summary>
    private static readonly string[] ChromiumCacheFolders =
    [
        "Cache",
        "Code Cache",
        "GPUCache",
        "ShaderCache",
        "GrShaderCache",
        "DawnGraphiteCache",
        "DawnWebGPUCache",
        "Service Worker\\CacheStorage",
    ];

    /// <summary>Builds the categories for this machine.</summary>
    internal static IReadOnlyList<CleanupCategory> Build()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        var list = new List<CleanupCategory>
        {
            new()
            {
                Key = "user-temp",
                Label = "Temporary files (your account)",
                Why = "What programs write while they work and mean to tidy up afterwards. " +
                      "Anything still open is skipped.",
                Removal = Removal.Outright,
                Targets = Targets(Path.GetTempPath()),
            },
            new()
            {
                Key = "windows-temp",
                Label = "Temporary files (shared)",
                Why = "The same thing, in the folder programs share. Most of it belongs to " +
                      "accounts other than yours and will be skipped.",
                Removal = Removal.Outright,
                Targets = Targets(Combine(windows, "Temp")),
            },
            new()
            {
                Key = "crash-dumps",
                Label = "Crash reports",
                Why = "Dumps Windows kept after a program fell over. Only useful to somebody " +
                      "debugging that program, and only for a day or two.",
                Removal = Removal.Recycle,
                Targets = Targets(
                    Combine(local, "CrashDumps"),
                    Combine(local, "Microsoft", "Windows", "WER"),
                    Combine(programData, "Microsoft", "Windows", "WER")),
            },
            new()
            {
                Key = "inet-cache",
                Label = "Web cache (Windows)",
                Why = "Pages and files cached by the part of Windows that still thinks it is " +
                      "Internet Explorer. Used by installers and some desktop apps.",
                Removal = Removal.Outright,
                Targets = Targets(Combine(local, "Microsoft", "Windows", "INetCache")),
            },
            new()
            {
                Key = "thumbnails",
                Label = "Thumbnail and icon caches",
                Why = "Windows rebuilds these the next time you open a folder. Folders look " +
                      "blank for a second or two afterwards.",
                Removal = Removal.Outright,

                // The Explorer folder is not a cache folder. It holds these four
                // families of cache file and other things that are not caches, so
                // this is the one target with a name list rather than "everything
                // inside".
                Targets = NamedTargets(
                    Combine(local, "Microsoft", "Windows", "Explorer"),
                    "thumbcache_*.db", "iconcache_*.db", "ExplorerStartupLog*.etl"),
            },
            new()
            {
                Key = "shader-cache",
                Label = "Graphics shader caches",
                Why = "Compiled shaders for games and anything that draws with Direct3D. " +
                      "Rebuilt on demand; the first run after is a little slower.",
                Removal = Removal.Outright,
                Targets = Targets(
                    Combine(local, "D3DSCache"),
                    Combine(local, "NVIDIA", "DXCache"),
                    Combine(local, "NVIDIA", "GLCache"),
                    Combine(local, "AMD", "DxCache"),
                    Combine(local, "Intel", "ShaderCache")),
            },
            new()
            {
                Key = "edge-cache",
                Label = "Microsoft Edge cache",
                Why = "Pages Edge kept so it need not fetch them again. Signing-in, history " +
                      "and passwords are elsewhere and are not touched.",
                Removal = Removal.Outright,
                Targets = ChromiumTargets(Combine(local, "Microsoft", "Edge", "User Data")),
            },
            new()
            {
                Key = "chrome-cache",
                Label = "Google Chrome cache",
                Why = "The same, for Chrome.",
                Removal = Removal.Outright,
                Targets = ChromiumTargets(Combine(local, "Google", "Chrome", "User Data")),
            },
            new()
            {
                Key = "brave-cache",
                Label = "Brave cache",
                Why = "The same, for Brave.",
                Removal = Removal.Outright,
                Targets = ChromiumTargets(
                    Combine(local, "BraveSoftware", "Brave-Browser", "User Data")),
            },
            new()
            {
                Key = "windows-update",
                Label = "Finished Windows Update downloads",
                Why = "Installers for updates that have already been applied. Windows " +
                      "normally clears these itself, eventually.",
                Removal = Removal.Outright,
                Targets = Targets(Combine(windows, "SoftwareDistribution", "Download")),
            },
            new()
            {
                Key = "npm-cache",
                Label = "npm cache",
                Why = "Packages npm keeps so it need not fetch them again.",
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(
                    Combine(local, "npm-cache"),
                    Combine(roaming, "npm-cache")),
            },
            new()
            {
                Key = "pip-cache",
                Label = "pip cache",
                Why = "Wheels pip keeps so it need not build or fetch them again.",
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(
                    Combine(local, "pip", "cache"),
                    Combine(local, "pip", "Cache")),
            },
            new()
            {
                Key = "nuget-http",
                Label = "NuGet download cache",
                Why = "NuGet's copy of what it fetched over HTTP. Separate from the packages " +
                      "themselves, and safe to lose.",
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(
                    Combine(local, "NuGet", "v3-cache"),
                    Combine(local, "NuGet", "plugins-cache")),
            },
            new()
            {
                Key = "nuget-packages",
                Label = "NuGet packages folder",
                Why = "Every package every project on this machine has restored. Large, and " +
                      "it all comes back — but the next build of every one of those projects " +
                      "has to download it again first.",
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(Combine(profile, ".nuget", "packages")),
            },
            new()
            {
                Key = "recycle-bin",
                Label = "Recycle Bin",
                Why = "Everything you have deleted and not yet got back. This one is final.",
                Removal = Removal.Outright,
                IsRecycleBin = true,
                Targets = [],
            },
        };

        return list;
    }

    /// <summary>
    /// The allowlist for a set of categories. Built from the categories' own roots
    /// and nothing else, so there is exactly one place a path can get onto it.
    /// </summary>
    internal static Allowlist AllowlistFor(IEnumerable<CleanupCategory> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);

        return Allowlist.Of(categories.SelectMany(c => c.Targets).Select(t => t.Root));
    }

    // ---- building paths ----

    private static IReadOnlyList<CleanupTarget> NamedTargets(string? root, params string[] names) =>
        string.IsNullOrWhiteSpace(root) ? [] : [new CleanupTarget(root, names)];

    /// <summary>
    /// Path.GetTempPath() comes back with a trailing separator and the rest do not,
    /// so they are trimmed here. It is cosmetic in the allowlist, which trims both
    /// sides anyway, but a list of roots that is tidy is a list somebody will read.
    /// </summary>
    private static string Tidy(string root) =>
        root.Length > 3 ? root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : root;

    private static IReadOnlyList<CleanupTarget> Targets(params string?[] roots) =>
        [.. roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => new CleanupTarget(Tidy(r!)))];

    /// <summary>
    /// A Chromium browser keeps its caches per profile, and the profiles are named
    /// by the browser, not by us. The names are still not a search: a folder counts
    /// as a profile only if it is called <c>Default</c> or <c>Profile</c> followed by
    /// digits, and only the fixed cache folder names below it are taken. The result
    /// still has to pass the allowlist like anything else.
    /// </summary>
    private static List<CleanupTarget> ChromiumTargets(string? userData)
    {
        if (string.IsNullOrWhiteSpace(userData)) return [];

        var targets = new List<CleanupTarget>();

        foreach (var profile in ChromiumProfiles(userData))
        {
            foreach (var folder in ChromiumCacheFolders)
            {
                targets.Add(new CleanupTarget(Path.Combine(profile, folder)));
            }
        }

        return targets;
    }

    private static List<string> ChromiumProfiles(string userData)
    {
        var profiles = new List<string>();

        try
        {
            if (!Directory.Exists(userData)) return profiles;

            foreach (var directory in Directory.EnumerateDirectories(userData))
            {
                if (IsProfileFolderName(Path.GetFileName(directory))) profiles.Add(directory);
            }
        }
        catch (UnauthorizedAccessException) { /* no profiles we may read */ }
        catch (IOException) { /* ditto */ }

        return profiles;
    }

    /// <summary><c>Default</c>, or <c>Profile</c> and a number. Nothing else.</summary>
    internal static bool IsProfileFolderName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.Equals("Default", StringComparison.Ordinal)) return true;

        const string prefix = "Profile ";
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) return false;

        var rest = name[prefix.Length..];
        if (rest.Length == 0) return false;

        foreach (var c in rest)
        {
            if (!char.IsAsciiDigit(c)) return false;
        }

        return true;
    }

    private static string? Combine(string? first, params string[] rest)
    {
        if (string.IsNullOrWhiteSpace(first)) return null;

        var path = first;
        foreach (var part in rest) path = Path.Combine(path, part);
        return path;
    }
}
