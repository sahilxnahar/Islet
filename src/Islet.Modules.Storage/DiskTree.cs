// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;

namespace Islet.Modules.Storage;

/// <summary>What is known about the inside of a folder.</summary>
internal enum FolderState : byte
{
    Waiting,
    Read,

    /// <summary>Windows did not let us look, or stopped part of the way. Never shown as empty.</summary>
    Refused,

    /// <summary>Its list of files is only online, and asking for it would fetch it.</summary>
    OnlineOnly,
}

/// <summary>A folder, as the page shows it.</summary>
internal readonly record struct FolderLine(int Id, string Name, long Size, int Files, FolderState State, bool HoldsRefused);

/// <summary>A file big enough to be kept by name.</summary>
internal readonly record struct BigFile(int Folder, string Name, long Size, long Touched, Kind Kind, bool Online);

/// <summary>A folder and what is directly in it.</summary>
/// <param name="Rest">The files that were not kept by name, all together.</param>
internal sealed record Contents(int Id, string Path, long Size, int FileCount, FolderState State,
    IReadOnlyList<FolderLine> Folders, IReadOnlyList<BigFile> Files, long Rest, int RestCount);

/// <summary>What a scan has come to so far.</summary>
internal sealed record Tally
{
    internal long Size { get; init; }

    /// <summary>How long the files are, which is what the Recycle Bin counts by.</summary>
    internal long Length { get; init; }

    internal int Files { get; init; }
    internal int Folders { get; init; }

    internal int Links { get; init; }
    internal int Refused { get; init; }

    /// <summary>More names of files that were already counted, and what they would have added.</summary>
    internal int SecondNames { get; init; }
    internal long SecondNamesSize { get; init; }

    internal int OnlineFiles { get; init; }
    internal long OnlineSize { get; init; }
    internal int OnlineFolders { get; init; }

    /// <summary>Compressed or with holes in them: longer than what they take up, and by how much altogether.</summary>
    internal int Squeezed { get; init; }
    internal long SqueezedBy { get; init; }

    /// <summary>In letters, from the folder that was scanned.</summary>
    internal int LongestPath { get; init; }

    internal IReadOnlyList<(long Size, int Files)> ByKind { get; init; } = [];
}

/// <summary>
/// What a scan found, in memory only.
///
/// Every folder is kept, because each can be gone into. Of the files only the biggest are kept
/// by name, some tens of thousands, and the rest are a sum in their folder: a drive has a
/// million files, and nobody looks for space in the ones of four kilobytes. How big a file
/// has to be follows from how many there are, so in a small folder every one has its name.
/// </summary>
internal sealed class DiskTree
{
    /// <summary>When there are more than this, the smaller half goes.</summary>
    internal const int MostFiles = 30_000;

    private struct Folder
    {
        internal string Name;
        internal long Own;
        internal long Total;
        internal int Parent;
        internal int FirstChild;
        internal int NextSibling;
        internal int OwnFiles;
        internal int Files;
        internal FolderState State;
        internal bool HoldsRefused;
    }

    // In blocks and not in one list: a list that grows is copied, and for a while there are two.
    private const int BlockBits = 12;
    private readonly List<Folder[]> _blocks = [];
    private readonly Lock _gate = new();
    private readonly SeenFiles _seen;
    private readonly long[] _kindSize = new long[Kinds.Count];
    private readonly int[] _kindFiles = new int[Kinds.Count];
    private List<BigFile> _big = [];
    private int _count;
    private Tally _tally = new();

    internal DiskTree(string root, bool numberIsPlace)
    {
        Root = root;
        _seen = new SeenFiles(numberIsPlace);
        Add(root, -1);
    }

    /// <summary>The path that was asked for, with links followed.</summary>
    internal string Root { get; }

    /// <summary>Only files bigger than this are kept by name.</summary>
    internal long Floor { get; private set; } = -1;

    private ref Folder At(int id) => ref _blocks[id >> BlockBits][id & ((1 << BlockBits) - 1)];

    private int Add(string name, int parent)
    {
        var id = _count++;
        if (id >> BlockBits == _blocks.Count) _blocks.Add(new Folder[1 << BlockBits]);
        ref var folder = ref At(id);
        folder = new Folder { Name = name, Parent = parent, FirstChild = -1, NextSibling = -1 };
        if (parent >= 0)
        {
            ref var above = ref At(parent);
            folder.NextSibling = above.FirstChild;
            above.FirstChild = id;
        }

        return id;
    }

    // ---- while it is being filled ----

    /// <summary>One folder's listing, gathered before anybody has to wait for it.</summary>
    internal sealed class Batch
    {
        internal readonly record struct Found(string? Name, long Size, long Length, long Touched, ulong Low, ulong High, Kind Kind, bool Online);

        internal List<Found> Files { get; } = [];
        internal List<(string Name, bool Online)> Folders { get; } = [];
        internal int Links { get; set; }
        internal int LongestName { get; set; }

        internal void Clear()
        {
            Files.Clear();
            Folders.Clear();
            Links = LongestName = 0;
        }
    }

    /// <summary>Takes in what was found in a folder, and says which folders in it are still to be read.</summary>
    internal void Take(int id, FolderState state, Batch batch, int pathLength, List<int> next)
    {
        lock (_gate)
        {
            long own = 0, length = 0, second = 0, online = 0, squeezed = 0;
            int files = 0, seconds = 0, onlineFiles = 0, squeezedFiles = 0;
            foreach (var file in batch.Files)
            {
                if (!_seen.Add(file.Low, file.High))
                {
                    seconds++;
                    second += file.Size;
                    continue;
                }

                own += file.Size;
                length += file.Length;
                files++;
                _kindSize[(int)file.Kind] += file.Size;
                _kindFiles[(int)file.Kind]++;
                if (file.Online)
                {
                    onlineFiles++;
                    online += Math.Max(0, file.Length - file.Size);
                }
                else if (file.Length > file.Size)
                {
                    squeezedFiles++;
                    squeezed += file.Length - file.Size;
                }

                if (file.Name is not null && file.Size > Floor) _big.Add(new BigFile(id, file.Name, file.Size, file.Touched, file.Kind, file.Online));
            }

            var onlineFolders = 0;
            foreach (var (name, isOnline) in batch.Folders)
            {
                var child = Add(name, id);
                if (isOnline)
                {
                    At(child).State = FolderState.OnlineOnly;
                    onlineFolders++;
                }
                else
                {
                    next.Add(child);
                }
            }

            ref var folder = ref At(id);
            folder.State = state;
            folder.Own = own;
            folder.OwnFiles = files;
            var refused = state == FolderState.Refused;
            for (var at = id; at >= 0; at = At(at).Parent)
            {
                At(at).Total += own;
                At(at).Files += files;
                At(at).HoldsRefused |= refused;
            }

            _tally = _tally with
            {
                Size = _tally.Size + own,
                Length = _tally.Length + length,
                Files = _tally.Files + files,
                Folders = _tally.Folders + batch.Folders.Count,
                Links = _tally.Links + batch.Links,
                Refused = _tally.Refused + (refused ? 1 : 0),
                SecondNames = _tally.SecondNames + seconds,
                SecondNamesSize = _tally.SecondNamesSize + second,
                OnlineFiles = _tally.OnlineFiles + onlineFiles,
                OnlineSize = _tally.OnlineSize + online,
                OnlineFolders = _tally.OnlineFolders + onlineFolders,
                Squeezed = _tally.Squeezed + squeezedFiles,
                SqueezedBy = _tally.SqueezedBy + squeezed,
                LongestPath = Math.Max(_tally.LongestPath, pathLength + 1 + batch.LongestName - Root.Length),
            };

            if (_big.Count > MostFiles) DropSmallest();
        }
    }

    private void DropSmallest()
    {
        var sizes = new long[_big.Count];
        for (var i = 0; i < sizes.Length; i++) sizes[i] = _big[i].Size;
        Array.Sort(sizes);
        Floor = sizes[sizes.Length / 2];

        // A new list, so that the old one's room goes as well.
        _big = _big.FindAll(f => f.Size > Floor);
    }

    // ---- looking ----

    internal Tally Tally
    {
        get
        {
            lock (_gate) return _tally with { ByKind = [.. _kindSize.Zip(_kindFiles)] };
        }
    }

    internal string PathOf(int id)
    {
        lock (_gate) return PathInside(id);
    }

    private string PathInside(int id)
    {
        if (id == 0) return Root;
        var names = new Stack<string>();
        for (var at = id; at > 0; at = At(at).Parent) names.Push(At(at).Name);
        var path = new StringBuilder(Root.TrimEnd('\\'));
        foreach (var name in names) path.Append('\\').Append(name);
        return path.ToString();
    }

    internal string PathOf(in BigFile file) => PathOf(file.Folder).TrimEnd('\\') + "\\" + file.Name;

    /// <summary>From the top down to this folder.</summary>
    internal IReadOnlyList<(int Id, string Name)> WayTo(int id)
    {
        lock (_gate)
        {
            var way = new List<(int, string)>();
            for (var at = id; at >= 0; at = At(at).Parent) way.Add((at, At(at).Name));
            way.Reverse();
            return way;
        }
    }

    internal Contents Look(int id)
    {
        lock (_gate)
        {
            var folders = Below(id);
            var files = _big.FindAll(f => f.Folder == id);
            files.Sort(static (a, b) => b.Size.CompareTo(a.Size));
            ref var folder = ref At(id);
            return new Contents(id, PathInside(id), folder.Total, folder.Files, folder.State, folders, files,
                folder.Own - files.Sum(static f => f.Size), folder.OwnFiles - files.Count);
        }
    }

    /// <summary>The folders directly in one, biggest first.</summary>
    internal IReadOnlyList<FolderLine> FoldersIn(int id)
    {
        lock (_gate) return Below(id);
    }

    private List<FolderLine> Below(int id)
    {
        var folders = new List<FolderLine>();
        for (var at = At(id).FirstChild; at >= 0; at = At(at).NextSibling) folders.Add(Line(at));
        folders.Sort(static (a, b) => b.Size.CompareTo(a.Size) is var bySize and not 0 ? bySize : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return folders;
    }

    private FolderLine Line(int id)
    {
        ref var folder = ref At(id);
        return new FolderLine(id, folder.Name, folder.Total, folder.Files, folder.State, folder.HoldsRefused);
    }

    /// <summary>The biggest files, of one kind or of all, and not touched since a time or whenever.</summary>
    internal IReadOnlyList<BigFile> Biggest(int most, Kind? kind = null, long? untouchedSince = null)
    {
        List<BigFile> found;
        lock (_gate) found = _big.FindAll(f => f.Size > 0 && (kind is null || f.Kind == kind) && (untouchedSince is null || f.Touched < untouchedSince));
        found.Sort(static (a, b) => b.Size.CompareTo(a.Size));
        return found.Count > most ? found.GetRange(0, most) : found;
    }

    /// <summary>
    /// The biggest folders that say something. By size alone the list would be one folder, the
    /// one in it, the one in that and so on, so a folder is passed over when three quarters of it
    /// is in a single folder inside, which is in the list instead.
    /// </summary>
    internal IReadOnlyList<FolderLine> BiggestFolders(int most)
    {
        lock (_gate)
        {
            var best = new PriorityQueue<int, long>();
            var pending = new Stack<int>();
            pending.Push(0);
            while (pending.TryPop(out var id))
            {
                long biggest = 0;
                for (var at = At(id).FirstChild; at >= 0; at = At(at).NextSibling)
                {
                    biggest = Math.Max(biggest, At(at).Total);

                    // Nothing below one that is too small can be big enough.
                    if (best.Count < most || !best.TryPeek(out _, out var least) || At(at).Total > least) pending.Push(at);
                }

                var total = At(id).Total;
                if (id == 0 || total == 0 || biggest > total * 3 / 4) continue;
                best.Enqueue(id, total);
                if (best.Count > most) best.Dequeue();
            }

            var found = new List<FolderLine>(best.Count);
            while (best.TryDequeue(out var id, out _)) found.Add(Line(id));
            found.Reverse();
            return found;
        }
    }

    // ---- after something was moved away ----

    internal void Remove(in BigFile file)
    {
        lock (_gate)
        {
            if (!_big.Remove(file)) return;
            At(file.Folder).Own -= file.Size;
            At(file.Folder).OwnFiles--;
            var kinds = new (long, int)[Kinds.Count];
            kinds[(int)file.Kind] = (file.Size, 1);
            Less(file.Folder, file.Size, 1, kinds);
        }
    }

    /// <param name="kinds">What was in it, by kind, as it was counted just before it went.</param>
    internal void Remove(int id, IReadOnlyList<(long Size, int Files)> kinds)
    {
        lock (_gate)
        {
            if (id <= 0) return;
            var parent = At(id).Parent;
            if (At(parent).FirstChild == id) At(parent).FirstChild = At(id).NextSibling;
            else
            {
                var before = At(parent).FirstChild;
                while (before >= 0 && At(before).NextSibling != id) before = At(before).NextSibling;
                if (before < 0) return;
                At(before).NextSibling = At(id).NextSibling;
            }

            _big = _big.FindAll(f => !IsBelow(f.Folder, id));
            Less(parent, At(id).Total, At(id).Files, kinds);
        }
    }

    private bool IsBelow(int id, int above)
    {
        for (var at = id; at >= 0; at = At(at).Parent)
            if (at == above) return true;
        return false;
    }

    private void Less(int from, long size, int files, IReadOnlyList<(long Size, int Files)> kinds)
    {
        for (var at = from; at >= 0; at = At(at).Parent)
        {
            At(at).Total -= size;
            At(at).Files -= files;
        }

        // Counted at another time than the total, so it may be a little more than there is.
        for (var i = 0; i < kinds.Count; i++)
        {
            _kindSize[i] = Math.Max(0, _kindSize[i] - kinds[i].Size);
            _kindFiles[i] = Math.Max(0, _kindFiles[i] - kinds[i].Files);
        }

        _tally = _tally with { Size = _tally.Size - size, Files = _tally.Files - files };
    }
}
