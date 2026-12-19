// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep;

/// <summary>
/// The only thing standing between this module and somebody's work.
///
/// Every cleaner that has ever eaten a user's documents did it the same way: it
/// grew a rule. "Files older than N days", "anything matching *.tmp", "folders that
/// look like caches". A rule is a guess about what a path means, and a guess is
/// wrong eventually — usually on the one machine where the guess costs a thesis.
///
/// So there is no rule here. There is a list. A path is deleted only when it is one
/// of the roots on that list, or sits beneath one. Everything else is refused, and
/// refusing is the default: <see cref="IsAllowed"/> returns false for anything it
/// cannot positively place inside a root, including every path it fails to
/// understand. There is no branch in this file that turns an error into a yes.
///
/// Three things make "sits beneath a root" harder than string comparison, and all
/// three are checked:
///
///   * <c>..</c> walks out of a root. Canonicalising first handles it, but a path
///     carrying a <c>..</c> segment at all is refused outright before that, because
///     nothing this module generates ever contains one and a path that does has
///     come from somewhere it should not have.
///   * A junction or symbolic link inside a root points anywhere the person liked.
///     <c>%TEMP%\x</c> can be a junction to <c>C:\Users\sahil\Documents</c>, and
///     deleting "beneath %TEMP%" would then delete their documents. Every component
///     of the path is resolved to its final target before the comparison, and so is
///     every root, so the two sides are both physical paths.
///   * <c>C:\...\Temp</c> is not a prefix of <c>C:\...\Temp2</c> in any sense worth
///     having, but it is in <c>StartsWith</c>. The containment test requires a
///     directory separator at the join.
/// </summary>
/// <summary>
/// Which of the two sets of rules a list was built under.
///
/// There is one gate in this module and there will go on being one. This says
/// which rules admitted a root and, because of that, which extra rules a candidate
/// beneath it has to clear. Everything else — resolving links, the <c>..</c>
/// refusal, the containment test, the places that are never touched — is the same
/// code in both cases, deliberately, because that code is the part that has been
/// got right.
/// </summary>
internal enum RootKind
{
    /// <summary>
    /// A cleanup root from the catalogue: a specific cache folder, deep in the
    /// tree, whose whole contents this module may remove.
    /// </summary>
    Cleanup,

    /// <summary>
    /// A container the uninstaller may look inside — <c>%APPDATA%</c> and its two
    /// siblings. A container is not a cleanup root and is never treated as one: it
    /// cannot be deleted, nothing directly beneath it is deleted without somebody
    /// ticking it, and the candidate still has to clear the depth floor and the
    /// never-touched set on its own account. See <see cref="IsSafeLeftoverContainer"/>
    /// for why the widening is needed and what was added to pay for it.
    /// </summary>
    LeftoverContainer,
}

internal sealed class Allowlist
{
    private readonly List<string> _roots;
    private readonly RootKind _kind;

    private Allowlist(List<string> roots, RootKind kind)
    {
        _roots = roots;
        _kind = kind;
    }

    /// <summary>The roots, fully resolved. Empty is a valid state: it refuses everything.</summary>
    internal IReadOnlyList<string> Roots => _roots;

    /// <summary>Which rules admitted these roots, and which rules the candidates face.</summary>
    internal RootKind Kind => _kind;

    /// <summary>
    /// Builds an allowlist from candidate roots, dropping any that fail
    /// <see cref="IsSafeRoot"/>. A root that cannot be resolved is dropped rather
    /// than kept unresolved — an unresolved root would be compared against resolved
    /// candidates and would quietly never match, which is the same answer by luck
    /// instead of by design.
    /// </summary>
    internal static Allowlist Of(IEnumerable<string> candidates) =>
        Build(candidates, RootKind.Cleanup);

    /// <summary>
    /// Builds the list the uninstaller's leftover hunt runs against: the handful of
    /// containers an application's own data lives directly inside.
    ///
    /// Pass nothing for the real ones. The argument exists so the checks can build a
    /// container under <c>%TEMP%</c> and test the rules without depending on what
    /// this machine happens to have in <c>%APPDATA%</c>.
    /// </summary>
    internal static Allowlist OfLeftoverContainers(IEnumerable<string>? candidates = null) =>
        Build(candidates ?? LeftoverContainers(), RootKind.LeftoverContainer);

    private static Allowlist Build(IEnumerable<string> candidates, RootKind kind)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var roots = new List<string>();
        foreach (var candidate in candidates)
        {
            var resolved = Resolve(candidate);
            if (resolved is null) continue;
            if (!IsSafeRootFor(kind, resolved)) continue;
            if (!roots.Contains(resolved, StringComparer.OrdinalIgnoreCase)) roots.Add(resolved);
        }

        return new Allowlist(roots, kind);
    }

    /// <summary>
    /// True when <paramref name="path"/> is one of the roots or sits beneath one,
    /// after both sides have been fully resolved. False for everything else,
    /// including every path that throws on the way.
    /// </summary>
    internal bool IsAllowed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (HasDotDotSegment(path)) return false;

        var resolved = Resolve(path);
        if (resolved is null) return false;

        // A root that is not itself safe cannot make anything beneath it safe. The
        // check is repeated here rather than trusted from construction, because the
        // disk can change underneath us: a root that was a plain folder when the
        // list was built can be a junction to somewhere else by the time we delete.
        foreach (var root in _roots)
        {
            if (!IsSafeRootFor(_kind, root)) continue;
            if (!IsWithin(resolved, root)) continue;

            if (_kind == RootKind.Cleanup) return true;

            // A container is not a cleanup root, so being inside one is not on its
            // own enough. The candidate must be strictly below it — the container
            // itself is never deletable — and must clear, on its own account, the
            // depth floor and the never-touched set that a cleanup root had to
            // clear at construction. Nothing is relaxed here; the only thing the
            // widening bought was permission to look inside %APPDATA%.
            if (IsWithin(root, resolved)) return false;

            return IsSafeLeftoverCandidate(resolved);
        }

        return false;
    }

    /// <summary>
    /// True when <paramref name="candidate"/> is the same path as
    /// <paramref name="root"/> or lies inside it. Both must already be resolved.
    /// </summary>
    internal static bool IsWithin(string candidate, string root)
    {
        if (string.IsNullOrEmpty(candidate) || string.IsNullOrEmpty(root)) return false;

        var a = TrimEndSeparator(candidate);
        var b = TrimEndSeparator(root);

        if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;

        return a.Length > b.Length
            && a.StartsWith(b, StringComparison.OrdinalIgnoreCase)
            && (a[b.Length] == Path.DirectorySeparatorChar || a[b.Length] == Path.AltDirectorySeparatorChar);
    }

    /// <summary>
    /// Whether a path is allowed to be a root at all.
    ///
    /// This is the check that catches a root built from an environment variable that
    /// was empty. <c>Path.Combine(someEmptyVariable, "Temp")</c> does not produce a
    /// harmless mistake; it produces a relative path that resolves against whatever
    /// the working directory happens to be. Everything shallow, everything that is a
    /// place people keep things, and everything belonging to Windows itself is
    /// refused by name.
    /// </summary>
    internal static bool IsSafeRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (HasDotDotSegment(path)) return false;
        if (!Path.IsPathFullyQualified(path)) return false;

        var trimmed = TrimEndSeparator(path);

        // A drive root, a UNC share root, or anything else with no folder to speak of.
        var root = Path.GetPathRoot(trimmed);
        if (string.IsNullOrEmpty(root)) return false;
        if (TrimEndSeparator(root).Equals(trimmed, StringComparison.OrdinalIgnoreCase)) return false;

        // Three segments counting the drive — so two below the drive root. Not a rule
        // about junk; a floor that keeps a mistake in the catalogue from naming
        // something shallow. It cannot be raised: C:\Windows\Temp is a real root and
        // sits exactly on the floor. So C:\Users\someone-else clears it on depth alone
        // and is refused only when it is this user, by NeverTouched — which is all the
        // catalogue can ever produce, since every root it builds comes from this user's
        // own environment.
        if (DepthOf(trimmed) < 3) return false;

        // Somewhere people keep things. Refused as a root, refused beneath one, and
        // refused as an ancestor of one.
        foreach (var forbidden in NeverTouched())
        {
            if (IsWithin(trimmed, forbidden)) return false;
            if (IsWithin(forbidden, trimmed)) return false;
        }

        // A container. C:\Windows is not a root, but C:\Windows\Temp is; %LOCALAPPDATA%
        // is not a root, but %LOCALAPPDATA%\npm-cache is. So the path itself is refused,
        // and so is anything above it, but beneath is the whole point.
        foreach (var container in NeverTheRootItself())
        {
            if (IsWithin(container, trimmed)) return false;
        }

        return true;
    }

    /// <summary>Root admission, by the rules of the list being built.</summary>
    internal static bool IsSafeRootFor(RootKind kind, string? path) =>
        kind == RootKind.Cleanup ? IsSafeRoot(path) : IsSafeLeftoverContainer(path);

    /// <summary>
    /// Whether a path may be a container for the uninstaller's leftover hunt.
    ///
    /// This is a deliberate widening of <see cref="IsSafeRoot"/> and the only one in
    /// this module, so it is worth being plain about what it opens and what pays
    /// for it.
    ///
    /// <para>
    /// What it opens: <see cref="IsSafeRoot"/> refuses <c>%APPDATA%</c>,
    /// <c>%LOCALAPPDATA%</c> and <c>%ProgramData%</c> outright, as containers too
    /// broad to be a cleanup root, and refuses <c>C:\ProgramData</c> a second time
    /// on depth. That is right for the cleanup page, whose catalogue names specific
    /// cache folders deep in the tree. It is too narrow for an uninstaller, because
    /// the leftover an uninstaller is looking for is <em>exactly</em> a folder
    /// sitting directly in one of those three.
    /// </para>
    ///
    /// <para>
    /// What pays for it: a container is never a deletion target. It is only a place
    /// to look. <see cref="IsAllowed"/> refuses the container itself, and every
    /// candidate found inside one has to clear
    /// <see cref="IsSafeLeftoverCandidate"/> — the same depth floor and the same
    /// never-touched set a cleanup root faced — on its own account. On top of that
    /// the uninstaller refuses by name the shared folders that live in these
    /// containers and belong to nobody, refuses anything that is a link, and will
    /// not delete a single thing that has not been ticked by hand.
    /// </para>
    ///
    /// <para>
    /// The list is fixed, built from this user's own environment, and does not grow
    /// from anything an application says about itself. An installer that records
    /// <c>D:\Games\Thing</c> as its install location does not thereby get
    /// <c>D:\Games</c> added to anything.
    /// </para>
    /// </summary>
    internal static bool IsSafeLeftoverContainer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (HasDotDotSegment(path)) return false;
        if (!Path.IsPathFullyQualified(path)) return false;

        var trimmed = TrimEndSeparator(path);

        // Still never a drive root or a share root. "Look inside %APPDATA%" is a
        // widening; "look inside C:\" is a different program.
        var root = Path.GetPathRoot(trimmed);
        if (string.IsNullOrEmpty(root)) return false;
        if (TrimEndSeparator(root).Equals(trimmed, StringComparison.OrdinalIgnoreCase)) return false;

        // Only these three, matched exactly. Not "something that looks like them",
        // not "anything two levels down" — the three folders Windows itself tells
        // us about, and nothing else, whatever is passed in.
        foreach (var container in LeftoverContainers())
        {
            if (TrimEndSeparator(container).Equals(trimmed, StringComparison.OrdinalIgnoreCase)) return true;
        }

        // A container made for a check, under %TEMP%. It gets in only by being a
        // path that would pass the cleanup rules anyway, so the seam cannot be used
        // to widen the real thing: a test container is a legal cleanup root.
        return IsSafeRoot(trimmed);
    }

    /// <summary>
    /// Whether something found inside a container may be offered for deletion.
    ///
    /// Everything <see cref="IsSafeRoot"/> enforces about depth and about the places
    /// nobody touches, applied to the candidate rather than to the root above it.
    /// Take the container away and this is the same test by the same code.
    /// </summary>
    internal static bool IsSafeLeftoverCandidate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (HasDotDotSegment(path)) return false;
        if (!Path.IsPathFullyQualified(path)) return false;

        var trimmed = TrimEndSeparator(path);

        var root = Path.GetPathRoot(trimmed);
        if (string.IsNullOrEmpty(root)) return false;
        if (TrimEndSeparator(root).Equals(trimmed, StringComparison.OrdinalIgnoreCase)) return false;

        // The same floor, to the character: three segments counting the drive.
        if (DepthOf(trimmed) < 3) return false;

        // The same never-touched set, in both directions.
        foreach (var forbidden in NeverTouched())
        {
            if (IsWithin(trimmed, forbidden)) return false;
            if (IsWithin(forbidden, trimmed)) return false;
        }

        return true;
    }

    /// <summary>
    /// The three places an application's own data sits directly inside. Built from
    /// what Windows says the folders are, never from a path an installer wrote.
    /// </summary>
    internal static IReadOnlyList<string> LeftoverContainers()
    {
        var containers = new List<string>();

        foreach (var folder in new[]
        {
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.CommonApplicationData,
        })
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path)) containers.Add(TrimEndSeparator(path));
        }

        return containers;
    }

    /// <summary>
    /// The one hole in the never-touched set, cut on purpose and cut narrow.
    ///
    /// The user's Startup folder is in <see cref="NeverTouched"/>, and for the
    /// cleanup page it should be: a cleaner that sweeps Startup is a cleaner that
    /// stops something launching with no explanation. But a shortcut left behind in
    /// it by a program that is no longer installed is one of the leftovers an
    /// uninstaller is most obviously for — it is the one the person actually
    /// notices, as an error at every sign-in.
    ///
    /// So this allows exactly one shape and refuses everything else: a file, a
    /// direct child of <em>this user's</em> Startup folder, named <c>.lnk</c> or
    /// <c>.url</c>, which is not itself a link to somewhere else. Not the folder,
    /// not a subfolder, not anything in the all-users Startup folder (which needs
    /// administrator rights this app does not take), and not a file of any other
    /// kind. The caller has its own rule on top: the shortcut has to point at the
    /// program that was just removed.
    /// </summary>
    internal static bool IsAllowedStartupShortcut(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (HasDotDotSegment(path)) return false;
        if (!Path.IsPathFullyQualified(path)) return false;

        var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if (string.IsNullOrWhiteSpace(startup)) return false;

        var extension = Path.GetExtension(path);
        if (!extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".url", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Resolved on both sides, as everywhere else: the Startup folder is itself
        // a junction on a machine whose profile has been moved. A shortcut that
        // resolves out of the folder — because the file is a symbolic link to
        // somewhere else — lands outside and is refused by the containment test.
        var resolvedStartup = Resolve(startup);
        var resolved = Resolve(path);
        if (resolvedStartup is null || resolved is null) return false;

        var parent = Path.GetDirectoryName(resolved);
        if (parent is null) return false;

        if (!TrimEndSeparator(parent).Equals(TrimEndSeparator(resolvedStartup), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // It must be a file that is there. A directory called "x.lnk" is not a
        // shortcut, and nothing is removed on the strength of a name alone.
        try
        {
            if (Directory.Exists(resolved)) return false;
            if (!File.Exists(resolved)) return false;

            var info = new FileInfo(resolved);
            return (info.Attributes & FileAttributes.ReparsePoint) == 0;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Segments counting the drive, so <c>C:\a\b</c> is three.</summary>
    internal static int DepthOf(string path) =>
        string.IsNullOrEmpty(path)
            ? 0
            : path.Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>
    /// Places this module will not go, at any depth, in either direction. Mostly
    /// where people keep work, plus the parts of Windows that are Windows.
    /// </summary>
    private static IEnumerable<string> NeverTouched()
    {
        foreach (var folder in new[]
        {
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.Favorites,
            Environment.SpecialFolder.System,
            Environment.SpecialFolder.SystemX86,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.Startup,
            Environment.SpecialFolder.CommonStartup,
            Environment.SpecialFolder.Fonts,
        })
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path)) yield return TrimEndSeparator(path);
        }

        // Downloads has no SpecialFolder member, and it is the folder people are most
        // likely to think of as junk and least likely to have a second copy of. The
        // rest are where somebody's code lives; a cleaner inside a working tree would
        // eat build output that a build has not finished with.
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            foreach (var name in new[]
            {
                "Downloads", "OneDrive", "Documents", "Desktop",
                "Source", "source", "Projects", "projects", "repos", "git", "dev", "Dev",
            })
            {
                yield return TrimEndSeparator(Path.Combine(profile, name));
            }
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrWhiteSpace(windows))
        {
            foreach (var name in new[] { "System32", "SysWOW64", "WinSxS", "assembly", "Boot" })
            {
                yield return TrimEndSeparator(Path.Combine(windows, name));
            }
        }
    }

    /// <summary>
    /// Containers: too broad to be a root, fine to have roots inside them.
    /// </summary>
    private static IEnumerable<string> NeverTheRootItself()
    {
        foreach (var folder in new[]
        {
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.CommonApplicationData,
        })
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path)) yield return TrimEndSeparator(path);
        }
    }

    /// <summary>
    /// A path with every reparse point along it replaced by what it points at.
    ///
    /// Walked from the root down, because a link can be any component, not just the
    /// last one: if <c>%TEMP%</c> itself is a junction — and on a machine where the
    /// profile has been moved it very often is — then resolving only the leaf leaves
    /// the comparison looking at two different places that happen to share a prefix.
    ///
    /// Null when the path cannot be understood at all. Callers treat null as a
    /// refusal; nothing here converts a failure into a path.
    /// </summary>
    internal static string? Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        try
        {
            if (!Path.IsPathFullyQualified(path)) return null;

            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return null;

            var segments = full[root.Length..].Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);

            var current = root;
            foreach (var segment in segments)
            {
                current = Path.Combine(current, segment);

                // 40 is arbitrary and generous; it is only here so a link that points
                // at itself ends the walk instead of the process.
                for (var hop = 0; hop < 40; hop++)
                {
                    var target = LinkTargetOf(current);
                    if (target is null) break;

                    current = Path.GetFullPath(target);
                }
            }

            return TrimEndSeparator(current);
        }
        catch (ArgumentException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (System.Security.SecurityException) { return null; }
    }

    private static string? LinkTargetOf(string path)
    {
        try
        {
            // Directory first: a junction is a directory, and asking File about one
            // gets an answer about something that is not there.
            var asDirectory = Directory.ResolveLinkTarget(path, returnFinalTarget: true);
            if (asDirectory is not null) return asDirectory.FullName;

            var asFile = File.ResolveLinkTarget(path, returnFinalTarget: true);
            return asFile?.FullName;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// True when any segment of the path is exactly <c>..</c>.
    ///
    /// Deliberately looks at segments rather than searching for the two characters:
    /// a folder honestly called <c>..config</c> is not an escape, and refusing it
    /// would be the kind of false alarm that gets a check deleted later.
    /// </summary>
    internal static bool HasDotDotSegment(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;

        foreach (var segment in path.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.None))
        {
            if (segment is "..") return true;
        }

        return false;
    }

    private static string TrimEndSeparator(string path)
    {
        if (path.Length <= 1) return path;

        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // "C:\" must stay "C:\" — "C:" means the working directory on that drive,
        // which is a different place and a surprising one.
        return trimmed.Length == 0 || trimmed.EndsWith(':') ? path : trimmed;
    }
}
