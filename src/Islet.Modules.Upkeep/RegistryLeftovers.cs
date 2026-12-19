// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Upkeep;

/// <summary>
/// The allowlist for the registry, written to the same shape as the one for files.
///
/// Three rules, and the usual default of no:
///
///   * <c>HKEY_CURRENT_USER</c> only. Everything under <c>HKLM</c> needs
///     administrator rights, which this app does not take, so offering it would be
///     offering something that cannot work.
///   * Under <c>Software</c>, and at least one key below it. <c>HKCU\Software</c>
///     itself is every program's settings at once.
///   * Not the shared branches. <c>Classes</c> is the file-type database,
///     <c>Policies</c> is administration, and <c>Microsoft</c> is Windows' own —
///     with one exception, written out in full below, for the application's own
///     entry in the uninstall list.
///
/// Nothing is removed from the registry without a <c>.reg</c> export of the key
/// being written first. That is not a nicety: a registry key has no Recycle Bin,
/// so the export is the undo.
/// </summary>
internal static class RegistryGate
{
    private const string UserHive = "HKEY_CURRENT_USER";

    private const string UninstallBranch = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>
    /// Branches under <c>Software</c> that belong to everything at once. Refused as
    /// a key to remove, in either direction: not the branch, not anything in it.
    /// </summary>
    private static readonly HashSet<string> SharedBranches = new(StringComparer.OrdinalIgnoreCase)
    {
        "Classes", "Policies", "Microsoft", "Windows", "Clients", "RegisteredApplications",
    };

    /// <summary>Branches that are containers: not removable themselves, fine to look below.</summary>
    private static readonly HashSet<string> Containers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Wow6432Node",
    };

    /// <summary>The Run keys, whose individual values may be removed but never the key.</summary>
    internal static readonly string[] RunKeys =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
    ];

    /// <summary>
    /// Whether a whole key may be removed. <paramref name="full"/> is the key as
    /// <c>reg.exe</c> writes it: <c>HKEY_CURRENT_USER\SOFTWARE\Something</c>.
    /// </summary>
    internal static bool IsAllowedKey(string? full)
    {
        var segments = Segments(full);
        if (segments is null) return false;

        // segments[0] is the hive; the rest is the path under it.
        if (segments.Count < 3) return false;
        if (!segments[1].Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase)) return false;

        // The one documented exception: the application's own entry in the
        // uninstall list. It is under Microsoft, it is the vendor's to remove, and
        // when the vendor's uninstaller has not removed it the entry is a ghost
        // that makes Windows offer to uninstall something that is already gone.
        if (IsTheUninstallEntry(segments)) return true;

        if (SharedBranches.Contains(segments[2])) return false;

        if (Containers.Contains(segments[2]))
        {
            // Fine below, never itself, and the same rules apply one level in.
            if (segments.Count < 4) return false;
            if (SharedBranches.Contains(segments[3])) return false;
        }

        return true;
    }

    /// <summary>Whether one value in this key may be removed. The key itself is never touched.</summary>
    internal static bool IsAllowedValueKey(string? full)
    {
        var segments = Segments(full);
        if (segments is null) return false;

        var path = string.Join('\\', segments.Skip(1));

        foreach (var run in RunKeys)
        {
            if (path.Equals(run, StringComparison.OrdinalIgnoreCase)) return true;
        }

        // Any key that may be removed whole may certainly have one value removed.
        return IsAllowedKey(full);
    }

    private static bool IsTheUninstallEntry(List<string> segments)
    {
        var branch = UninstallBranch.Split('\\');

        // The branch, plus exactly one key below it. Not the branch itself, and
        // nothing deeper — a key two levels in is somebody's subkey, not an entry.
        if (segments.Count != branch.Length + 2) return false;

        for (var i = 0; i < branch.Length; i++)
        {
            if (!segments[i + 1].Equals(branch[i], StringComparison.OrdinalIgnoreCase)) return false;
        }

        return segments[^1].Length > 0;
    }

    /// <summary>
    /// The hive and path, split, or null for anything malformed: another hive, a
    /// relative path, an empty segment, or a <c>..</c> that would climb.
    /// </summary>
    internal static List<string>? Segments(string? full)
    {
        if (string.IsNullOrWhiteSpace(full)) return null;

        var parts = full.Split('\\');
        if (parts.Length < 2) return null;

        var hive = parts[0];
        if (!hive.Equals(UserHive, StringComparison.OrdinalIgnoreCase)
            && !hive.Equals("HKCU", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var segments = new List<string> { UserHive };

        foreach (var part in parts.Skip(1))
        {
            if (part.Length == 0) return null;
            if (part is "." or "..") return null;

            segments.Add(part);
        }

        return segments;
    }

    /// <summary>The path below the hive, for <see cref="Registry.CurrentUser"/>.</summary>
    internal static string? PathUnderHive(string? full)
    {
        var segments = Segments(full);
        return segments is null || segments.Count < 2 ? null : string.Join('\\', segments.Skip(1));
    }
}

/// <summary>
/// Finding what an application left in the registry, and exporting it before it goes.
/// </summary>
internal static class RegistryLeftovers
{
    /// <summary>
    /// Keys and Run values that look like this application's. Same rules as the
    /// folder hunt: exact normalised names, no prefixes, nothing for an app whose
    /// name is an ordinary word, and nothing another installed app answers to.
    /// </summary>
    internal static List<Leftover> Find(
        InstalledApp app,
        IReadOnlyList<InstalledApp> stillInstalled,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(stillInstalled);

        var found = new List<Leftover>();
        var byName = AppName.CanMatchByName(app.Name);

        foreach (var branch in new[] { "SOFTWARE", @"SOFTWARE\Wow6432Node" })
        {
            cancel.ThrowIfCancellationRequested();

            using var software = Open(branch);
            if (software is null) continue;

            foreach (var name in SubKeys(software))
            {
                cancel.ThrowIfCancellationRequested();

                var full = $@"HKEY_CURRENT_USER\{branch}\{name}";

                if (!string.IsNullOrWhiteSpace(app.Publisher) && AppName.SamePublisher(name, app.Publisher))
                {
                    found.AddRange(InsidePublisher(branch, name, app, stillInstalled));
                    continue;
                }

                if (!byName) continue;
                if (!AppName.SameName(name, app.Name)) continue;

                found.Add(Describe(
                    full,
                    LeftoverEvidence.NameOnly,
                    "A settings key whose name matches the application's exactly. Only the name matches.",
                    app,
                    stillInstalled));
            }
        }

        // The application's own entry in the uninstall list, if its uninstaller
        // left it there. A ghost entry means Windows goes on offering to remove
        // something that is not here.
        if (app.RegistryKeyPath is { Length: > 0 } key
            && key.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)
            && Exists(RegistryGate.PathUnderHive(key)))
        {
            found.Add(Describe(
                key,
                LeftoverEvidence.RecordedPath,
                "The application's own entry in Windows' list of installed programs. Its uninstaller did not remove it, " +
                "so Windows still lists the program as installed.",
                app,
                stillInstalled));
        }

        found.AddRange(RunValues(app, cancel));

        return found;
    }

    private static List<Leftover> InsidePublisher(
        string branch,
        string publisherKey,
        InstalledApp app,
        IReadOnlyList<InstalledApp> stillInstalled)
    {
        var found = new List<Leftover>();

        using var parent = Open($@"{branch}\{publisherKey}");
        if (parent is null) return found;

        var children = SubKeys(parent).ToList();
        var mine = children.Where(c => AppName.SameName(c, app.Name)).ToList();
        if (mine.Count == 0) return found;

        foreach (var child in mine)
        {
            found.Add(Describe(
                $@"HKEY_CURRENT_USER\{branch}\{publisherKey}\{child}",
                LeftoverEvidence.PublisherAndName,
                $"Under a key named for the publisher \u201c{app.Publisher}\u201d, in a key named for the application.",
                app,
                stillInstalled));
        }

        // Same rule as for folders: a publisher key with more than one application
        // under it is not this application's to remove.
        if (children.Count == 1 && parent.ValueCount == 0)
        {
            found.Add(Describe(
                $@"HKEY_CURRENT_USER\{branch}\{publisherKey}",
                LeftoverEvidence.PublisherAndName,
                $"The publisher key \u201c{publisherKey}\u201d, which holds nothing but the key above and no values of its own.",
                app,
                stillInstalled));
        }
        else if (children.Count > 1)
        {
            Log.Write(
                $@"upkeep: HKCU\{branch}\{publisherKey} holds {children.Count} keys; " +
                "only this application's own key was offered");
        }

        return found;
    }

    private static List<Leftover> RunValues(InstalledApp app, CancellationToken cancel)
    {
        var found = new List<Leftover>();
        var byName = AppName.CanMatchByName(app.Name);

        var install = app.InstallLocation is { Length: > 0 }
            ? Allowlist.Resolve(app.InstallLocation)
            : null;

        foreach (var runKey in RegistryGate.RunKeys)
        {
            cancel.ThrowIfCancellationRequested();

            using var key = Open(runKey);
            if (key is null) continue;

            foreach (var valueName in ValueNames(key))
            {
                cancel.ThrowIfCancellationRequested();

                var data = key.GetValue(valueName) as string;
                if (string.IsNullOrWhiteSpace(data)) continue;

                var pointsAtTheApp = install is not null && CommandPointsInto(data, install);
                var nameMatches = byName && AppName.SameName(valueName, app.Name);

                if (!pointsAtTheApp && !nameMatches) continue;

                var exe = ExecutableOf(data);
                if (exe is not null && File.Exists(exe))
                {
                    // It still starts something that is there. Not a leftover,
                    // whatever its name says.
                    Log.Write($"upkeep: Run value \u201c{valueName}\u201d still starts {exe}; left alone");
                    continue;
                }

                var full = $@"HKEY_CURRENT_USER\{runKey}";

                found.Add(new Leftover
                {
                    Kind = LeftoverKind.RegistryValue,
                    Target = $"{full}\u2192{valueName}",
                    Evidence = pointsAtTheApp ? LeftoverEvidence.RecordedPath : LeftoverEvidence.NameOnly,
                    Why = pointsAtTheApp
                        ? $"A startup entry that runs {data}, inside the folder the program was installed in. That file is gone."
                        : $"A startup entry named for the application, running {data}, which is no longer there.",
                    Contents = "one value",
                    RefusedReason = RegistryGate.IsAllowedValueKey(full)
                        ? null
                        : "Refused by Islet's registry rules.",
                });
            }
        }

        return found;
    }

    private static Leftover Describe(
        string full,
        LeftoverEvidence evidence,
        string why,
        InstalledApp app,
        IReadOnlyList<InstalledApp> stillInstalled)
    {
        string? refused = null;

        if (!RegistryGate.IsAllowedKey(full))
        {
            refused = "Refused by Islet's registry rules: only keys under HKCU\\Software that are not " +
                      "shared with Windows itself may be removed, and only one key below Software at the deepest.";
        }
        else
        {
            var leaf = full.Split('\\')[^1];

            foreach (var other in stillInstalled)
            {
                // The application itself, and only it, is skipped — another one
                // with the same name and a different publisher is the conflict
                // worth refusing over.
                if (InstalledApps.IsTheSameApp(other, app)) continue;
                if (!AppName.CanMatchByName(other.Name)) continue;
                if (!AppName.SameName(leaf, other.Name)) continue;

                refused = $"\u201c{other.Name}\u201d is still installed and answers to this name too.";
                break;
            }
        }

        var (values, keys) = Count(RegistryGate.PathUnderHive(full));

        return new Leftover
        {
            Kind = LeftoverKind.RegistryKey,
            Target = full,
            Evidence = evidence,
            Why = why,
            Contents = string.Create(CultureInfo.CurrentCulture, $"{values} value(s) in {keys} key(s)"),
            RefusedReason = refused,
        };
    }

    // ---- export, and removal ----

    /// <summary>
    /// Writes a <c>.reg</c> file for a key, using <c>reg.exe</c>, which is the only
    /// thing on the machine that writes the format Windows will read back.
    ///
    /// Returns the file it wrote, or null. A null means nothing is removed: the
    /// export is the undo, and removing a registry key with no undo is not
    /// something this module does.
    /// </summary>
    internal static string? Export(string full, string intoFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(full);
        ArgumentException.ThrowIfNullOrWhiteSpace(intoFolder);

        try
        {
            Directory.CreateDirectory(intoFolder);

            var file = Path.Combine(intoFolder, SafeFileName(full) + ".reg");

            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "reg.exe",
                ArgumentList = { "export", full, file, "/y" },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            if (process is null) return null;

            process.WaitForExit(30_000);

            if (!process.HasExited)
            {
                Log.Write($"upkeep: reg export of {full} did not finish");
                return null;
            }

            if (process.ExitCode != 0)
            {
                Log.Write($"upkeep: reg export of {full} exited {process.ExitCode}");
                return null;
            }

            return File.Exists(file) ? file : null;
        }
        catch (IOException ex) { Log.Write($"upkeep: could not export {full}: {ex.Message}"); return null; }
        catch (UnauthorizedAccessException ex) { Log.Write($"upkeep: could not export {full}: {ex.Message}"); return null; }
        catch (System.ComponentModel.Win32Exception ex) { Log.Write($"upkeep: reg.exe would not run: {ex.Message}"); return null; }
    }

    /// <summary>A key name turned into something that can be a file name.</summary>
    internal static string SafeFileName(string full)
    {
        ArgumentNullException.ThrowIfNull(full);

        var builder = new System.Text.StringBuilder(full.Length);
        foreach (var c in full)
        {
            builder.Append(char.IsLetterOrDigit(c) ? c : '-');
        }

        var name = builder.ToString().Trim('-');
        while (name.Contains("--", StringComparison.Ordinal))
        {
            name = name.Replace("--", "-", StringComparison.Ordinal);
        }

        // Long key paths make names longer than Windows will take.
        return name.Length > 120 ? name[^120..] : name;
    }

    /// <summary>Removes a whole key, after the gate has said yes a second time.</summary>
    internal static bool DeleteKey(string full)
    {
        if (!RegistryGate.IsAllowedKey(full))
        {
            Log.Write($"upkeep: refused by the registry gate at delete time: {full}");
            return false;
        }

        var path = RegistryGate.PathUnderHive(full);
        if (path is null) return false;

        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
            return true;
        }
        catch (ArgumentException ex) { Log.Write($"upkeep: could not remove {full}: {ex.Message}"); return false; }
        catch (UnauthorizedAccessException ex) { Log.Write($"upkeep: could not remove {full}: {ex.Message}"); return false; }
        catch (System.Security.SecurityException ex) { Log.Write($"upkeep: could not remove {full}: {ex.Message}"); return false; }
        catch (IOException ex) { Log.Write($"upkeep: could not remove {full}: {ex.Message}"); return false; }
    }

    /// <summary>Removes one value, leaving the key and everything else in it.</summary>
    internal static bool DeleteValue(string full, string valueName)
    {
        if (!RegistryGate.IsAllowedValueKey(full))
        {
            Log.Write($"upkeep: refused by the registry gate at delete time: {full}\u2192{valueName}");
            return false;
        }

        var path = RegistryGate.PathUnderHive(full);
        if (path is null) return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path, writable: true);
            if (key is null) return false;

            key.DeleteValue(valueName, throwOnMissingValue: false);
            return true;
        }
        catch (ArgumentException ex) { Log.Write($"upkeep: could not remove {valueName}: {ex.Message}"); return false; }
        catch (UnauthorizedAccessException ex) { Log.Write($"upkeep: could not remove {valueName}: {ex.Message}"); return false; }
        catch (System.Security.SecurityException ex) { Log.Write($"upkeep: could not remove {valueName}: {ex.Message}"); return false; }
        catch (IOException ex) { Log.Write($"upkeep: could not remove {valueName}: {ex.Message}"); return false; }
    }

    // ---- small readers ----

    /// <summary>Whether a command line starts something inside a folder.</summary>
    internal static bool CommandPointsInto(string command, string folder)
    {
        var executable = ExecutableOf(command);
        if (executable is null) return false;

        var resolved = Allowlist.Resolve(executable);
        return resolved is not null && Allowlist.IsWithin(resolved, folder);
    }

    /// <summary>
    /// The program a command line runs. A quoted path is taken whole; an unquoted
    /// one is taken up to the first space, which is what Windows itself does when
    /// the quoted form was not used.
    /// </summary>
    internal static string? ExecutableOf(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;

        var trimmed = command.Trim();

        if (trimmed.StartsWith('"'))
        {
            var close = trimmed.IndexOf('"', 1);
            return close > 1 ? trimmed[1..close] : null;
        }

        var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
        var candidate = space < 0 ? trimmed : trimmed[..space];

        return candidate.Length == 0 ? null : candidate;
    }

    private static RegistryKey? Open(string path)
    {
        try { return Registry.CurrentUser.OpenSubKey(path); }
        catch (System.Security.SecurityException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }

    private static bool Exists(string? path)
    {
        if (path is null) return false;

        using var key = Open(path);
        return key is not null;
    }

    private static string[] SubKeys(RegistryKey key)
    {
        try { return key.GetSubKeyNames(); }
        catch (System.Security.SecurityException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
        catch (IOException) { return []; }
    }

    private static string[] ValueNames(RegistryKey key)
    {
        try { return key.GetValueNames(); }
        catch (System.Security.SecurityException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
        catch (IOException) { return []; }
    }

    private static (int Values, int Keys) Count(string? path)
    {
        if (path is null) return (0, 0);

        using var key = Open(path);
        if (key is null) return (0, 0);

        var values = 0;
        var keys = 1;

        try
        {
            values = key.ValueCount;

            foreach (var name in SubKeys(key))
            {
                var (v, k) = Count($@"{path}\{name}");
                values += v;
                keys += k;
            }
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }

        return (values, keys);
    }
}
