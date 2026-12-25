// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using Islet.Core;

namespace Islet.Modules.Storage;

/// <summary>A program with all of its processes.</summary>
/// <param name="Key">Its file, or its name where there is none. Stays the same from one look to the next.</param>
internal sealed record ProgramUse(string Key, string Name, string? Path, long Private, IReadOnlyList<int> Ids);

/// <summary>
/// Puts the many processes of one program together.
///
/// Processes that run the same file are one program: a browser has one for each tab. Two kinds of
/// process only ever work for another program, and are counted with that one: the browser parts
/// that apps show their own pages with, and the window behind a command line.
/// </summary>
internal static class Programs
{
    // Not translated: names of files and processes.
    private static readonly HashSet<string> Helpers = new(StringComparer.OrdinalIgnoreCase) { "msedgewebview2.exe", "conhost.exe", "OpenConsole.exe" };

    /// <summary>Windows' own bookkeeping, which it lists as if they were programs.</summary>
    // Not translated: names of processes.
    private static readonly HashSet<string> OfWindows = new(StringComparer.OrdinalIgnoreCase) { "System", "Secure System", "Registry" };

    internal static bool IsCompressed(ProcessRow row) => row.Path is null && row.Name is "Memory Compression" or "MemCompression";

    /// <param name="nameOf">From the file of a program to what it is called.</param>
    /// <returns>Biggest first, what is held compressed for all of them.</returns>
    internal static (List<ProgramUse> Programs, long Compressed) Group(IReadOnlyList<ProcessRow> rows, Func<string, string> nameOf)
    {
        long compressed = 0;
        var byId = new Dictionary<int, ProcessRow>(rows.Count);
        foreach (var row in rows) byId[row.Id] = row;

        var groups = new Dictionary<string, (string? Path, string Name, long Private, List<int> Ids)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (IsCompressed(row))
            {
                compressed += row.Private;
                continue;
            }

            // Left out here, and so part of what is left over: Windows itself.
            if (row.Path is null && OfWindows.Contains(row.Name)) continue;

            var owner = OwnerOf(row, byId);
            var key = owner.Path ?? owner.Name;
            if (!groups.TryGetValue(key, out var group)) group = (owner.Path, owner.Name, 0, []);
            group.Private += row.Private;
            group.Ids.Add(row.Id);
            groups[key] = group;
        }

        var programs = groups.Select(g => new ProgramUse(g.Key.ToLowerInvariant(),
            g.Value.Path is { } path ? nameOf(path) : Plain(g.Value.Name), g.Value.Path, g.Value.Private, g.Value.Ids)).ToList();
        programs.Sort(static (a, b) => b.Private.CompareTo(a.Private) is var by and not 0 ? by : string.CompareOrdinal(a.Key, b.Key));
        return (programs, compressed);
    }

    private static ProcessRow OwnerOf(ProcessRow row, Dictionary<int, ProcessRow> byId)
    {
        var at = row;
        for (var steps = 0; Helpers.Contains(at.Name) && steps < 16; steps++)
        {
            // A number is used again after its process has ended. A parent is always older.
            if (!byId.TryGetValue(at.Parent, out var parent) || parent.Started > at.Started || parent.Path is null) return row;
            at = parent;
        }

        // Started by the part of Windows that starts apps on request, which it does not work for.
        return IsStarter(at.Name) ? row : at;
    }

    private static bool IsStarter(string name) => name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("services.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("csrss.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("RuntimeBroker.exe", StringComparison.OrdinalIgnoreCase);

    internal static string Plain(string file)
    {
        // Not a program but the memory of a whole computer inside this one.
        if (file.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase)) return Tr("Virtual machines, such as Linux on Windows");

        var name = file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
        return name.Length == 0 ? Tr("A program with no name") : char.ToUpperInvariant(name[0]) + name[1..];
    }
}

/// <summary>What a program calls itself, read once from its file.</summary>
internal sealed class ProgramNames
{
    private const int Longest = 60;
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    internal string Of(string path)
    {
        if (_names.TryGetValue(path, out var known)) return known;
        var file = Path.GetFileName(path);

        // Dozens of these run everything Windows does in the background, and it calls them "Host
        // Process for Windows Services".
        var name = file.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? Tr("Windows services") : Described(path) ?? Programs.Plain(file);
        if (name.Length > Longest) name = name[..Longest].TrimEnd() + "…";
        return _names[path] = name;
    }

    private static string? Described(string path)
    {
        // Another computer may take seconds to answer.
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        try
        {
            var text = DescribedName.FromDescription(FileVersionInfo.GetVersionInfo(path).FileDescription);
            return text is null ? null : new string([.. text.Where(static c => !char.IsControl(c))]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
