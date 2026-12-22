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

    /// <summary>What it is, in a sentence.</summary>
    internal required string Why { get; init; }

    /// <summary>
    /// What clearing it costs the person, in their terms: a slower next launch, a
    /// re-login, a rebuild, nothing at all. Required, because a row that cannot say
    /// what it costs is a row nobody can decide about — and "nothing at all" is a
    /// perfectly good answer that somebody still has to have written down.
    /// </summary>
    internal required string Cost { get; init; }

    /// <summary>
    /// Whether it comes back, and how. "By itself, the next time you use it" is the
    /// usual answer; "only if you fetch it again" and "not at all" are the two that
    /// change somebody's mind.
    /// </summary>
    internal required string Comeback { get; init; }

    internal required Removal Removal { get; init; }

    internal required IReadOnlyList<CleanupTarget> Targets { get; init; }

    /// <summary>Which part of the disk survey this belongs under.</summary>
    internal SpaceGroup Group { get; init; } = SpaceGroup.Apps;

    /// <summary>
    /// How much thought the row deserves. Only <see cref="SpaceCaution.Safe"/> rows
    /// are ticked by the "tick the safe ones" button; nothing is ever ticked without
    /// somebody pressing something.
    /// </summary>
    internal SpaceCaution Caution { get; init; } = SpaceCaution.Consider;

    /// <summary>
    /// The command Windows' own tool wants, for a category this process cannot do
    /// itself. Shown — never run — when the folders turn out to be out of reach.
    /// </summary>
    internal string? ManualCommand { get; init; }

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
                      "Anything still open is skipped. Installers are the bulk of it: winget " +
                      "leaves every package it has ever downloaded in here.",
                Cost = "Nothing. A program that still wants one of these files has it open, and " +
                       "an open file is left where it is.",
                Comeback = "Only as new temporary files, the next time something needs one.",
                Group = SpaceGroup.Windows,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = Targets(Path.GetTempPath()),
            },
            new()
            {
                Key = "windows-temp",
                Label = "Temporary files (shared)",
                Why = "The same thing, in the folder programs share. Most of it belongs to " +
                      "accounts other than yours and will be skipped.",
                Cost = "Nothing you will notice.",
                Comeback = "Only as new temporary files.",
                Group = SpaceGroup.Windows,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = Targets(Combine(windows, "Temp")),
            },
            new()
            {
                Key = "crash-dumps",
                Label = "Crash reports",
                Why = "Dumps Windows kept after a program fell over. Only useful to somebody " +
                      "debugging that program, and only for a day or two.",
                Cost = "Nothing, unless you are about to send one to a developer.",
                Comeback = "Only if something crashes again.",
                Group = SpaceGroup.Windows,
                Caution = SpaceCaution.Safe,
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
                Cost = "A few slower page loads inside desktop apps.",
                Comeback = "By itself, as those apps fetch things again.",
                Group = SpaceGroup.Windows,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = Targets(Combine(local, "Microsoft", "Windows", "INetCache")),
            },
            new()
            {
                Key = "thumbnails",
                Label = "Thumbnail and icon caches",
                Why = "Windows rebuilds these the next time you open a folder. Folders look " +
                      "blank for a second or two afterwards.",
                Cost = "A second or two of blank icons the first time you open each folder.",
                Comeback = "By itself, immediately.",
                Group = SpaceGroup.Windows,
                Caution = SpaceCaution.Safe,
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
                Cost = "The first few minutes of a game stutter while it recompiles.",
                Comeback = "By itself, as you use the game again.",
                Group = SpaceGroup.Apps,
                Caution = SpaceCaution.Safe,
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
                Key = "store-caches",
                Label = "Store app caches",
                Why = "The temporary and cache folders Windows gives each Store app. Only the " +
                      "three Windows itself calls temporary are taken — TempState, AC\\Temp and " +
                      "AC\\INetCache. LocalState, where those apps keep your actual data, is not " +
                      "touched and is not on the list.",
                Cost = "Nothing. These are the folders an app is told it may lose at any time.",
                Comeback = "By itself, as you use each app.",
                Group = SpaceGroup.Apps,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Recycle,
                Targets = StoreAppTargets(Combine(local, "Packages")),
            },
            new()
            {
                Key = "edge-cache",
                Label = "Microsoft Edge cache",
                Why = "Pages Edge kept so it need not fetch them again. Signing-in, history " +
                      "and passwords are elsewhere and are not touched.",
                Cost = "Pages load from the network once more each. You stay signed in.",
                Comeback = "By itself, as you browse.",
                Group = SpaceGroup.Browsers,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = ChromiumTargets(Combine(local, "Microsoft", "Edge", "User Data")),
            },
            new()
            {
                Key = "chrome-cache",
                Label = "Google Chrome cache",
                Why = "The same, for Chrome.",
                Cost = "Pages load from the network once more each. You stay signed in.",
                Comeback = "By itself, as you browse.",
                Group = SpaceGroup.Browsers,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = ChromiumTargets(Combine(local, "Google", "Chrome", "User Data")),
            },
            new()
            {
                Key = "brave-cache",
                Label = "Brave cache",
                Why = "The same, for Brave.",
                Cost = "Pages load from the network once more each. You stay signed in.",
                Comeback = "By itself, as you browse.",
                Group = SpaceGroup.Browsers,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = ChromiumTargets(
                    Combine(local, "BraveSoftware", "Brave-Browser", "User Data")),
            },
            new()
            {
                Key = "vivaldi-cache",
                Label = "Vivaldi cache",
                Why = "The same, for Vivaldi.",
                Cost = "Pages load from the network once more each. You stay signed in.",
                Comeback = "By itself, as you browse.",
                Group = SpaceGroup.Browsers,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = ChromiumTargets(Combine(local, "Vivaldi", "User Data")),
            },
            new()
            {
                Key = "opera-cache",
                Label = "Opera cache",
                Why = "The same, for Opera and Opera GX, which keep their caches one level " +
                      "up from where the other Chromium browsers do.",
                Cost = "Pages load from the network once more each. You stay signed in.",
                Comeback = "By itself, as you browse.",
                Group = SpaceGroup.Browsers,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = OperaTargets(Combine(local, "Opera Software")),
            },
            new()
            {
                Key = "firefox-cache",
                Label = "Firefox cache",
                Why = "Firefox keeps its cache per profile, in a folder called cache2. " +
                      "Bookmarks, history and logins live elsewhere and are not touched.",
                Cost = "Pages load from the network once more each. You stay signed in.",
                Comeback = "By itself, as you browse.",
                Group = SpaceGroup.Browsers,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = FirefoxTargets(Combine(local, "Mozilla", "Firefox", "Profiles")),
            },
            new()
            {
                Key = "windows-update",
                Label = "Finished Windows Update downloads",
                Why = "Installers for updates that have already been applied. Windows " +
                      "normally clears these itself, eventually.",
                Cost = "Nothing, once the updates are installed. An update part-way through " +
                       "would have to download again.",
                Comeback = "Only when Windows next downloads an update.",
                Group = SpaceGroup.Windows,
                Caution = SpaceCaution.Consider,

                // Windows holds this folder open through the update service, so an
                // ordinary account usually cannot clear it. When that happens the
                // row degrades into this command rather than pretending.
                ManualCommand = "net stop wuauserv && rd /s /q %SystemRoot%\\SoftwareDistribution\\Download && net start wuauserv",
                Removal = Removal.Outright,
                Targets = Targets(Combine(windows, "SoftwareDistribution", "Download")),
            },
            new()
            {
                Key = "npm-cache",
                Label = "npm cache",
                Why = "Packages npm keeps so it need not fetch them again.",
                Cost = "The next npm install downloads instead of copying.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(
                    Combine(local, "npm-cache"),
                    Combine(roaming, "npm-cache")),
            },
            new()
            {
                Key = "yarn-cache",
                Label = "Yarn cache",
                Why = "The same, for Yarn.",
                Cost = "The next yarn install downloads instead of copying.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(Combine(local, "Yarn", "Cache")),
            },
            new()
            {
                Key = "pnpm-store",
                Label = "pnpm store",
                Why = "pnpm's shared store. Every pnpm project on this machine hard-links out " +
                      "of it, so clearing it makes every one of them fetch again.",
                Cost = "The next pnpm install in every project downloads again.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Careful,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(Combine(local, "pnpm-store")),
            },
            new()
            {
                Key = "pip-cache",
                Label = "pip cache",
                Why = "Wheels pip keeps so it need not build or fetch them again.",
                Cost = "The next pip install downloads, and may rebuild, instead of copying.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(
                    Combine(local, "pip", "cache"),
                    Combine(local, "pip", "Cache")),
            },
            new()
            {
                Key = "uv-cache",
                Label = "uv cache",
                Why = "The same, for uv.",
                Cost = "The next uv sync downloads instead of copying.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(Combine(local, "uv", "cache")),
            },
            new()
            {
                Key = "nuget-http",
                Label = "NuGet download cache",
                Why = "NuGet's copy of what it fetched over HTTP. Separate from the packages " +
                      "themselves, and safe to lose.",
                Cost = "A slower first restore.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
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
                Cost = "The next build of every .NET project here restores from the network.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Careful,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(Combine(profile, ".nuget", "packages")),
            },
            new()
            {
                Key = "gradle-cache",
                Label = "Gradle caches",
                Why = "What Gradle keeps so a build need not fetch its dependencies again, " +
                      "plus its compiled build scripts.",
                Cost = "The next Gradle build downloads its dependencies again.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(Combine(profile, ".gradle", "caches")),
            },
            new()
            {
                Key = "maven-cache",
                Label = "Maven repository",
                Why = "Every jar Maven has downloaded for any project on this machine.",
                Cost = "The next Maven build downloads them again.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(Combine(profile, ".m2", "repository")),
            },
            new()
            {
                Key = "cargo-cache",
                Label = "Cargo registry cache",
                Why = "The crates Cargo has downloaded and unpacked. Not your own code and " +
                      "not your lockfiles.",
                Cost = "The next cargo build downloads and unpacks them again.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(
                    Combine(profile, ".cargo", "registry", "cache"),
                    Combine(profile, ".cargo", "registry", "src")),
            },
            new()
            {
                Key = "go-modcache",
                Label = "Go module cache",
                Why = "Go's downloaded modules. Written read-only on purpose, so some of it " +
                      "will refuse to go — what refuses is reported rather than forced.",
                Cost = "The next go build downloads them again.",
                Comeback = "Only over the network.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Consider,
                Removal = Removal.Outright,
                Redownloads = true,
                Targets = Targets(Combine(profile, "go", "pkg", "mod", "cache", "download")),
            },
            new()
            {
                Key = "vscode-cache",
                Label = "Visual Studio Code caches",
                Why = "Code's own caches and logs. Extensions, settings and anything you have " +
                      "open are elsewhere and are not touched.",
                Cost = "A slower first launch.",
                Comeback = "By itself, the next time Code runs.",
                Group = SpaceGroup.Developer,
                Caution = SpaceCaution.Safe,
                Removal = Removal.Outright,
                Targets = Targets(
                    Combine(roaming, "Code", "Cache"),
                    Combine(roaming, "Code", "CachedData"),
                    Combine(roaming, "Code", "Code Cache"),
                    Combine(roaming, "Code", "GPUCache"),
                    Combine(roaming, "Code", "logs")),
            },
            new()
            {
                Key = "recycle-bin",
                Label = "Recycle Bin",
                Why = "Everything you have deleted and not yet got back. This one is final.",
                Cost = "Everything in it is gone for good, including anything this page put " +
                       "there a moment ago.",
                Comeback = "Not at all.",
                Group = SpaceGroup.Bin,
                Caution = SpaceCaution.Consider,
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

    /// <summary>
    /// Opera keeps its cache folders directly under the profile rather than in a
    /// per-profile subfolder, and ships under two names. Both are fixed paths.
    /// </summary>
    private static List<CleanupTarget> OperaTargets(string? operaSoftware)
    {
        var targets = new List<CleanupTarget>();
        if (string.IsNullOrWhiteSpace(operaSoftware)) return targets;

        foreach (var edition in new[] { "Opera Stable", "Opera GX Stable" })
        {
            foreach (var folder in new[] { "Cache", "Code Cache", "GPUCache", "ShaderCache" })
            {
                targets.Add(new CleanupTarget(Path.Combine(operaSoftware, edition, folder)));
            }
        }

        return targets;
    }

    /// <summary>
    /// Firefox names its profile folders itself and there is no fixed list of them,
    /// so the folders are read — but only one name is taken from inside each, and
    /// it is the one Firefox documents as its cache.
    /// </summary>
    private static List<CleanupTarget> FirefoxTargets(string? profilesRoot)
    {
        var targets = new List<CleanupTarget>();
        if (string.IsNullOrWhiteSpace(profilesRoot)) return targets;

        foreach (var profile in Subfolders(profilesRoot))
        {
            targets.Add(new CleanupTarget(Path.Combine(profile, "cache2")));
            targets.Add(new CleanupTarget(Path.Combine(profile, "startupCache")));
        }

        return targets;
    }

    /// <summary>
    /// A Store app's three throwaway folders, for every package installed.
    ///
    /// The names are not a guess and not a pattern: they are the three folders the
    /// Windows app model itself defines as temporary or cache, which an app is told
    /// may be emptied at any time. <c>LocalState</c> — where a Store app keeps the
    /// things you would miss — is deliberately not among them, and because the
    /// allowlist is built from exactly these roots, nothing can reach it.
    /// </summary>
    private static List<CleanupTarget> StoreAppTargets(string? packages)
    {
        var targets = new List<CleanupTarget>();
        if (string.IsNullOrWhiteSpace(packages)) return targets;

        foreach (var package in Subfolders(packages))
        {
            targets.Add(new CleanupTarget(Path.Combine(package, "TempState")));
            targets.Add(new CleanupTarget(Path.Combine(package, "AC", "Temp")));
            targets.Add(new CleanupTarget(Path.Combine(package, "AC", "INetCache")));
        }

        return targets;
    }

    /// <summary>
    /// The subfolders of a folder, or nothing if it cannot be read. Used only where
    /// the names below it are chosen by somebody else — a browser profile, a Store
    /// package identity — and a fixed name is then appended to each.
    /// </summary>
    private static List<string> Subfolders(string root)
    {
        try
        {
            return Directory.Exists(root) ? [.. Directory.EnumerateDirectories(root)] : [];
        }
        catch (UnauthorizedAccessException) { return []; }
        catch (IOException) { return []; }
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
