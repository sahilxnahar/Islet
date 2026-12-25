// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Storage;

/// <summary>What would go, looked at just now and not when the drive was scanned.</summary>
/// <param name="Refusal">Why it may not, or null.</param>
/// <param name="Length">How long the files are, which is what the bin counts by.</param>
/// <param name="KeptOnline">OneDrive would take it from the other devices as well.</param>
internal sealed record Examined(string Path, bool IsFolder, string? Refusal, long Size, long Length, int Files,
    IReadOnlyList<(long Size, int Files)> ByKind, bool KeptOnline);

/// <summary>
/// The steps between the button and the Recycle Bin.
///
/// Everything is asked twice: once to say what would happen, and once more after the person has
/// agreed, because minutes may lie between. Nothing here has a way to delete.
/// </summary>
internal sealed class Remover(Func<Places> places, IRecycler recycler)
{
    private readonly Lazy<Places> _places = new(places);

    /// <summary>Goes through a whole folder, so not on the UI thread.</summary>
    internal Examined Examine(string path, CancellationToken stop = default)
    {
        var folder = Disk.IsFolder(path);
        if (_places.Value.Refusal(path) is { } closed) return Refused(closed);

        Tally tally;
        using (var scan = new DiskScan(folder ? path : System.IO.Path.GetDirectoryName(path)!, workers: 1, only: folder ? null : System.IO.Path.GetFileName(path)))
        {
            // The scan ends soon after it is told to.
            using (stop.Register(scan.Stop)) scan.Finished.Wait(CancellationToken.None);
            stop.ThrowIfCancellationRequested();
            if (scan.State != ScanState.Done) return Refused(Tr("It could not be looked through."));
            tally = scan.Tree.Tally;
        }

        // Moving a folder moves what nobody could look at as well, and then nobody knew what went.
        if (tally.Refused > 0) return Refused(Tr("Windows does not let Islet look at all of it, so nobody could say what would go."));
        if (!folder && tally.Files == 0) return Refused(Tr("It is no longer there."));
        if (tally.OnlineFiles > 0 || tally.OnlineFolders > 0)
            return Refused(Tr("Some of it is kept only online. Deleting it here would delete it there, and give no room back."));

        return new Examined(path, folder, recycler.Refusal(path, tally.Length, folder ? tally.LongestPath : 0), tally.Size, tally.Length, tally.Files, tally.ByKind, Places.IsKeptOnline(path));

        Examined Refused(string why) => new(path, folder, why, 0, 0, 0, [], false);
    }

    /// <summary>Null when it is in the bin. Otherwise why it is still where it was.</summary>
    internal string? Send(Examined agreed)
    {
        var now = Examine(agreed.Path);
        if (now.Refusal is { } why) return why;

        // Something is writing there. What was agreed to is not what would go.
        if (now.IsFolder != agreed.IsFolder || now.Length > agreed.Length + Math.Max(agreed.Length / 10, 10 << 20))
            return Tr("It has grown since you looked. Nothing was moved. Look at it again.");

        _ = recycler.Send(agreed.Path);
        return Disk.AttributesOf(agreed.Path) is null ? null
            : Tr("Windows did not move it. A program may have something in it open. It is still where it was.");
    }
}
