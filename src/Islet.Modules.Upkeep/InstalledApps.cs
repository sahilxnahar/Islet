// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Upkeep;

/// <summary>Where an entry was found. An app is usually in more than one.</summary>
internal enum AppOrigin
{
    /// <summary>HKLM …\Uninstall — installed for everyone, so removing it needs administrator rights.</summary>
    MachineRegistry,

    /// <summary>HKCU …\Uninstall — installed for this user only.</summary>
    UserRegistry,

    /// <summary>An Appx/MSIX package registered for this user.</summary>
    Appx,

    /// <summary>Known to winget, which may be able to remove it when nothing else can.</summary>
    Winget,
}

/// <summary>
/// One installed application, after the four sources have been merged.
///
/// Every field is "what a source said", not "what is true". A missing size is a
/// missing size and is shown as one; the registry's <c>EstimatedSize</c> is an
/// estimate written by the installer and is sometimes absent and sometimes a lie,
/// and the page does not dress either case up as a measurement.
/// </summary>
internal sealed record InstalledApp
{
    internal required string Name { get; init; }

    internal string? Publisher { get; init; }

    internal string? Version { get; init; }

    /// <summary>From the registry's <c>InstallDate</c>, which is a date with no time.</summary>
    internal DateOnly? InstalledOn { get; init; }

    /// <summary>Bytes, or -1 when no source would say.</summary>
    internal long SizeBytes { get; init; } = -1;

    /// <summary>Where the installer said it put the program. Often absent, often wrong.</summary>
    internal string? InstallLocation { get; init; }

    /// <summary>The vendor's own uninstaller, verbatim, as it was written in the registry.</summary>
    internal string? UninstallCommand { get; init; }

    /// <summary>The same thing with the vendor's own silent switches, when they left one.</summary>
    internal string? QuietUninstallCommand { get; init; }

    /// <summary>The full key, in the form <c>reg.exe</c> wants for an export.</summary>
    internal string? RegistryKeyPath { get; init; }

    /// <summary>Which of the two registry views the key was in, for a re-read.</summary>
    internal RegistryView View { get; init; } = RegistryView.Default;

    /// <summary>The package full name, when there is an Appx package to remove.</summary>
    internal string? AppxFullName { get; init; }

    internal string? WingetId { get; init; }

    internal IReadOnlyList<AppOrigin> Origins { get; init; } = [];

    /// <summary>
    /// True when removing this needs rights Islet does not take. Machine-wide
    /// installs, and packages Windows itself signed. The row says so and offers the
    /// command rather than asking for a consent prompt of its own.
    /// </summary>
    internal bool NeedsElevation { get; init; }

    /// <summary>Why it needs elevation, in a sentence, or null.</summary>
    internal string? ElevationReason { get; init; }

    /// <summary>An identity for matching, after the noise is taken out of the name.</summary>
    internal string NormalisedName => AppName.Normalise(Name);

    internal string NormalisedPublisher => AppName.NormalisePublisher(Publisher);

    /// <summary>Is there anything here Islet could actually run to remove it?</summary>
    internal bool CanUninstall =>
        AppxFullName is { Length: > 0 }
        || UninstallCommand is { Length: > 0 }
        || QuietUninstallCommand is { Length: > 0 }
        || WingetId is { Length: > 0 };

    internal string OriginSummary =>
        string.Join(", ", Origins.Select(o => o switch
        {
            AppOrigin.MachineRegistry => "all users",
            AppOrigin.UserRegistry => "this user",
            AppOrigin.Appx => "Store package",
            AppOrigin.Winget => "winget",
            _ => o.ToString(),
        }));
}

/// <summary>
/// Reading what is installed, from every place Windows keeps the answer.
///
/// There is no single list. The classic one is two registry keys, each in two
/// views, and it holds everything with an installer — including a pile of things
/// that are not applications: patches, components of other applications, and
/// entries marked <c>SystemComponent</c> that exist only so something else can find
/// them. Store packages are not there at all; they are in the package manager.
/// winget knows about some of both plus a few things in neither.
///
/// So all four are read and merged, and an entry that appears in three of them is
/// shown once, with the three named. Deduplication is by normalised name — see
/// <see cref="AppName.Normalise"/> — and never by prefix, because "Visual Studio"
/// and "Visual Studio Code" are two programs and merging them would offer to
/// uninstall the wrong one.
/// </summary>
internal static class InstalledApps
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>
    /// Everything installed, merged and sorted by name.
    ///
    /// Slow enough to want a background thread: four registry walks, a package
    /// manager query and, if winget is here, a process. None of it writes anything.
    /// </summary>
    internal static IReadOnlyList<InstalledApp> List(CancellationToken cancel = default)
    {
        var found = new List<InstalledApp>();

        found.AddRange(FromRegistry(RegistryHive.LocalMachine, RegistryView.Registry64, cancel));
        found.AddRange(FromRegistry(RegistryHive.LocalMachine, RegistryView.Registry32, cancel));
        found.AddRange(FromRegistry(RegistryHive.CurrentUser, RegistryView.Registry64, cancel));
        found.AddRange(FromRegistry(RegistryHive.CurrentUser, RegistryView.Registry32, cancel));
        found.AddRange(FromAppx(cancel));
        found.AddRange(FromWinget(cancel));

        var merged = Merge(found);

        return [.. merged.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    // ---- the registry ----

    private static List<InstalledApp> FromRegistry(
        RegistryHive hive,
        RegistryView view,
        CancellationToken cancel)
    {
        var results = new List<InstalledApp>();

        RegistryKey? baseKey = null;
        RegistryKey? uninstall = null;

        try
        {
            baseKey = RegistryKey.OpenBaseKey(hive, view);
            uninstall = baseKey.OpenSubKey(UninstallPath);
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }

        if (uninstall is null)
        {
            baseKey?.Dispose();
            return results;
        }

        try
        {
            foreach (var name in SubKeyNames(uninstall))
            {
                cancel.ThrowIfCancellationRequested();

                using var entry = OpenSubKey(uninstall, name);
                if (entry is null) continue;

                var app = ReadEntry(entry, hive, view, name);
                if (app is not null) results.Add(app);
            }
        }
        finally
        {
            uninstall.Dispose();
            baseKey?.Dispose();
        }

        return results;
    }

    private static InstalledApp? ReadEntry(RegistryKey entry, RegistryHive hive, RegistryView view, string keyName)
    {
        var display = Str(entry, "DisplayName");
        if (string.IsNullOrWhiteSpace(display)) return null;

        // The things in this key that are not applications. Each of these is a
        // documented marker, not a guess about the name: a component another
        // program installed, an update to something else, or an entry that exists
        // only to be found by its parent.
        if (Dword(entry, "SystemComponent") == 1) return null;
        if (!string.IsNullOrWhiteSpace(Str(entry, "ParentKeyName"))) return null;

        var releaseType = Str(entry, "ReleaseType");
        if (releaseType is not null && releaseType is "Security Update" or "Update" or "Hotfix" or "ServicePack")
        {
            return null;
        }

        var machineWide = hive == RegistryHive.LocalMachine;
        var elevated = IsElevated();

        var sizeKb = Dword(entry, "EstimatedSize");

        var hiveName = machineWide ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";

        return new InstalledApp
        {
            Name = display!.Trim(),
            Publisher = Str(entry, "Publisher")?.Trim(),
            Version = Str(entry, "DisplayVersion")?.Trim(),
            InstalledOn = ParseInstallDate(Str(entry, "InstallDate")),
            SizeBytes = sizeKb > 0 ? sizeKb * 1024L : -1,
            InstallLocation = Tidy(Str(entry, "InstallLocation")),
            UninstallCommand = Str(entry, "UninstallString")?.Trim(),
            QuietUninstallCommand = Str(entry, "QuietUninstallString")?.Trim(),
            RegistryKeyPath = $@"{hiveName}\{UninstallPath}\{keyName}",
            View = view,
            Origins = [machineWide ? AppOrigin.MachineRegistry : AppOrigin.UserRegistry],
            NeedsElevation = machineWide && !elevated,
            ElevationReason = machineWide && !elevated
                ? "Installed for every user on this machine, so Windows will ask for administrator rights. Islet never asks for them."
                : null,
        };
    }

    private static DateOnly? ParseInstallDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var trimmed = raw.Trim();

        // yyyyMMdd is what installers write. Anything else is left alone rather
        // than guessed at: a wrong date is worse than no date.
        return DateOnly.TryParseExact(trimmed, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    // ---- Store packages ----

    private static List<InstalledApp> FromAppx(CancellationToken cancel)
    {
        var results = new List<InstalledApp>();

        try
        {
            var manager = new Windows.Management.Deployment.PackageManager();

            foreach (var package in manager.FindPackagesForUser(string.Empty))
            {
                cancel.ThrowIfCancellationRequested();

                // Frameworks and resource packages are not applications; they are
                // shared pieces other packages depend on, and removing one breaks
                // whatever was using it.
                if (package.IsFramework || package.IsResourcePackage) continue;

                string? name = null;
                string? publisher = null;
                string? version = null;
                DateOnly? installed = null;
                string? location = null;
                var system = false;

                try
                {
                    name = package.DisplayName;
                    if (string.IsNullOrWhiteSpace(name)) name = package.Id.Name;

                    publisher = package.PublisherDisplayName;
                    var id = package.Id.Version;
                    version = string.Create(CultureInfo.InvariantCulture, $"{id.Major}.{id.Minor}.{id.Build}.{id.Revision}");
                    installed = DateOnly.FromDateTime(package.InstalledDate.LocalDateTime);
                    system = package.SignatureKind == Windows.ApplicationModel.PackageSignatureKind.System;

                    // Package.InstalledPath arrived in 10.0.19041 and this module
                    // is compiled against an older floor, so it is asked for only
                    // where it exists. Without a path there is no strong evidence
                    // for this package's leftovers and the hunt says so.
                    if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                    {
                        location = package.InstalledPath;
                    }
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or FileNotFoundException)
                {
                    // A package mid-install, or one whose files are gone. What was
                    // read before the throw is kept; the rest stays null.
                }

                if (string.IsNullOrWhiteSpace(name)) continue;

                results.Add(new InstalledApp
                {
                    Name = name!,
                    Publisher = string.IsNullOrWhiteSpace(publisher) ? null : publisher,
                    Version = version,
                    InstalledOn = installed,
                    InstallLocation = location,
                    AppxFullName = package.Id.FullName,
                    Origins = [AppOrigin.Appx],
                    NeedsElevation = system,
                    ElevationReason = system
                        ? "Signed by Windows as part of the system. Windows will not let an ordinary account remove it."
                        : null,
                });
            }
        }
        catch (OperationCanceledException) { throw; }
#pragma warning disable CA1031 // The package manager is COM; it has many ways to be unavailable and none of them should stop the list.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Write($"upkeep: could not read Store packages: {ex.Message}");
        }

        return results;
    }

    // ---- winget ----

    private static IEnumerable<InstalledApp> FromWinget(CancellationToken cancel)
    {
        if (!WingetRunner.IsAvailable) return [];

        try
        {
            return WingetRunner.ListInstalled(cancel);
        }
        catch (OperationCanceledException) { throw; }
#pragma warning disable CA1031 // Same: winget missing or broken is not a reason to show nothing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Write($"upkeep: could not read winget's list: {ex.Message}");
            return [];
        }
    }

    // ---- merging ----

    /// <summary>
    /// Folds the four lists into one.
    ///
    /// The key is the normalised name plus the normalised publisher. Two entries
    /// with the same name and different publishers stay apart: they are two
    /// programs, and merging them would attach one's uninstaller to the other's
    /// leftovers. An entry whose source gave no publisher joins a named one only
    /// when there is exactly one candidate to join — otherwise it stands alone,
    /// which is the answer that cannot be wrong in a damaging direction.
    /// </summary>
    internal static List<InstalledApp> Merge(IEnumerable<InstalledApp> found)
    {
        ArgumentNullException.ThrowIfNull(found);

        var named = new Dictionary<string, InstalledApp>(StringComparer.Ordinal);
        var anonymous = new List<InstalledApp>();

        foreach (var app in found)
        {
            if (string.IsNullOrEmpty(app.NormalisedName)) continue;

            if (app.NormalisedPublisher.Length == 0)
            {
                anonymous.Add(app);
                continue;
            }

            var key = app.NormalisedName + "\u0000" + app.NormalisedPublisher;
            named[key] = named.TryGetValue(key, out var existing) ? Combine(existing, app) : app;
        }

        foreach (var app in anonymous)
        {
            var matches = named.Keys
                .Where(k => k.StartsWith(app.NormalisedName + "\u0000", StringComparison.Ordinal))
                .ToList();

            if (matches.Count == 1)
            {
                named[matches[0]] = Combine(named[matches[0]], app);
                continue;
            }

            var key = app.NormalisedName + "\u0000";
            named[key] = named.TryGetValue(key, out var existing) ? Combine(existing, app) : app;
        }

        return [.. named.Values];
    }

    /// <summary>
    /// Two views of one app. The registry wins where both have an answer, because
    /// its answer is the one the uninstaller was written against; everything else
    /// fills in gaps.
    /// </summary>
    private static InstalledApp Combine(InstalledApp a, InstalledApp b)
    {
        var registryFirst = a.RegistryKeyPath is not null ? a : b;
        var other = ReferenceEquals(registryFirst, a) ? b : a;

        var origins = new List<AppOrigin>(registryFirst.Origins);
        foreach (var origin in other.Origins)
        {
            if (!origins.Contains(origin)) origins.Add(origin);
        }

        return registryFirst with
        {
            Publisher = First(registryFirst.Publisher, other.Publisher),
            Version = First(registryFirst.Version, other.Version),
            InstalledOn = registryFirst.InstalledOn ?? other.InstalledOn,
            SizeBytes = registryFirst.SizeBytes > 0 ? registryFirst.SizeBytes : other.SizeBytes,
            InstallLocation = First(registryFirst.InstallLocation, other.InstallLocation),
            UninstallCommand = First(registryFirst.UninstallCommand, other.UninstallCommand),
            QuietUninstallCommand = First(registryFirst.QuietUninstallCommand, other.QuietUninstallCommand),
            RegistryKeyPath = First(registryFirst.RegistryKeyPath, other.RegistryKeyPath),
            AppxFullName = First(registryFirst.AppxFullName, other.AppxFullName),
            WingetId = First(registryFirst.WingetId, other.WingetId),
            Origins = origins,

            // Elevation is sticky. If any view of this app says it is machine-wide,
            // it is machine-wide: offering an un-elevated uninstall that will fail
            // half-way is worse than saying so up front.
            NeedsElevation = registryFirst.NeedsElevation || other.NeedsElevation,
            ElevationReason = registryFirst.ElevationReason ?? other.ElevationReason,
        };
    }

    private static string? First(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) ? a : (!string.IsNullOrWhiteSpace(b) ? b : null);

    // ---- small readers ----

    /// <summary>
    /// Whether two entries are the same application rather than two applications
    /// with the same name.
    ///
    /// Both halves are required, and that is the point: "Chat by One Vendor" and
    /// "Chat by Another Vendor" are two programs, and treating them as one would
    /// make the leftover hunt skip the very conflict it exists to catch — the
    /// folder that something still installed also answers to.
    /// </summary>
    internal static bool IsTheSameApp(InstalledApp a, InstalledApp b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        if (ReferenceEquals(a, b)) return true;
        if (a.NormalisedName.Length == 0 || a.NormalisedName != b.NormalisedName) return false;

        return a.NormalisedPublisher == b.NormalisedPublisher;
    }

    internal static bool IsElevated()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static string[] SubKeyNames(RegistryKey key)
    {
        try { return key.GetSubKeyNames(); }
        catch (System.Security.SecurityException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
        catch (IOException) { return []; }
    }

    private static RegistryKey? OpenSubKey(RegistryKey parent, string name)
    {
        try { return parent.OpenSubKey(name); }
        catch (System.Security.SecurityException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }

    private static string? Str(RegistryKey key, string name)
    {
        try { return key.GetValue(name) as string; }
        catch (System.Security.SecurityException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }

    private static int Dword(RegistryKey key, string name)
    {
        try
        {
            return key.GetValue(name) switch
            {
                int value => value,
                long value => value > int.MaxValue ? int.MaxValue : (int)value,
                _ => 0,
            };
        }
        catch (System.Security.SecurityException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
        catch (IOException) { return 0; }
    }

    private static string? Tidy(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        var trimmed = path.Trim().Trim('"');
        if (trimmed.Length == 0) return null;

        return trimmed.Length > 3
            ? trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : trimmed;
    }
}
