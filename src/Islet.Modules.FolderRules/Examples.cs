// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.FolderRules;

/// <summary>Ready-made rules. They open in the editor, and like any other do nothing until they are switched on.</summary>
internal static class Examples
{
    /// <param name="downloads">Where Downloads is.</param>
    /// <param name="pictures">Where Pictures is.</param>
    internal static IReadOnlyList<FolderRule> All(string downloads, string pictures)
    {
        if (downloads.Length == 0 || pictures.Length == 0) return [];
        return
        [
            new() { Name = Tr("Old installers to the Recycle Bin"), Folder = downloads, Groups = [Group.Installers], Do = Deed.Recycle, Days = 30 },

            // Not translated: names on the disk stay the same when the language changes.
            new() { Name = Tr("Sort Downloads by type"), Folder = downloads, Days = 7, Do = Deed.Move, To = Path.Combine(downloads, "Sorted"), Sub = SubFolder.Type },
            new() { Name = Tr("Downloaded pictures, by month"), Folder = downloads, Groups = [Group.Pictures], Do = Deed.Move, To = Path.Combine(pictures, "Downloaded"), Sub = SubFolder.Month },
            new() { Name = Tr("Put the date in front of documents"), Folder = downloads, Groups = [Group.Documents], Do = Deed.Rename, Pattern = "{date} {name}" },
        ];
    }
}
