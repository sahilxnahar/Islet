// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep;

/// <summary>What a walk of a folder found, including what it could not see.</summary>
internal readonly record struct SizeResult(long Bytes, int Files, int Unreadable)
{
    internal static SizeResult Empty => new(0, 0, 0);

    internal SizeResult Plus(SizeResult other) =>
        new(Bytes + other.Bytes, Files + other.Files, Unreadable + other.Unreadable);
}

/// <summary>
/// A walk's findings, plus the two extra facts the leftover sweep has to have.
///
/// They are here rather than in a second walk because the walk is the expensive
/// part: asking "how big is this folder, when was anything in it last written, and
/// does it hold a program" costs one pass over the tree if the pass answers all
/// three, and three passes if it does not.
/// </summary>
/// <param name="NewestWrite">
/// The most recent write time anywhere in the tree, in UTC.
/// <see cref="DateTime.MinValue"/> when the walk found no file at all, which is
/// not the same as "very old" and is never shown as a date.
/// </param>
/// <param name="HoldsProgram">
/// True when the tree holds something that can be run or loaded. A folder with a
/// program in it is not somebody's leftover data; it is far more likely to be an
/// application that installs without telling Windows, and the sweep refuses to
/// call it a leftover on those grounds alone.
/// </param>
internal readonly record struct FolderFacts(
    long Bytes,
    int Files,
    int Unreadable,
    DateTime NewestWrite,
    bool HoldsProgram)
{
    internal static FolderFacts Empty => new(0, 0, 0, DateTime.MinValue, false);

    internal SizeResult Size => new(Bytes, Files, Unreadable);
}

/// <summary>
/// Measuring a folder, honestly.
///
/// <c>Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)</c> is the
/// obvious way to do this and it is wrong here: the first folder it cannot open
/// throws, and the enumeration is over. On a real machine that is not an edge case —
/// <c>C:\Windows\Temp</c> and <c>%ProgramData%\Microsoft\Windows\WER</c> both hold
/// folders this process has no business in, and both are on the list. A measurement
/// that gives up at the first one would report a fraction of the truth and say
/// nothing about it, which is exactly the kind of number this module exists not to
/// print.
///
/// So the walk is explicit, every folder is its own try, and what could not be read
/// is counted and shown rather than swallowed. A size here is always "at least this
/// much", and the page says so when <see cref="SizeResult.Unreadable"/> is not zero.
///
/// Reparse points are not followed. A junction inside a cache folder pointing back
/// up the tree would otherwise be walked for ever, and a junction pointing at
/// somebody's documents would have those documents counted as reclaimable, which is
/// a lie that leads directly to deleting them.
/// </summary>
internal static class FolderSize
{
    /// <summary>
    /// Measures a folder's contents. Returns <see cref="SizeResult.Empty"/> for a
    /// path that is not there, which is the same answer the caller wants: nothing
    /// to reclaim.
    /// </summary>
    internal static SizeResult Measure(string path, CancellationToken cancel = default) =>
        Inspect(path, cancel).Size;

    /// <summary>
    /// The same walk, reporting everything it saw rather than only the total.
    ///
    /// <see cref="Measure"/> is this with the extra answers thrown away. There is
    /// one walk in this file and there is meant to go on being one: the care in it —
    /// the per-folder try, the counted refusals, the reparse points it will not
    /// follow — is the part that took work to get right, and a second copy of it
    /// would be a second copy to get wrong.
    /// </summary>
    internal static FolderFacts Inspect(string path, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(path)) return FolderFacts.Empty;

        long bytes = 0;
        var files = 0;
        var unreadable = 0;
        var newest = DateTime.MinValue;
        var holdsProgram = false;

        var pending = new Stack<string>();
        pending.Push(path);

        // Seen, so a junction that was somehow followed cannot become a loop. The
        // walk already refuses reparse points; this is the second lock on that door.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (pending.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();

            var folder = pending.Pop();
            if (!seen.Add(folder)) continue;

            IEnumerable<FileSystemInfo> entries;
            try
            {
                var info = new DirectoryInfo(folder);
                if (!info.Exists) continue;

                entries = info.EnumerateFileSystemInfos();
            }
            catch (UnauthorizedAccessException) { unreadable++; continue; }
            catch (IOException) { unreadable++; continue; }
            catch (System.Security.SecurityException) { unreadable++; continue; }

            // The enumerator itself throws part-way through on a folder whose
            // permissions change under us, so the loop is driven by hand rather than
            // with foreach over something that can fail between iterations.
            using var walker = entries.GetEnumerator();
            while (true)
            {
                FileSystemInfo entry;
                try
                {
                    if (!walker.MoveNext()) break;
                    entry = walker.Current;
                }
                catch (UnauthorizedAccessException) { unreadable++; break; }
                catch (IOException) { unreadable++; break; }

                try
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                    if (entry is DirectoryInfo directory)
                    {
                        pending.Push(directory.FullName);
                    }
                    else if (entry is FileInfo file)
                    {
                        bytes += file.Length;
                        files++;

                        var written = file.LastWriteTimeUtc;
                        if (written > newest) newest = written;

                        if (!holdsProgram && IsProgram(file.Name)) holdsProgram = true;
                    }
                }
                catch (UnauthorizedAccessException) { unreadable++; }
                catch (IOException) { unreadable++; }
            }
        }

        return new FolderFacts(bytes, files, unreadable, newest, holdsProgram);
    }

    /// <summary>
    /// Whether a file name is something Windows can run or load.
    ///
    /// A fixed list of extensions, compared whole. Not a guess about content: a
    /// <c>.exe</c> that is really a text file still counts, and a program with no
    /// extension still does not. The sweep that uses this treats a yes as a reason
    /// to leave a folder alone, so being wrong in this direction costs nothing but
    /// a folder that stays on the disk.
    /// </summary>
    internal static bool IsProgram(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;

        var extension = Path.GetExtension(name);
        if (extension.Length == 0) return false;

        foreach (var known in new[] { ".exe", ".dll", ".sys", ".msi", ".com", ".scr", ".ocx", ".cpl" })
        {
            if (extension.Equals(known, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// Bytes as a person reads them. Kept here rather than in a view so the checks
    /// can see it, and because every number this module prints goes through it.
    /// </summary>
    internal static string Describe(long bytes)
    {
        if (bytes < 0) return "—";
        if (bytes == 0) return "nothing";
        if (bytes < 1024) return bytes == 1 ? "1 byte" : $"{bytes} bytes";

        string[] units = ["KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = -1;

        do
        {
            value /= 1024;
            unit++;
        }
        while (value >= 1024 && unit < units.Length - 1);

        // One decimal below ten, none above: "1.4 GB" reads, "1.4 KB" reads, and
        // "847.3 MB" is three digits of precision nobody asked for.
        return value < 10
            ? string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{value:0.0} {units[unit]}")
            : string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{value:0} {units[unit]}");
    }
}
