// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What the sweep concluded about one folder, and how sure it is.</summary>
internal enum OrphanVerdict
{
    /// <summary>Something installed answers to it. Not a leftover; not shown.</summary>
    Claimed,

    /// <summary>
    /// Something on this machine records that the program is gone: a dead entry in
    /// Windows' own installed-programs list, or a Start menu shortcut pointing at a
    /// file that is not there. The name alone never gets a folder to this rank.
    /// </summary>
    Recorded,

    /// <summary>
    /// Nothing installed answers to it, there is no program inside it, and nothing
    /// in it has been written to in a long time. Suggestive. Not proof, and the row
    /// says which of the two it is.
    /// </summary>
    Dormant,

    /// <summary>
    /// Something about it says leave this alone: a program inside, a recent write,
    /// or a name too ordinary to reason about. Shown, with the reason, and not
    /// tickable.
    /// </summary>
    Ambiguous,
}

/// <summary>One folder the sweep looked at and what it decided.</summary>
internal sealed record OrphanCandidate
{
    internal required string Path { get; init; }

    internal required string Name { get; init; }

    internal required OrphanVerdict Verdict { get; init; }

    /// <summary>What was actually found, in full, for the row to print.</summary>
    internal required string Evidence { get; init; }

    /// <summary>What is still unknown about it. Null only when nothing is.</summary>
    internal string? Ambiguity { get; init; }

    internal long Bytes { get; init; }

    internal int Files { get; init; }

    /// <summary>The most recent write anywhere inside, UTC. MinValue when empty.</summary>
    internal DateTime NewestWrite { get; init; }
}

/// <summary>A record on this machine that some program is no longer here.</summary>
/// <param name="Name">The program's name, as the record gives it.</param>
/// <param name="Why">The record itself, written out for the row.</param>
internal sealed record DeadTrace(string Name, string Why);

/// <summary>
/// Looking for folders in AppData whose program is gone.
///
/// This is the part of a disk cleaner that destroys people's work, so it is worth
/// being exact about the danger rather than gesturing at it. A folder called
/// <c>%APPDATA%\Scrivener</c> looks identical whether the program was uninstalled
/// last year or is sitting in <c>D:\Portable\Scrivener</c> being used every day.
/// Windows keeps no record of what an application created after it was installed,
/// and no record at all of applications that never registered themselves. So the
/// only thing a sweep like this can do honestly is rank what it knows and refuse
/// to pretend the ranking is a proof.
///
/// Four ranks, and only the top one is ever offered as a leftover:
///
///   * <see cref="OrphanVerdict.Claimed"/> — something installed answers to the
///     name or the publisher. Dropped before anything else is considered.
///   * <see cref="OrphanVerdict.Recorded"/> — a record on this machine says the
///     program is gone: an entry in Windows' installed-programs list whose own
///     recorded install folder has vanished, or a Start menu shortcut pointing at
///     a file that no longer exists. The record is quoted on the row.
///   * <see cref="OrphanVerdict.Dormant"/> — nothing installed answers to it, no
///     program inside it, nothing written in it for a year. Shown with the date,
///     and with the sentence that it could equally be a portable app's data.
///   * <see cref="OrphanVerdict.Ambiguous"/> — anything else: a program inside, a
///     recent write, a name too ordinary to match on. Shown so the space is
///     accounted for, with a box nobody can tick.
///
/// Every candidate also has to clear <see cref="Allowlist.IsSafeLeftoverCandidate"/>
/// and the shared never-a-leftover set, and anything that is a junction or a
/// symbolic link is dropped without being looked inside.
/// </summary>
internal static class OrphanSweep
{
    /// <summary>
    /// How long nothing may have been written before a folder counts as dormant.
    /// A year, because the things people reach for once a year — a tax program, a
    /// camera's software, a game — are exactly what a shorter window would eat.
    /// </summary>
    internal static readonly TimeSpan DormantAfter = TimeSpan.FromDays(365);

    /// <summary>
    /// Folders smaller than this are not reported. Not a safety rule — a one
    /// megabyte floor keeps a survey of where the space went from being three
    /// hundred rows of nothing.
    /// </summary>
    internal const long Floor = 1024 * 1024;

    /// <summary>
    /// Sweeps the containers and reports what it found, biggest first.
    /// </summary>
    /// <param name="installed">Everything Windows and winget say is installed.</param>
    /// <param name="containers">Usually the three AppData folders; a test passes its own.</param>
    /// <param name="traces">Records that some program is gone. <see cref="DeadTraces"/> builds the real ones.</param>
    /// <param name="now">UTC now, taken as an argument so the dormancy rule is testable.</param>
    /// <param name="accountedFor">
    /// Folders the survey has already measured on another row — the cache
    /// catalogue's own roots. A folder that is one of those, or holds one, is
    /// dropped here. Without this the npm cache is a cache row and a leftover row
    /// at once, and the total at the bottom of the page counts it twice.
    /// </param>
    internal static IReadOnlyList<OrphanCandidate> Run(
        IReadOnlyList<InstalledApp> installed,
        IReadOnlyList<string> containers,
        IReadOnlyList<DeadTrace> traces,
        DateTime now,
        IReadOnlyList<string>? accountedFor = null,
        Action<string>? onFolder = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(containers);
        ArgumentNullException.ThrowIfNull(traces);

        var found = new List<OrphanCandidate>();

        foreach (var container in containers)
        {
            cancel.ThrowIfCancellationRequested();

            foreach (var child in Subfolders(container))
            {
                cancel.ThrowIfCancellationRequested();

                var candidate = Judge(child, installed, traces, now, accountedFor, onFolder, cancel);
                if (candidate is not null && candidate.Verdict != OrphanVerdict.Claimed) found.Add(candidate);
            }
        }

        found.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
        return found;
    }

    /// <summary>
    /// The decision for one folder, with every reason it could be dropped applied
    /// in the order that costs least: the cheap refusals first, the walk last.
    /// </summary>
    internal static OrphanCandidate? Judge(
        string path,
        IReadOnlyList<InstalledApp> installed,
        IReadOnlyList<DeadTrace> traces,
        DateTime now,
        IReadOnlyList<string>? accountedFor = null,
        Action<string>? onFolder = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(traces);

        var name = Path.GetFileName(path.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (string.IsNullOrEmpty(name)) return null;
        if (LeftoverHunt.IsNeverALeftover(name)) return null;

        // A junction is not looked inside and is never offered. Deleting one
        // deletes whatever it points at, which is the whole trick.
        if (LeftoverHunt.IsALink(path)) return null;

        // The same depth floor and the same never-touched places a cleanup root
        // faces. A folder this refuses could not be removed anyway, so showing it
        // with a box would be a lie about what the box does.
        if (!Allowlist.IsSafeLeftoverCandidate(path)) return null;

        // Already on another row. The npm cache is both a folder in LocalAppData
        // that nothing is installed under and a line in the cache catalogue, and a
        // survey that shows it twice has a total nobody can trust.
        if (IsAlreadyCounted(path, accountedFor)) return null;

        var claimant = Claimant(name, installed);
        if (claimant is not null)
        {
            return new OrphanCandidate
            {
                Path = path,
                Name = name,
                Verdict = OrphanVerdict.Claimed,
                Evidence = $"\u201c{claimant}\u201d is installed and answers to this name.",
            };
        }

        onFolder?.Invoke(path);
        var facts = FolderSize.Inspect(path, cancel);

        if (facts.Bytes < Floor) return null;

        // A name people also use for ordinary things cannot be reasoned about at
        // all. AppName decides this, and it is the same rule the uninstaller uses.
        if (!AppName.CanMatchByName(name))
        {
            return Row(path, name, facts, OrphanVerdict.Ambiguous,
                "Nothing installed answers to this name.",
                AppName.WhyNameCannotMatch(name)
                    ?? "The name is too ordinary to tell one program from another.");
        }

        if (facts.HoldsProgram)
        {
            return Row(path, name, facts, OrphanVerdict.Ambiguous,
                "Nothing installed answers to this name.",
                "It holds a program. Applications that install without telling Windows — " +
                "portable ones, and anything unzipped into place — look exactly like this, " +
                "and deleting one deletes the application itself, not its leavings.");
        }

        var trace = traces.FirstOrDefault(t => AppName.SameName(t.Name, name));
        if (trace is not null)
        {
            return Row(path, name, facts, OrphanVerdict.Recorded, trace.Why, null);
        }

        var age = facts.NewestWrite == DateTime.MinValue ? TimeSpan.Zero : now - facts.NewestWrite;

        if (facts.NewestWrite != DateTime.MinValue && age >= DormantAfter)
        {
            return Row(path, name, facts, OrphanVerdict.Dormant,
                $"Nothing installed answers to this name, there is no program inside it, and " +
                $"nothing in it has been written since {facts.NewestWrite.ToLocalTime():d MMMM yyyy} " +
                $"— {(int)age.TotalDays} days ago.",
                "That is three facts pointing the same way, not a record that the program was " +
                "removed. A program you use once a year, or one that keeps its data here and " +
                "lives on another drive, looks the same.");
        }

        return Row(path, name, facts, OrphanVerdict.Ambiguous,
            "Nothing installed answers to this name.",
            facts.NewestWrite == DateTime.MinValue
                ? "Islet could not read a date from anything inside it."
                : $"Something in it was written on {facts.NewestWrite.ToLocalTime():d MMMM yyyy}, " +
                  "which is recent enough that something is still using it.");
    }

    private static OrphanCandidate Row(
        string path, string name, FolderFacts facts, OrphanVerdict verdict, string evidence, string? ambiguity) =>
        new()
        {
            Path = path,
            Name = name,
            Verdict = verdict,
            Evidence = evidence,
            Ambiguity = ambiguity,
            Bytes = facts.Bytes,
            Files = facts.Files,
            NewestWrite = facts.NewestWrite,
        };

    /// <summary>
    /// The installed application that answers to a folder name, or null.
    ///
    /// Three ways to answer: the application's own name, its publisher's name, or
    /// the last part of the folder the installer recorded as its home. All three
    /// are compared whole and normalised, never as prefixes.
    /// </summary>
    internal static string? Claimant(string name, IReadOnlyList<InstalledApp> installed)
    {
        ArgumentNullException.ThrowIfNull(installed);

        foreach (var app in installed)
        {
            if (AppName.SameName(name, app.Name)) return app.Name;
            if (AppName.SamePublisher(name, app.Publisher)) return app.Publisher ?? app.Name;

            if (app.InstallLocation is { Length: > 0 } install)
            {
                var leaf = Path.GetFileName(install.TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

                if (leaf.Length > 0 && AppName.SameName(name, leaf)) return app.Name;
            }
        }

        return null;
    }

    // ---- the records that something is gone ----

    /// <summary>
    /// Everything on this machine that says a program has been removed.
    ///
    /// Two sources, both of them records rather than guesses:
    ///
    ///   * An entry in Windows' installed-programs list whose own recorded install
    ///     folder is not there any more. Windows still believes it is installed;
    ///     the folder it wrote down says otherwise. That happens when an uninstall
    ///     half-finished or somebody deleted the program folder by hand, and it is
    ///     about as strong as evidence gets without a log.
    ///   * A Start menu shortcut pointing at a file that no longer exists. The
    ///     shortcut was put there by an installer and names the program.
    /// </summary>
    internal static IReadOnlyList<DeadTrace> DeadTraces(
        IReadOnlyList<InstalledApp> installed,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(installed);

        var traces = new List<DeadTrace>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var app in installed)
        {
            cancel.ThrowIfCancellationRequested();

            if (app.InstallLocation is not { Length: > 0 } install) continue;
            if (DirectoryIsThere(install)) continue;

            if (seen.Add(app.Name))
            {
                traces.Add(new DeadTrace(
                    app.Name,
                    $"Windows still lists \u201c{app.Name}\u201d as installed, but the folder its " +
                    $"installer recorded — {install} — is not there any more. The program has been " +
                    "removed; this is what it left."));
            }
        }

        foreach (var (name, target) in DanglingShortcuts(cancel))
        {
            if (!seen.Add(name)) continue;

            traces.Add(new DeadTrace(
                name,
                $"A Start menu shortcut called \u201c{name}\u201d points at {target}, and that file " +
                "is not there. An installer put the shortcut there and nothing removed it."));
        }

        return traces;
    }

    /// <summary>
    /// Start menu shortcuts whose target is gone, as (name, target) pairs.
    ///
    /// Read only. This never removes a shortcut: the uninstaller has its own rules
    /// for that, and a disk survey has no business editing somebody's Start menu.
    /// </summary>
    internal static IReadOnlyList<(string Name, string Target)> DanglingShortcuts(
        CancellationToken cancel = default)
    {
        var found = new List<(string, string)>();

        foreach (var root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        })
        {
            if (string.IsNullOrWhiteSpace(root)) continue;

            List<string> shortcuts;
            try
            {
                if (!Directory.Exists(root)) continue;
                shortcuts = [.. Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories)];
            }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException) { continue; }

            foreach (var shortcut in shortcuts)
            {
                cancel.ThrowIfCancellationRequested();

                var target = ShellLink.TargetOf(shortcut);
                if (target is not { Length: > 0 }) continue;

                // Only a missing file counts. A shortcut to a folder, to a URL, or
                // to something on a drive that is merely unplugged would otherwise
                // be read as a removal, and an unplugged drive is not a removal.
                if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (FileIsThere(target)) continue;

                var root2 = Path.GetPathRoot(target);
                if (!string.IsNullOrEmpty(root2) && !DirectoryIsThere(root2)) continue;

                found.Add((Path.GetFileNameWithoutExtension(shortcut), target));
            }
        }

        Log.Write($"upkeep: disk survey found {found.Count} Start menu shortcut(s) pointing at nothing");
        return found;
    }

    // ---- small, careful file-system questions ----

    /// <summary>
    /// Whether another row already covers this folder — either because it is one
    /// of those roots, or because one of them is inside it.
    /// </summary>
    internal static bool IsAlreadyCounted(string path, IReadOnlyList<string>? accountedFor)
    {
        if (accountedFor is null) return false;

        foreach (var counted in accountedFor)
        {
            if (string.IsNullOrWhiteSpace(counted)) continue;
            if (Allowlist.IsWithin(counted, path)) return true;
            if (Allowlist.IsWithin(path, counted)) return true;
        }

        return false;
    }

    private static List<string> Subfolders(string container)
    {
        try
        {
            return Directory.Exists(container) ? [.. Directory.EnumerateDirectories(container)] : [];
        }
        catch (UnauthorizedAccessException) { return []; }
        catch (IOException) { return []; }
    }

    private static bool DirectoryIsThere(string path)
    {
        try { return Directory.Exists(path); }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static bool FileIsThere(string path)
    {
        // A path this process cannot see is treated as there. Being wrong the
        // other way turns a permissions problem into "the program is gone".
        try { return File.Exists(path) || Directory.Exists(path); }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }
}
