// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;

namespace Islet.Modules.Preview;

/// <summary>What is in a folder, and how much of it there is.</summary>
internal static class FolderList
{
    /// <summary>Counting stops here and says so. Somebody may have pressed Space on the whole of a drive.</summary>
    internal const long MostCounted = 500_000;
    internal static readonly TimeSpan LongestCount = TimeSpan.FromSeconds(30);

    private static readonly EnumerationOptions Everything = new() { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false };

    internal static Content Load(Facts facts, CancellationToken stop)
    {
        var here = new List<(string Name, bool IsFolder, long Length, DateTime Modified)>();
        var more = false;
        foreach (var entry in new DirectoryInfo(Disk.Exact(facts.Path)).EnumerateFileSystemInfos("*", Everything))
        {
            stop.ThrowIfCancellationRequested();

            // What File Explorer does not show either: desktop.ini and its like.
            if ((entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
            if (more = here.Count == Loader.MostRows) break;
            here.Add((entry.Name, entry is DirectoryInfo, (entry as FileInfo)?.Length ?? 0, entry.LastWriteTime));
        }

        var rows = here.OrderByDescending(static e => e.IsFolder).ThenBy(static e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var content = new TableContent(
            [Tr("Name"), Tr("Size"), Tr("Changed", "a column of dates")],
            [.. rows.Select(static e => new[] { ZipList.Clean(e.Name) + (e.IsFolder ? "\\" : ""), e.IsFolder ? "" : Say.Size(e.Length), Say.When(e.Modified) })],
            [Math.Min(70, here.Select(static e => e.Name.Length + 1).DefaultIfEmpty(10).Max()), 10, 22],
            [false, true, false])
        {
            About = here.Count == 0 ? Tr("This folder is empty.") : "",
            Note = more ? Tr($"Only the first {here.Count:N0} are listed.") : "",
        };

        if (facts.IsDrive) return content with { About = OfDrive(facts.Path) };
        return here.Count == 0 ? content : content with { Later = (say, token) => Count(facts.Path, say, token) };
    }

    private static string OfDrive(string path)
    {
        var drive = new DriveInfo(path);
        return drive.IsReady ? Tr($"{Say.Size(drive.AvailableFreeSpace)} free of {Say.Size(drive.TotalSize)}") : "";
    }

    /// <summary>Adds up everything below, saying how far it has got four times a second.</summary>
    internal static void Count(string folder, Action<string> say, CancellationToken stop, long most = MostCounted)
    {
        long files = 0, folders = 0, bytes = 0;
        var left = new Stack<string>([Disk.Exact(folder)]);
        var began = Stopwatch.GetTimestamp();
        var said = began;
        var unfinished = false;

        while (left.TryPop(out var next) && !unfinished)
        {
            try
            {
                foreach (var entry in new DirectoryInfo(next).EnumerateFileSystemInfos("*", Everything))
                {
                    stop.ThrowIfCancellationRequested();
                    if (entry is FileInfo file)
                    {
                        files++;
                        bytes += file.Length;
                    }
                    else
                    {
                        folders++;

                        // A link leads somewhere else, or round in a circle. An online-only folder
                        // would be filled in by looking.
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || Disk.FillsWhenOpened(entry.Attributes)) continue;
                        left.Push(entry.FullName);
                    }

                    if (unfinished = files + folders >= most || Stopwatch.GetElapsedTime(began) > LongestCount) break;
                    if (Stopwatch.GetElapsedTime(said).TotalMilliseconds < 250) continue;
                    said = Stopwatch.GetTimestamp();
                    say(Tr($"{Say.Files(files)}, {Say.Size(bytes)} so far…"));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Gone meanwhile. What is left still adds up.
            }
        }

        var found = folders == 0 ? Say.Files(files) : Tr($"{Say.Files(files)} in {Say.Folders(folders)}");
        say(unfinished ? Tr($"More than {found}, {Say.Size(bytes)}") : Tr($"{found}, {Say.Size(bytes)}"));
    }
}
