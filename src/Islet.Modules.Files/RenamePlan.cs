// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.RegularExpressions;

namespace Islet.Modules.Files;

/// <summary>One file in the list, as it was when it was added.</summary>
internal sealed class RenameItem(string path, DateTime changed, DateTime created)
{
    private bool _asked;
    private DateTime? _taken;

    internal string Path { get; } = path;
    internal string Folder { get; } = System.IO.Path.GetDirectoryName(path) ?? path;
    internal string Name { get; } = System.IO.Path.GetFileName(path);
    internal DateTime Changed { get; } = changed;
    internal DateTime Created { get; } = created;

    /// <summary>Read the first time it is wanted: opening every file to add it to a list would be slow.</summary>
    internal DateTime? Taken()
    {
        if (!_asked) _taken = PhotoDate.Read(Path);
        _asked = true;
        return _taken;
    }

    internal DateTime? DateFor(DateSource source) => source switch
    {
        DateSource.Created => Created,
        DateSource.Taken => Taken(),
        DateSource.TakenOrChanged => Taken() ?? Changed,
        _ => Changed,
    };
}

internal enum RowState { Same, Ready, Refused }

/// <summary>An old name, the new one, and why not if not.</summary>
internal sealed record RenameRow(RenameItem Item, string NewName, RowState State, string? Why)
{
    internal string OldName => Item.Name;
}

/// <summary>
/// Every new name, worked out and checked before anything is touched.
///
/// Nothing is renamed while one row is refused. Leaving the bad ones out silently would
/// change what the others mean: a number would be missing, or a name would still be taken.
/// </summary>
internal sealed record RenamePlan(IReadOnlyList<RenameRow> Rows, string? Problem)
{
    internal static RenamePlan Empty { get; } = new([], null);

    internal int Ready { get; } = Rows.Count(r => r.State == RowState.Ready);
    internal int Refused { get; } = Rows.Count(r => r.State == RowState.Refused);

    internal bool CanRun => Problem is null && Refused == 0 && Ready > 0;

    /// <summary>
    /// Two names Windows would treat as one. It compares them without case, and a folder
    /// where that has been changed is treated the same, which can only refuse too much.
    /// </summary>
    private static string Key(string folder, string name) => folder + "\\" + name;

    internal static RenamePlan Build(IReadOnlyList<RenameItem> items, RenameRules rules, CancellationToken cancel = default)
    {
        if (rules.PatternProblem() is { } problem)
            return new RenamePlan([.. items.Select(Untouched)], problem);

        var name = rules.Compile();
        var rows = new List<RenameRow>(items.Count);

        for (var i = 0; i < items.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                rows.Add(First(items[i], i, rules, name));
            }
            catch (RegexMatchTimeoutException)
            {
                // If it ran away on this name it will on others. Ten thousand times a
                // quarter of a second is not worth waiting for.
                return new RenamePlan([.. items.Select(Untouched)], $"That pattern takes too long on \u201c{items[i].Name}\u201d.");
            }
        }

        // Names being given up in this rename are free to take. That is what lets a and b
        // change places, and lets a file change only the case of its own name.
        var leaving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var wanted = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (row.State == RowState.Ready) leaving.Add(Key(row.Item.Folder, row.OldName));
            var target = Key(row.Item.Folder, row.NewName);
            wanted[target] = wanted.GetValueOrDefault(target) + 1;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();

            var row = rows[i];
            if (row.State != RowState.Ready) continue;

            var target = Key(row.Item.Folder, row.NewName);
            if (wanted[target] > 1) rows[i] = Refuse(row, "Another file in the list would have the same name.");
            else if (!leaving.Contains(target) && Disk.Exists(target)) rows[i] = Refuse(row, "Something with that name is already there.");
        }

        return new RenamePlan(rows, null);
    }

    private static RenameRow First(RenameItem item, int index, RenameRules rules, Func<string, int, DateTime?, string> name)
    {
        // A file whose own name breaks the rules can only be reached by programs that go
        // out of their way to, and the undo could not promise to put it back.
        if (NameCheck.Problem(item.Name) is not null)
            return new RenameRow(item, item.Name, RowState.Refused, "The name it has now is one Windows does not allow, so Islet leaves it alone.");

        DateTime? date = null;
        if (rules.NeedsDate && (date = item.DateFor(rules.DateFrom)) is null)
            return new RenameRow(item, item.Name, RowState.Refused, "There is no date taken in this file.");

        var wanted = name(item.Name, index, date);
        var row = new RenameRow(item, wanted, RowState.Ready, null);
        if (string.Equals(wanted, item.Name, StringComparison.Ordinal)) return row with { State = RowState.Same };

        return (NameCheck.Problem(wanted) ?? NameCheck.PathProblem(item.Folder, wanted, item.Name)) is { } why
            ? Refuse(row, why) : row;
    }

    private static RenameRow Untouched(RenameItem item) => new(item, item.Name, RowState.Same, null);

    private static RenameRow Refuse(RenameRow row, string why) => row with { State = RowState.Refused, Why = why };
}

internal enum ListOrder { Name, Changed, Created, AsAdded }

/// <summary>Turning what was dropped or picked into a list of files.</summary>
internal static class RenameList
{
    /// <summary>More than this and the page stops being a list anybody reads before pressing the button.</summary>
    internal const int Most = 10_000;

    /// <summary>
    /// The files themselves, and the files inside any folder. Inside a folder, hidden and
    /// system files are passed over and links are not followed. Folders are never renamed.
    /// </summary>
    internal static (List<RenameItem> Items, bool Full) Collect(
        IEnumerable<string> paths, bool subfolders, IEnumerable<string> already, CancellationToken cancel = default)
    {
        var seen = new HashSet<string>(already, StringComparer.OrdinalIgnoreCase);
        var items = new List<RenameItem>();
        var room = Most - seen.Count;

        bool Add(FileInfo file)
        {
            if (!seen.Add(file.FullName)) return true;
            if (items.Count >= room) return false;
            items.Add(new RenameItem(file.FullName, file.LastWriteTime, file.CreationTime));
            return true;
        }

        foreach (var path in paths)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (File.Exists(path))
                {
                    if (!Add(new FileInfo(path))) return (items, true);
                    continue;
                }

                var waiting = new Stack<DirectoryInfo>([new DirectoryInfo(path)]);
                while (waiting.TryPop(out var folder))
                {
                    foreach (var entry in folder.EnumerateFileSystemInfos("*", Inside))
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (entry is FileInfo file)
                        {
                            if (!Add(file)) return (items, true);
                        }
                        else if (subfolders && entry is DirectoryInfo below && !Disk.IsLink(below.FullName, below.Attributes))
                        {
                            waiting.Push(below);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The folder went away or is not ours to read. The list shows what there is.
            }
        }

        return (items, false);
    }

    private static readonly EnumerationOptions Inside = new()
    {
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        IgnoreInaccessible = true,
    };

    /// <summary>File Explorer's own order for names: 2 before 10.</summary>
    internal static IReadOnlyList<RenameItem> Sort(IEnumerable<RenameItem> items, ListOrder order)
    {
        var byName = Comparer<string>.Create(NativeMethods.StrCmpLogicalW);
        return order switch
        {
            ListOrder.AsAdded => [.. items],
            ListOrder.Changed => [.. items.OrderBy(i => i.Changed).ThenBy(i => i.Path, byName)],
            ListOrder.Created => [.. items.OrderBy(i => i.Created).ThenBy(i => i.Path, byName)],
            _ => [.. items.OrderBy(i => i.Folder, byName).ThenBy(i => i.Name, byName)],
        };
    }
}
