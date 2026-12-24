// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Microsoft.Win32;

namespace Islet.Modules.FolderRules;

/// <summary>
/// Where rules do not go. A program looks for its files where it left them, and so do Windows and
/// Git. So their folders can be neither tidied nor moved into, and are passed over when they are
/// inside a folder that is.
/// </summary>
internal sealed class Places
{
    // Not translated: names of folders.
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN", "System Volume Information", "WindowsApps", ".git", ".hg", ".svn", "node_modules",
    };

    private readonly IReadOnlyList<string> _closed;
    private readonly string _profile;
    private readonly Lazy<IReadOnlyList<string>> _programs;

    /// <param name="closed">Folders that belong to Windows and to programs, with all that is in them.</param>
    /// <param name="profile">The person's own folder, which is not refused below itself.</param>
    /// <param name="programs">Where programs say they were installed.</param>
    internal Places(IEnumerable<string> closed, string profile, Func<IEnumerable<string>> programs)
    {
        // Compared with real places below, so a folder that was moved elsewhere counts there as well.
        _closed = [.. closed.Where(static f => f.Length > 0).SelectMany(static f => new[] { f, Disk.RealFolder(f) ?? f }).Distinct(StringComparer.OrdinalIgnoreCase)];
        _profile = Disk.RealFolder(profile) ?? profile;

        // A program that says it lives in the whole of Downloads must not close Downloads.
        _programs = new(() => [.. programs().Select(static f => f.Trim().Trim('"').TrimEnd('\\'))
            .Where(f => f.Length > 3 && Path.IsPathFullyQualified(f) && !Disk.IsWithin(_profile, f) && !Disk.Same(Path.GetDirectoryName(f) ?? "", _profile))]);
    }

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
        static () => [.. Installed(), AppContext.BaseDirectory]);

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
                // The rest of the checks do without.
            }
        }

        return found;
    }

    /// <summary>Why this folder cannot be tidied, or null. <paramref name="real"/> is where it really is.</summary>
    internal string? Refusal(string folder, out string real)
    {
        real = "";
        if (!Path.IsPathFullyQualified(folder)) return Tr("Choose a folder on this PC.");
        if (folder.StartsWith(@"\\", StringComparison.Ordinal)) return Tr("Folders on another computer are not supported, because Islet could not promise to put a file back there.");
        if (!Disk.IsFolder(folder) || Disk.RealFolder(folder) is not { } found) return Tr("The folder is not there.");

        real = found;
        return Closed(found);
    }

    /// <summary>The same for where files are moved to. That folder need not be there yet.</summary>
    internal string? RefusalToMoveTo(string to, string fromReal, out string real)
    {
        real = "";
        if (!Path.IsPathFullyQualified(to)) return Tr("Choose a folder on this PC.");

        // Up to what is there, which may be behind a link, and down again by name.
        string? there = Path.GetFullPath(to);
        var rest = new Stack<string>();
        while (there is not null && !Disk.Exists(there))
        {
            rest.Push(Path.GetFileName(there));
            there = Path.GetDirectoryName(there);
        }

        if (there is null || !Disk.IsFolder(there) || Disk.RealFolder(there) is not { } found) return Tr("The folder to move to cannot be made there.");
        real = rest.Aggregate(found, Path.Combine);
        if (!Disk.Same(Path.GetPathRoot(real) ?? "", Path.GetPathRoot(fromReal) ?? "") || Disk.IdOf(found).Volume != Disk.IdOf(fromReal).Volume)
            return Tr("Choose a folder on the same drive. Moving to another drive is copying and then deleting, and Islet never deletes.");
        return Closed(real);
    }

    private string? Closed(string real)
    {
        if (Disk.Same(Path.GetPathRoot(real) ?? "", real)) return Tr("This is a whole drive. Choose a folder on it.");
        if (Disk.IsWithin(_profile, real)) return Tr("This is your whole user folder, or something above it. Choose a folder inside it.");
        if (real.Split('\\').Any(Names.Contains) || _closed.Any(f => Disk.IsWithin(real, f) || Disk.IsWithin(f, real))) return Tr("This belongs to Windows or to a program, which would no longer find its files.");
        if (_programs.Value.Any(f => Disk.IsWithin(real, f))) return Tr("A program is installed there, and would no longer find its files.");

        for (var at = real; at is not null; at = Path.GetDirectoryName(at))
        {
            if (Disk.Exists(Path.Combine(at, ".git"))) return Tr("This is part of a Git repository. Git would take every file for deleted.");
        }

        if (new DriveInfo(real).DriveType != DriveType.Fixed || (Disk.IsFolder(real) && !Disk.IdOf(real).IsKnown))
            return Tr("This drive can be taken out, or cannot tell one file from another for certain. Choose a folder on a drive inside this PC.");
        return null;
    }

    /// <summary>
    /// Passed over when it turns up inside a folder that is being tidied. The names of what is in
    /// it decide: a program is something to run with parts beside it.
    /// </summary>
    internal bool IsPassedOver(string folder, FileAttributes attributes)
    {
        if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || Disk.FillsWhenOpened(attributes) || Names.Contains(Path.GetFileName(folder))) return true;
        if (Disk.IsLink(folder, attributes)) return true;
        if (_closed.Any(f => Disk.IsWithin(folder, f)) || _programs.Value.Any(f => Disk.IsWithin(folder, f))) return true;

        // The pictures of a saved web page. "Page_files" belongs to "Page.html".
        if (Path.GetFileName(folder) is var name && name.EndsWith("_files", StringComparison.OrdinalIgnoreCase) && name[..^6] is var page
            && (Disk.Exists(Path.Combine(Path.GetDirectoryName(folder)!, page + ".html")) || Disk.Exists(Path.Combine(Path.GetDirectoryName(folder)!, page + ".htm")))) return true;

        bool runs = false, parts = false;
        foreach (var entry in new DirectoryInfo(Disk.Exact(folder)).EnumerateFileSystemInfos("*", Finder.Everything))
        {
            var ending = Groups.EndingOf(entry.Name);
            runs |= ending is "exe" or "jar" or "app";
            parts |= ending is "dll" or "pak" or "asar" or "pdb" or "so" or "class";
            if ((runs && parts) || Names.Contains(entry.Name) || (ending == "exe" && entry.Name.StartsWith("unins", StringComparison.OrdinalIgnoreCase))) return true;
        }

        return false;
    }
}
