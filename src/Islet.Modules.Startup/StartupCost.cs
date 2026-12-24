// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Startup;

/// <summary>One running process, as Windows counts it.</summary>
/// <param name="Read">
/// Everything the process has read through file handles. Not the same as disk reads:
/// a read answered from memory counts, and code paged in from disk does not.
/// </param>
internal sealed record ProcessRow(
    int Id, int ParentId, int Session, string Name, string? Path,
    DateTime StartedUtc, TimeSpan Processor, long Read, long PrivateBytes, long InMemory);

/// <summary>What the running processes of one entry add up to, since each of them started.</summary>
/// <param name="AlsoStarted">Programs it started that belong to something else, and are not in the figures.</param>
internal sealed record RunningCost(
    int Processes, DateTime StartedUtc, TimeSpan Processor, long Read, long PrivateBytes, long InMemory,
    IReadOnlyList<string> AlsoStarted);

/// <summary>
/// Working out which running processes are an entry's, and adding them up.
///
/// The rule is narrow on purpose. A launcher is the parent of everything it launches,
/// so "all its descendants" would charge Flow Launcher for every browser opened with
/// it. A child counts when it comes from the program's own folder or is one of
/// Windows' helper processes doing the program's work; any other child is named on
/// the page and left out of the sum.
/// </summary>
internal static class StartupCost
{
    /// <summary>Processes that exist only to do their parent's work, wherever they live.</summary>
    private static readonly HashSet<string> Helpers = new(StringComparer.OrdinalIgnoreCase)
    {
        "msedgewebview2.exe", "conhost.exe", "OpenConsole.exe",
    };

    internal static RunningCost? Of(
        StartupEntry entry, IReadOnlyList<ProcessRow> processes, int session, LaunchRecord? launch)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(processes);

        var program = entry.Parsed is { IsHosted: false, Program.Length: > 0 } parsed ? parsed.Program : null;
        var folders = OwnFolders(program, entry.PackageFolders);

        var mine = new Dictionary<int, ProcessRow>();
        foreach (var process in processes)
        {
            // Another session is another person, or a service with the same file name.
            if (process.Session != session) continue;
            if (IsRoot(process, entry, program, folders, launch)) mine[process.Id] = process;
        }

        if (mine.Count == 0) return null;

        var others = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var grew = true; grew;)
        {
            grew = false;

            foreach (var process in processes)
            {
                if (process.Session != session || mine.ContainsKey(process.Id)) continue;
                if (!mine.TryGetValue(process.ParentId, out var parent)) continue;

                // Process numbers are reused. A child older than its parent is the
                // child of whatever had that number before.
                if (process.StartedUtc < parent.StartedUtc) continue;

                if (Helpers.Contains(process.Name) || IsInside(process.Path, folders))
                {
                    mine[process.Id] = process;
                    grew = true;
                }
                else
                {
                    others.Add(process.Name);
                }
            }
        }

        return new RunningCost(
            mine.Count,
            mine.Values.Min(p => p.StartedUtc),
            TimeSpan.FromTicks(mine.Values.Sum(p => p.Processor.Ticks)),
            mine.Values.Sum(p => p.Read),
            mine.Values.Sum(p => p.PrivateBytes),
            mine.Values.Sum(p => p.InMemory),
            [.. others]);
    }

    private static bool IsRoot(
        ProcessRow process, StartupEntry entry, string? program, List<string> folders, LaunchRecord? launch)
    {
        // The number Windows wrote down when it started this entry, provided the
        // process that has the number now is the one that was started then. The name has
        // to agree as well as the time: on the laptop this was written on, Wispr Flow's
        // starter left and Chrome was given its number inside the same second.
        if (launch is not null && process.Id == launch.ProcessId
            && entry.Parsed is { } parsed
            && process.Name.Equals(CommandLine.FileName(parsed.Program), StringComparison.OrdinalIgnoreCase)
            && process.StartedUtc >= launch.BeganUtc.AddSeconds(-1)
            && process.StartedUtc <= launch.EndedUtc.AddSeconds(1)) return true;

        if (process.Path is null) return false;
        if (program is not null && process.Path.Equals(program, StringComparison.OrdinalIgnoreCase)) return true;
        if (IsInside(process.Path, entry.PackageFolders)) return true;

        // Programs that update themselves register a small starter which runs the real
        // one from a folder beneath it: WisprFlow\Wispr Flow.exe starts
        // WisprFlow\app-1.6\Wispr Flow.exe and leaves. Same name, same tree.
        return program is not null
               && CommandLine.FileName(process.Path).Equals(CommandLine.FileName(program), StringComparison.OrdinalIgnoreCase)
               && IsInside(process.Path, folders);
    }

    private static List<string> OwnFolders(string? program, IReadOnlyList<string> package)
    {
        var folders = new List<string>(package);

        if (program is null) return folders;

        var at = program.LastIndexOf('\\');
        if (at <= 0) return folders;

        var folder = program[..at];
        if (!IsShared(folder)) folders.Add(folder);

        return folders;
    }

    /// <summary>Folders that hold many unrelated programs, so being in one says nothing.</summary>
    internal static bool IsShared(string folder)
    {
        var parts = folder.TrimEnd('\\').Split('\\');
        if (parts.Length <= 1) return true;

        if (parts[1].Equals("Windows", StringComparison.OrdinalIgnoreCase))
        {
            // Below the driver store each driver has a folder of its own.
            return !folder.Contains(@"\FileRepository\", StringComparison.OrdinalIgnoreCase);
        }

        return parts.Length == 2;
    }

    private static bool IsInside(string? path, IReadOnlyList<string> folders) =>
        path is not null && folders.Any(f =>
            path.Length > f.Length + 1 && path[f.Length] == '\\'
            && path.StartsWith(f, StringComparison.OrdinalIgnoreCase));
}
