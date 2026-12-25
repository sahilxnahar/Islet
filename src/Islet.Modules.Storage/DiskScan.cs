// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using Islet.Core;

namespace Islet.Modules.Storage;

internal enum ScanState { Running, Done, Stopped, Failed }

/// <summary>
/// Goes through a drive or a folder and adds up what each folder takes.
///
/// It reads listings and nothing else, which is why it is quick and why it cannot bring a file
/// down from OneDrive: a listing already has every size in it. A link is counted and left alone,
/// because what it points to is somewhere else and is counted there.
/// </summary>
internal sealed class DiskScan : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Stack<int> _waiting = [];
    private readonly Thread[] _workers;
    private readonly long _began = Stopwatch.GetTimestamp();
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _busy;
    private int _left;
    private TimeSpan? _took;

    private readonly string? _only;

    /// <param name="root">Where it really is: see <see cref="Disk.RealPath"/>.</param>
    /// <param name="only">One file in it and nothing else, to be counted by the same rules.</param>
    internal DiskScan(string root, int workers = 2, string? only = null)
    {
        _only = only;
        Tree = new DiskTree(root, Disk.IsNtfs(root));
        _waiting.Push(0);
        _left = workers;
        _workers = new Thread[workers];
        for (var i = 0; i < workers; i++)
        {
            _workers[i] = new Thread(Work, 256 * 1024)
            {
                Name = "Storage: scan", // Not translated: seen in a debugger
                IsBackground = true,

                // Somebody is likely to carry on working meanwhile.
                Priority = ThreadPriority.BelowNormal,
            };
        }

        foreach (var worker in _workers) worker.Start();
    }

    internal DiskTree Tree { get; }

    internal ScanState State { get; private set; } = ScanState.Running;

    internal Task Finished => _finished.Task;

    internal TimeSpan Took => _took ?? Stopwatch.GetElapsedTime(_began);

    /// <summary>The folder that was read last, to show that it is getting somewhere.</summary>
    internal int Now { get; private set; }

    /// <summary>What has been found stays.</summary>
    internal void Stop() => _stop.Cancel();

    public void Dispose()
    {
        _stop.Cancel();

        // The source itself is left to the workers, who may still be asking it.
        GC.SuppressFinalize(this);
    }

    private void Work()
    {
        try
        {
            // OneDrive's files are to look like what they are, on this thread.
            try { _ = NativeMethods.RtlSetThreadPlaceholderCompatibilityMode(2); }
            catch (EntryPointNotFoundException) { }

            var buffer = new byte[64 * 1024];
            var batch = new DiskTree.Batch();
            var next = new List<int>();
            while (Next() is { } id)
            {
                Read(id, buffer, batch, next);
                lock (_waiting)
                {
                    foreach (var one in next) _waiting.Push(one);
                    _busy--;
                    Monitor.PulseAll(_waiting);
                }
            }
        }
        catch (Exception ex)
        {
            // Not its message, which may have a path in it.
            Log.Write($"storage: the scan failed ({ex.GetType().Name})");
            State = ScanState.Failed;
            _stop.Cancel();
        }

        if (Interlocked.Decrement(ref _left) > 0) return;
        _took = Stopwatch.GetElapsedTime(_began);
        if (State == ScanState.Running) State = _stop.IsCancellationRequested ? ScanState.Stopped : ScanState.Done;
        _finished.TrySetResult();
    }

    private int? Next()
    {
        lock (_waiting)
        {
            while (true)
            {
                if (_stop.IsCancellationRequested) return null;
                if (_waiting.TryPop(out var id))
                {
                    _busy++;
                    return id;
                }

                // Whoever is still reading may find more.
                if (_busy == 0)
                {
                    Monitor.PulseAll(_waiting);
                    return null;
                }

                Monitor.Wait(_waiting, 200);
            }
        }
    }

    private void Read(int id, byte[] buffer, DiskTree.Batch batch, List<int> next)
    {
        batch.Clear();
        next.Clear();
        Now = id;
        var path = Tree.PathOf(id);
        var state = FolderState.Read;

        using (var folder = Disk.OpenFolder(path))
        {
            if (folder.IsInvalid)
            {
                // One that has gone since is not one we may not see.
                var error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
                if (error is not (NativeMethods.ErrorFileNotFound or NativeMethods.ErrorPathNotFound)) state = FolderState.Refused;
            }
            else
            {
                var floor = Tree.Floor;
                if (Disk.List(folder, buffer, (in Entry entry) => Sort(entry, path, floor, batch)) != 0) state = FolderState.Refused;
            }
        }

        if (_stop.IsCancellationRequested && state == FolderState.Refused) state = FolderState.Waiting;
        Tree.Take(id, state, batch, path.Length, next);
    }

    private void Sort(in Entry entry, string path, long floor, DiskTree.Batch batch)
    {
        if (_only is not null && (entry.IsFolder || !entry.Name.Equals(_only, StringComparison.OrdinalIgnoreCase))) return;
        batch.LongestName = Math.Max(batch.LongestName, entry.Name.Length);
        if (entry.IsLink)
        {
            batch.Links++;
            return;
        }

        if (entry.IsFolder)
        {
            batch.Folders.Add((entry.Name.ToString(), entry.IsOnlineOnly));
            return;
        }

        var taken = entry.Taken;
        string? name = null;
        if (taken == 0 && entry.Length > 0 && !entry.IsOnlineOnly)
        {
            name = entry.Name.ToString();
            taken = Disk.TakenBy(path.TrimEnd('\\') + "\\" + name) ?? 0;
        }

        // Without one when it is too small to be kept: a million names are a lot of memory to throw away.
        if (taken > floor) name ??= entry.Name.ToString();
        batch.Files.Add(new DiskTree.Batch.Found(name, taken, entry.Length, entry.Touched, entry.Low, entry.High, Kinds.Of(entry.Name), entry.IsOnlineOnly));
    }
}
