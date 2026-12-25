// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Microsoft.Win32;

namespace Islet.Modules.Storage;

/// <summary>
/// What may not be moved to the Recycle Bin from here, however much room it takes.
///
/// The page shows a whole drive, most of which is not the person's to throw away. Everything is
/// compared by where it really is, and whatever cannot be placed for certain is refused.
/// </summary>
internal sealed class Places
{
    // Not translated: names of folders and files.
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "WindowsApps", ".git", ".hg", ".svn",
    };

    /// <summary>At the top of a drive these belong to Windows. Anywhere else they are only names.</summary>
    // Not translated: names of folders and files.
    private static readonly HashSet<string> TopNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "Program Files (Arm)", "ProgramData", "Users", "Documents and Settings",
        "Recovery", "Boot", "EFI", "PerfLogs", "Config.Msi", "MSOCache", "OneDriveTemp", "WindowsAzure", "WpSystem", "WUDownloadCache",
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "bootTel.dat", "DumpStack.log", "DumpStack.log.tmp",
    };

    private static readonly string[] OneDrives = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];

    private readonly IReadOnlyList<string> _closed;
    private readonly IReadOnlyList<string> _own;
    private readonly string _profile;
    private readonly string _users;
    private readonly Lazy<IReadOnlyList<string>> _programs;

    /// <param name="closed">Folders of Windows and of programs, with all that is in them.</param>
    /// <param name="profile">The person's own folder. What is inside may go, itself not.</param>
    /// <param name="own">Folders Windows puts things in for the person, like Documents. The same.</param>
    /// <param name="programs">Where programs say they were installed.</param>
    internal Places(IEnumerable<string> closed, string profile, IEnumerable<string> own, Func<IEnumerable<string>> programs)
    {
        _closed = Both(closed);
        _own = Both(own);
        _profile = Disk.RealPath(profile) ?? profile;
        _users = Path.GetDirectoryName(_profile) ?? "";

        // A program that says it lives in the whole of Downloads must not close Downloads.
        _programs = new(() => [.. Both(programs().Select(static f => f.Trim().Trim('"').TrimEnd('\\')).Where(static f => f.Length > 3 && Path.IsPathFullyQualified(f)))
            .Where(f => !Disk.IsWithin(_profile, f) && !_own.Any(o => Disk.IsWithin(o, f)))]);
    }

    /// <summary>As written and where it really is, so that a folder that was moved elsewhere counts there as well.</summary>
    private static List<string> Both(IEnumerable<string> folders) =>
        [.. folders.Where(static f => f.Length > 0).SelectMany(static f => new[] { f, Disk.RealPath(f) ?? f }).Distinct(StringComparer.OrdinalIgnoreCase)];

    internal static Places OfThisPc() => new(
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } own ? Path.Combine(own, "AppData") : "",
        ],
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        OwnFolders(),
        static () => [.. Installed(), AppContext.BaseDirectory]);

    /// <summary>Desktop, Documents, Downloads and the rest, wherever they were moved to, and OneDrive.</summary>
    private static List<string> OwnFolders()
    {
        List<string> found = [.. OneDrives.Select(static n => Environment.GetEnvironmentVariable(n) ?? "")];
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
            foreach (var name in key?.GetValueNames() ?? [])
                if (key!.GetValue(name) is string { Length: > 3 } folder && Path.IsPathFullyQualified(folder)) found.Add(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // The usual places are named below.
        }

        foreach (var usual in new[]
        {
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
        }) found.Add(Environment.GetFolderPath(usual));
        if (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } profile) found.Add(Path.Combine(profile, "Downloads"));
        return found;
    }

    /// <summary>What programs wrote down about themselves for the list in Windows' settings.</summary>
    private static List<string> Installed()
    {
        const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        var found = new List<string>();
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var list = root.OpenSubKey(Uninstall);
                foreach (var name in list?.GetSubKeyNames() ?? [])
                {
                    using var program = list!.OpenSubKey(name);
                    if (program?.GetValue("InstallLocation") is string { Length: > 0 } place) found.Add(place);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // The rest of the rules do without.
            }
        }

        return found;
    }

    /// <summary>Why this may not be moved away, or null. Asks the disk, so not on the UI thread.</summary>
    internal string? Refusal(string path)
    {
        if (!Path.IsPathFullyQualified(path)) return Tr("Windows could not say for certain where this is.");
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return Tr("This is on another computer, which has no Recycle Bin for it.");
        if (Disk.IsDrive(path)) return Tr("This is a whole drive.");
        if (Disk.AttributesOf(path) is not { } attributes) return Tr("It is no longer there.");
        if ((attributes & Disk.Reparse) != 0 && Disk.IsLinkTag(Disk.TagOf(path))) return Tr("This is a link to another place. What it points to is not here.");

        // It was found without following a link, so if one leads here now somebody has changed it since.
        if (Disk.RealPath(path) is not { } real || !Disk.Same(real, path)) return Tr("The way to it has changed since it was looked at. Look again.");

        if (IsWindowsOwn(real, attributes)) return Tr("This belongs to Windows.");

        // Before the next, which AppData inside it would answer to.
        if (Disk.IsWithin(_profile, real)) return Tr("This is your whole user folder, or something above it.");
        if (_closed.Any(f => Disk.IsWithin(real, f) || Disk.IsWithin(f, real))) return Tr("This belongs to Windows or to a program, which would no longer find its files.");
        if (_own.Any(f => Disk.IsWithin(f, real))) return Tr("Windows keeps your things in this folder, so it has to stay. You can move what is in it.");
        if (IsSomebodyElses(real)) return Tr("This belongs to another account on this PC.");
        if (real.Split('\\') is [_, "XboxGames", ..] || _programs.Value.Any(f => Disk.IsWithin(real, f) || Disk.IsWithin(f, real))) return Tr("A program is installed here. Uninstall it instead, so that nothing is left half there.");
        return null;
    }

    private static bool IsWindowsOwn(string real, uint attributes)
    {
        const uint System = 0x4;
        var parts = real.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return (attributes & System) != 0 || parts.Any(Names.Contains)
            || (parts.Length > 1 && (parts[1].StartsWith('$') || (TopNames.Contains(parts[1]) && (parts.Length == 2 || !parts[1].Equals("Users", StringComparison.OrdinalIgnoreCase)))));
    }

    /// <summary>Beside the person's own folder: another account, or its whole folder. Public is everybody's.</summary>
    private bool IsSomebodyElses(string real)
    {
        if (_users.Length == 0 || !Disk.IsWithin(real, _users) || Disk.IsWithin(real, _profile)) return false;
        var below = real[_users.TrimEnd('\\').Length..].TrimStart('\\');
        return !below.StartsWith(@"Public\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>In a folder OneDrive or another like it keeps the same everywhere, so that it goes from the other devices too.</summary>
    internal static bool IsKeptOnline(string path)
    {
        foreach (var name in OneDrives)
            if (Environment.GetEnvironmentVariable(name) is { Length: > 3 } folder && Disk.IsWithin(path, folder)) return true;

        try { return NativeMethods.CfGetSyncRootInfoByPath(path, 0, out _, sizeof(long), out _) == 0; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}
