// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.FolderRules;

/// <summary>Why a file that fits a rule is left where it is.</summary>
internal enum Left
{
    Arriving,
    InUse,
    OnlineOnly,
    Hidden,
    Shortcut,
    WebPage,
    Handled,
    NotAllowed,
    Changed,
    Gone,
}

/// <summary>One file, as the folder lists it. Nothing here opens it.</summary>
internal sealed record Found(string Path, long Length, DateTime Made, DateTime Written, FileAttributes Attributes)
{
    internal string Name => System.IO.Path.GetFileName(Path);

    /// <summary>
    /// The later of when it was made and when it was changed. A file from inside a zip can say it
    /// was written ten years ago and have arrived this morning, and this morning is what counts.
    /// </summary>
    internal DateTime Date => Made > Written ? Made : Written;
}

/// <summary>Finds the files a rule is about, going no further than it may.</summary>
internal static class Finder
{
    internal const int MostFiles = 100_000, Deepest = 20;

    internal static EnumerationOptions Everything { get; } = new() { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false };

    /// <summary>What browsers and download programs call a file they are still writing. Not translated.</summary>
    private static readonly HashSet<string> Unfinished = new(StringComparer.OrdinalIgnoreCase)
    {
        "crdownload", "part", "partial", "opdownload", "download", "tmp", "temp", "!ut", "bc!", "aria2", "dctmp", "pstmp", "filepart", "ytdl",
    };

    /// <summary>These point at something else, and mean nothing where they are not expected. Not translated.</summary>
    private static readonly HashSet<string> Shortcuts = new(StringComparer.OrdinalIgnoreCase) { "lnk", "url", "website", "appref-ms", "pif", "library-ms", "searchconnector-ms" };

    /// <param name="root">Where the rule's folder really is.</param>
    /// <param name="skip">Folders that rules move files into. What is in one has arrived.</param>
    internal static List<Found> Look(FolderRule rule, string root, IReadOnlyCollection<string> skip, Places places, CancellationToken stop)
    {
        var found = new List<Found>();
        var left = new Stack<(string Folder, int Depth)>([(root, 0)]);
        while (left.TryPop(out var next))
        {
            try
            {
                foreach (var entry in new DirectoryInfo(Disk.Exact(next.Folder)).EnumerateFileSystemInfos("*", Everything))
                {
                    stop.ThrowIfCancellationRequested();
                    var path = Path.Combine(next.Folder, entry.Name);
                    if (entry is FileInfo file)
                    {
                        found.Add(new Found(path, file.Length, file.CreationTimeUtc, file.LastWriteTimeUtc, file.Attributes));
                        if (found.Count >= MostFiles) return found;
                    }
                    else if (rule.Below && next.Depth < Deepest && !skip.Any(s => Disk.Same(s, path)) && !places.IsPassedOver(path, entry.Attributes))
                    {
                        left.Push((path, next.Depth + 1));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Gone or closed to us meanwhile. What is left can still be looked at.
            }
        }

        return found;
    }

    /// <summary>Whether everything the rule asks for is true. The sites come last, because they are read from the disk.</summary>
    internal static bool Fits(FolderRule rule, Found file, DateTime now)
    {
        var name = file.Name;
        if ((rule.Groups.Count > 0 || rule.Endings.Count > 0) &&
            !(Groups.Of(name) is { } group && rule.Groups.Contains(group)) && !rule.Endings.Contains(Groups.EndingOf(name))) return false;
        if (rule.Words.Count > 0 && !rule.Words.Any(w => name.Contains(w, StringComparison.CurrentCultureIgnoreCase))) return false;
        if (file.Length < rule.LeastBytes || (rule.MostBytes > 0 && file.Length > rule.MostBytes)) return false;

        // A file from the future is not old, whatever the clock has been through.
        if (rule.Days > 0 && now - file.Date < TimeSpan.FromDays(rule.Days)) return false;
        if (rule.Sites.Count == 0) return true;
        return !Disk.IsOnlineOnly(file.Attributes) &&
            Disk.SitesOf(file.Path).Any(site => rule.Sites.Any(wanted => site == wanted || site.EndsWith("." + wanted, StringComparison.Ordinal)));
    }

    /// <summary>Why a file is left alone, going by its name and what the folder says about it. Null when nothing speaks against it.</summary>
    internal static Left? Untouchable(Found file)
    {
        if ((file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return Left.Hidden;
        if (Disk.IsOnlineOnly(file.Attributes)) return Left.OnlineOnly;

        var ending = Groups.EndingOf(file.Name);
        if (Shortcuts.Contains(ending) || Disk.IsLink(file.Path, file.Attributes)) return Left.Shortcut;
        if (Unfinished.Contains(ending) || file.Name[0] is '~' or '.' || (file.Attributes & FileAttributes.Temporary) != 0) return Left.Arriving;

        // Firefox keeps the place with an empty file and writes to "report.pdf.part" beside it.
        if (file.Length == 0 || Unfinished.Any(e => Disk.Exists(file.Path + "." + e))) return Left.Arriving;

        // A saved page looks for its pictures in the folder beside it.
        return ending is "htm" or "html" && Disk.IsFolder(Path.Combine(Path.GetDirectoryName(file.Path)!, Path.GetFileNameWithoutExtension(file.Name) + "_files")) ? Left.WebPage : null;
    }
}
