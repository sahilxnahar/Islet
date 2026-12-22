// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What sort of thing a leftover is. Each sort is removed differently.</summary>
internal enum LeftoverKind
{
    /// <summary>A folder in one of the three places application data lives.</summary>
    Folder,

    /// <summary>A key under <c>HKCU\Software</c>, exported before it goes.</summary>
    RegistryKey,

    /// <summary>One value in a key — a Run entry, usually. The key stays.</summary>
    RegistryValue,

    /// <summary>A shortcut in this user's Startup folder.</summary>
    StartupShortcut,

    /// <summary>A scheduled task, its XML written out before it goes.</summary>
    ScheduledTask,

    /// <summary>A Windows service. Shown, never removed: it needs rights Islet does not take.</summary>
    Service,
}

/// <summary>
/// How sure we are that this thing belonged to the application.
///
/// The distinction is the point of the whole page. A path written down by the
/// installer, or a command line that names the folder the program lived in, is
/// evidence. A folder whose name happens to be the same word as the program is a
/// guess, and the page says which of the two it is looking at on every row.
/// </summary>
internal enum LeftoverEvidence
{
    /// <summary>It is inside, or points inside, the folder the installer recorded.</summary>
    RecordedPath,

    /// <summary>Publisher folder and application folder both match.</summary>
    PublisherAndName,

    /// <summary>Only the name matches. The weakest thing this module will offer.</summary>
    NameOnly,
}

/// <summary>One thing that was left behind, with everything needed to judge it.</summary>
internal sealed record Leftover
{
    internal required LeftoverKind Kind { get; init; }

    /// <summary>The full path, full key, or exact task name. Shown in full, never shortened.</summary>
    internal required string Target { get; init; }

    internal required LeftoverEvidence Evidence { get; init; }

    /// <summary>Why Islet thinks this belonged to the app, in a sentence, shown as written.</summary>
    internal required string Why { get; init; }

    /// <summary>Bytes, measured by walking it. -1 when the thing has no size.</summary>
    internal long SizeBytes { get; init; } = -1;

    /// <summary>"12 files", "3 values", whatever the thing is counted in.</summary>
    internal string? Contents { get; init; }

    /// <summary>Null when Islet will remove it; otherwise why it will not.</summary>
    internal string? RefusedReason { get; init; }

    /// <summary>True when removing it needs administrator rights Islet does not take.</summary>
    internal bool NeedsElevation { get; init; }

    /// <summary>The command a person can run themselves when Islet will not.</summary>
    internal string? ManualCommand { get; init; }

    internal bool CanRemove => RefusedReason is null && !NeedsElevation;

    /// <summary>A stable id for the tick box, so a row cannot be confused with another.</summary>
    internal string Key => $"{Kind}\u0000{Target}";
}

/// <summary>
/// Looking for what an uninstaller left behind, and refusing most of it.
///
/// The danger here is not subtle and it is worth writing down rather than
/// implying. Windows gives an uninstaller no record of what the program created
/// after it was installed, so finding leftovers means guessing from names — and a
/// name match is a guess. <c>%APPDATA%\Notes</c> may be the leavings of a note-taking
/// app that was just removed, or it may be the only copy of somebody's notes. There
/// is no way to tell them apart by looking, and deleting the second one because the
/// first one existed is not a bug you can apologise for.
///
/// So the hunt is built to produce too little rather than too much:
///
///   * Evidence is ranked, and the rank is shown on every row. A path the installer
///     recorded is evidence. A command line pointing into that path is evidence. A
///     name on its own is a guess, and is labelled one.
///   * Names are compared whole, never as prefixes, after normalising — and not at
///     all for an app whose name is short or is an ordinary word.
///     See <see cref="AppName"/>.
///   * Anything another installed application also answers to is dropped, with the
///     other application named.
///   * A publisher folder with more than one application in it is never offered;
///     only this application's own folder inside it.
///   * Every path goes through the allowlist. Nothing is ticked by default, and the
///     ticking is done by a person who can see the size, the full path and the
///     reason.
/// </summary>
internal sealed class LeftoverHunt
{
    /// <summary>
    /// Names that live in these containers and belong to nobody in particular.
    /// Shared infrastructure, Windows' own, or a container of other applications'
    /// folders. Refused as a candidate however well the name matches.
    /// </summary>
    private static readonly HashSet<string> NeverALeftover = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "Packages", "Temp", "Temporary Internet Files",
        "CrashDumps", "ConnectedDevicesPlatform", "D3DSCache", "IconCache",
        "PlaceholderTileLogoFolder", "Comms", "VirtualStore", "Programs",
        "Application Data", "History", "Local Settings", "Start Menu", "Templates",
        "NetHood", "PrintHood", "Recent", "SendTo", "ElevatedDiagnostics",
        "Package Cache", "USOShared", "USOPrivate", "SoftwareDistribution",
        "Desktop", "Documents", "Downloads", "Pictures", "Music", "Videos",
        "OneDrive", "Publishers", "WindowsApps", "Caches", "GameDVR",
    };

    private readonly Allowlist _gate;

    /// <summary>
    /// Whether a name in one of the containers belongs to nobody in particular.
    ///
    /// The set above is as useful to the disk survey's sweep for folders whose
    /// program is gone as it is here, and there should be one copy of it: a second
    /// list that drifts is how a sweep ends up offering somebody's Documents
    /// junction or Windows' own Packages folder as a leftover.
    /// </summary>
    internal static bool IsNeverALeftover(string? name) =>
        !string.IsNullOrEmpty(name) && NeverALeftover.Contains(name);

    internal LeftoverHunt()
        : this(Allowlist.OfLeftoverContainers(), Allowlist.LeftoverContainers())
    {
    }

    /// <summary>
    /// The seam the checks use: a container of their own, under <c>%TEMP%</c>, so
    /// the rules can be exercised without depending on what this machine has in
    /// <c>%APPDATA%</c> and without creating anything in it.
    /// </summary>
    internal LeftoverHunt(Allowlist gate, IReadOnlyList<string> containers)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(containers);

        _gate = gate;
        Containers = containers;
    }

    internal IReadOnlyList<string> Containers { get; }

    /// <summary>
    /// Everything that might have belonged to <paramref name="app"/>, including the
    /// things Islet will refuse to remove — those are shown with the refusal rather
    /// than hidden, because a leftover the person has to deal with by hand is still
    /// something they need to know about.
    /// </summary>
    /// <param name="app">The application that has just been removed.</param>
    /// <param name="stillInstalled">
    /// Everything else on the machine, read again after the uninstall. A candidate
    /// another of these also answers to is dropped.
    /// </param>
    internal IReadOnlyList<Leftover> Find(
        InstalledApp app,
        IReadOnlyList<InstalledApp> stillInstalled,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(stillInstalled);

        var found = new List<Leftover>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in FindFolders(app, stillInstalled, cancel))
        {
            if (seen.Add(candidate.Target)) found.Add(candidate);
        }

        foreach (var candidate in RegistryLeftovers.Find(app, stillInstalled, cancel))
        {
            if (seen.Add(candidate.Target)) found.Add(candidate);
        }

        foreach (var candidate in StartupShortcuts(app, stillInstalled, cancel))
        {
            if (seen.Add(candidate.Target)) found.Add(candidate);
        }

        foreach (var candidate in ScheduledTaskLeftovers.Find(app, cancel))
        {
            if (seen.Add(candidate.Target)) found.Add(candidate);
        }

        foreach (var candidate in ServiceLeftovers.Find(app, cancel))
        {
            if (seen.Add(candidate.Target)) found.Add(candidate);
        }

        return found;
    }

    // ---- folders ----

    internal List<Leftover> FindFolders(
        InstalledApp app,
        IReadOnlyList<InstalledApp> stillInstalled,
        CancellationToken cancel)
    {
        var found = new List<Leftover>();

        // The strongest thing there is: the folder the installer itself wrote down.
        // No name is involved, so none of the name rules apply to it.
        if (app.InstallLocation is { Length: > 0 } install && DirectoryIsThere(install))
        {
            found.Add(Describe(
                install,
                LeftoverEvidence.RecordedPath,
                $"The installer recorded this as where the program lived, and it is still here.",
                stillInstalled,
                app,
                cancel));
        }

        var byName = AppName.CanMatchByName(app.Name);
        var publisher = app.Publisher;

        foreach (var container in Containers)
        {
            cancel.ThrowIfCancellationRequested();

            foreach (var child in Children(container))
            {
                cancel.ThrowIfCancellationRequested();

                var name = Path.GetFileName(child);
                if (name.Length == 0) continue;
                if (NeverALeftover.Contains(name)) continue;

                // A publisher folder. Never offered whole unless this app is the
                // only thing in it; what is offered is the app's own folder inside.
                if (!string.IsNullOrWhiteSpace(publisher) && AppName.SamePublisher(name, publisher))
                {
                    found.AddRange(InsidePublisher(child, app, stillInstalled, cancel));
                    continue;
                }

                if (!byName) continue;
                if (!AppName.SameName(name, app.Name)) continue;

                found.Add(Describe(
                    child,
                    LeftoverEvidence.NameOnly,
                    $"Its name matches the application's exactly \u2014 but that is a name, not a record. Nothing says this folder was its.",
                    stillInstalled,
                    app,
                    cancel));
            }
        }

        // %LOCALAPPDATA%\Programs is where per-user installers put the program
        // itself. It is a container of applications, not an application, so it is
        // looked inside rather than at.
        var programs = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

        if (DirectoryIsThere(programs) && byName)
        {
            foreach (var child in Children(programs))
            {
                cancel.ThrowIfCancellationRequested();

                if (!AppName.SameName(Path.GetFileName(child), app.Name)) continue;

                found.Add(Describe(
                    child,
                    LeftoverEvidence.NameOnly,
                    "A per-user install folder whose name matches the application's. Only the name matches.",
                    stillInstalled,
                    app,
                    cancel));
            }
        }

        return found;
    }

    private List<Leftover> InsidePublisher(
        string publisherFolder,
        InstalledApp app,
        IReadOnlyList<InstalledApp> stillInstalled,
        CancellationToken cancel)
    {
        var found = new List<Leftover>();

        var children = Children(publisherFolder);
        var mine = children
            .Where(c => AppName.SameName(Path.GetFileName(c), app.Name))
            .ToList();

        if (mine.Count == 0) return found;

        foreach (var child in mine)
        {
            found.Add(Describe(
                child,
                LeftoverEvidence.PublisherAndName,
                $"Inside a folder named for the publisher \u201c{app.Publisher}\u201d, in a folder named for the application. Both match.",
                stillInstalled,
                app,
                cancel));
        }

        // The publisher folder itself, and only when there is nothing else in it.
        // A publisher folder holding two applications is somebody else's as much as
        // this one's, and removing it would take the other application's data with
        // it — which is the single most likely way a tool like this destroys
        // something while looking like it is doing its job.
        if (children.Count == 1 && mine.Count == 1)
        {
            found.Add(Describe(
                publisherFolder,
                LeftoverEvidence.PublisherAndName,
                $"The publisher folder \u201c{Path.GetFileName(publisherFolder)}\u201d, which holds nothing but the folder above. Removing it leaves nothing behind.",
                stillInstalled,
                app,
                cancel));
        }
        else if (children.Count > 1)
        {
            Log.Write(
                $"upkeep: publisher folder {publisherFolder} holds {children.Count} entries; " +
                "only this application's own folder was offered");
        }

        return found;
    }

    // ---- startup ----

    private static List<Leftover> StartupShortcuts(
        InstalledApp app,
        IReadOnlyList<InstalledApp> stillInstalled,
        CancellationToken cancel)
    {
        var found = new List<Leftover>();

        var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if (string.IsNullOrWhiteSpace(startup) || !DirectoryIsThere(startup)) return found;

        string[] entries;
        try { entries = Directory.GetFiles(startup); }
        catch (IOException) { return found; }
        catch (UnauthorizedAccessException) { return found; }

        var byName = AppName.CanMatchByName(app.Name);

        foreach (var entry in entries)
        {
            cancel.ThrowIfCancellationRequested();

            var target = ShellLink.TargetOf(entry);

            var pointsAtTheApp = target is { Length: > 0 }
                                 && app.InstallLocation is { Length: > 0 }
                                 && Allowlist.IsWithin(
                                     Allowlist.Resolve(target) ?? target,
                                     Allowlist.Resolve(app.InstallLocation) ?? app.InstallLocation);

            var nameMatches = byName && AppName.SameName(Path.GetFileNameWithoutExtension(entry), app.Name);

            if (!pointsAtTheApp && !nameMatches) continue;

            // A shortcut whose target is still there is a shortcut to something
            // that still works. Whatever its name says, it is not a leftover.
            if (target is { Length: > 0 } && File.Exists(target))
            {
                Log.Write($"upkeep: startup shortcut {entry} still points at something that exists; left alone");
                continue;
            }

            var why = pointsAtTheApp
                ? $"It points at {target}, inside the folder the program was installed in, and that file is gone."
                : target is { Length: > 0 }
                    ? $"Its name matches the application's and it points at {target}, which is no longer there."
                    : "Its name matches the application's. Islet could not read what it points at.";

            var refused = Allowlist.IsAllowedStartupShortcut(entry)
                ? null
                : "Refused by Islet's allowlist: it is not a plain shortcut sitting directly in your Startup folder.";

            long size = -1;
            try { size = new FileInfo(entry).Length; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            found.Add(new Leftover
            {
                Kind = LeftoverKind.StartupShortcut,
                Target = entry,
                Evidence = pointsAtTheApp ? LeftoverEvidence.RecordedPath : LeftoverEvidence.NameOnly,
                Why = why,
                SizeBytes = size,
                RefusedReason = refused ?? ClaimedByAnother(entry, app, stillInstalled),
            });
        }

        return found;
    }

    // ---- judging one path ----

    private Leftover Describe(
        string path,
        LeftoverEvidence evidence,
        string why,
        IReadOnlyList<InstalledApp> stillInstalled,
        InstalledApp app,
        CancellationToken cancel)
    {
        var refused = Refuse(path, stillInstalled, app);

        var size = SizeResult.Empty;
        if (refused is null || DirectoryIsThere(path))
        {
            try { size = FolderSize.Measure(path, cancel); }
            catch (OperationCanceledException) { throw; }
        }

        return new Leftover
        {
            Kind = LeftoverKind.Folder,
            Target = path,
            Evidence = evidence,
            Why = why,
            SizeBytes = size.Bytes,
            Contents = size.Files == 1
                ? "1 file"
                : string.Create(CultureInfo.CurrentCulture, $"{size.Files} files")
                  + (size.Unreadable > 0 ? $", {size.Unreadable} folder(s) Islet could not open" : string.Empty),
            RefusedReason = refused,
        };
    }

    /// <summary>
    /// Every reason this module will not remove a path. Written as a list of
    /// refusals rather than a test for permission, so that a case nobody thought of
    /// lands on "no".
    /// </summary>
    private string? Refuse(string path, IReadOnlyList<InstalledApp> stillInstalled, InstalledApp app)
    {
        // The allowlist, unchanged: the same depth floor, the same never-touched
        // set, the same resolution of every link on the way. A path under
        // Program Files or in the user's documents fails here, as it should.
        if (!_gate.IsAllowed(path))
        {
            return "Refused by Islet's allowlist. It is outside the three folders Islet will look in, " +
                   "or in a place nothing here will ever delete \u2014 under Program Files, in your " +
                   "documents, or part of Windows. Remove it yourself if you are sure.";
        }

        var name = Path.GetFileName(Allowlist.Resolve(path) ?? path);
        if (NeverALeftover.Contains(name))
        {
            return $"\u201c{name}\u201d is shared by many programs. Islet will not remove it whatever its name matches.";
        }

        if (IsALink(path))
        {
            return "It is a junction or a symbolic link. What it points at is somewhere else, " +
                   "and somebody made it on purpose.";
        }

        return ClaimedByAnother(path, app, stillInstalled);
    }

    /// <summary>
    /// Whether something still installed also answers to this path — by name, or
    /// because the path is inside what that application says is its own folder.
    /// </summary>
    private static string? ClaimedByAnother(
        string path,
        InstalledApp app,
        IReadOnlyList<InstalledApp> stillInstalled)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var resolved = Allowlist.Resolve(path) ?? path;

        foreach (var other in stillInstalled)
        {
            // Only the application itself is skipped. Another application with
            // the same name and a different publisher is exactly the conflict
            // this is here to catch.
            if (InstalledApps.IsTheSameApp(other, app)) continue;

            if (AppName.CanMatchByName(other.Name) && AppName.SameName(name, other.Name))
            {
                return $"\u201c{other.Name}\u201d is still installed and answers to this name too.";
            }

            if (other.InstallLocation is { Length: > 0 } location)
            {
                var otherResolved = Allowlist.Resolve(location);
                if (otherResolved is not null && Allowlist.IsWithin(resolved, otherResolved))
                {
                    return $"It is inside the folder \u201c{other.Name}\u201d says it is installed in.";
                }
            }
        }

        return null;
    }

    // ---- small readers ----

    private static List<string> Children(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? [.. Directory.EnumerateDirectories(folder)] : [];
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool DirectoryIsThere(string path)
    {
        try { return Directory.Exists(path); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static bool IsALink(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (info.Exists) return (info.Attributes & FileAttributes.ReparsePoint) != 0;

            var file = new FileInfo(path);
            return file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }
}
