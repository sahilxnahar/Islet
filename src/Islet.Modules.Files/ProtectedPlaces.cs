// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Files;

/// <summary>
/// Where the duplicate finder does not go.
///
/// Two identical files in a program's folder are not a mistake: each program looks for
/// its own copy. So folders that belong to Windows, to programs or to a tool are neither
/// searched nor removed from, whichever folder was picked above them.
/// </summary>
internal static class ProtectedPlaces
{
    /// <summary>Folders something else keeps in order, wherever they are.</summary>
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN", "System Volume Information", "WindowsApps", ".git", ".hg", ".svn", "node_modules",
    };

    private static readonly Lazy<IReadOnlyList<string>> Folders = new(() =>
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return [.. new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                profile.Length == 0 ? string.Empty : Path.Combine(profile, "AppData"),
            }
            .Where(f => f.Length > 0)
            // Compared with real places below, so a moved AppData has to be one as well.
            .SelectMany(f => new[] { f, Disk.RealFolder(f) ?? f })
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    });

    /// <summary>The path must already be the real one, with every link followed.</summary>
    internal static bool Covers(string path) =>
        path.Split('\\').Any(Names.Contains) || Folders.Value.Any(f => Disk.IsWithin(path, f));
}
