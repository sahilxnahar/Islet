// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using Islet.Core;

namespace Islet.Modules.Capture.Recording;

/// <summary>What a recording is called while it is made and afterwards.</summary>
internal static class RecordingFile
{
    /// <summary>
    /// After the usual ending, so that nothing takes it for a finished film, and so that a
    /// file with this ending can only be one that Islet began.
    /// </summary>
    internal const string Unfinished = ".unfinished";

    /// <summary>The ordinary film while it is being made from the other, which is still whole.</summary>
    internal const string Copying = ".copying";

    /// <summary>A new name. Nothing is ever replaced.</summary>
    internal static string NewPath(string folder, DateTime when) =>
        Free(Path.Combine(folder, when.ToString("'Recording' yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + ".mp4"));

    /// <summary>The path itself, or with a number after it if that one is taken.</summary>
    internal static string Free(string path)
    {
        var (folder, name, ending) = (Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
        for (var copy = 1; ; copy++)
        {
            var candidate = copy == 1 ? path : Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{name} ({copy}){ending}"));
            if (!File.Exists(candidate) && !File.Exists(candidate + Unfinished)) return candidate;
        }
    }

    /// <summary>
    /// Makes an ordinary film of what was written and gives it its name. When that cannot be
    /// done, or there is no time or room for it, what was written gets the name as it is: it
    /// plays, though Windows may say the wrong length. Returns where it is.
    /// </summary>
    /// <param name="hurry">Asked again and again while it is copied.</param>
    /// <param name="pictures">How many are in it, if that is known.</param>
    internal static string Finish(string unfinished, string path, Func<bool> hurry, long pictures = 0)
    {
        var free = File.Exists(path) ? Free(path) : path;
        var copy = path + Copying;

        try
        {
            Settle(unfinished);
            var room = SpaceLeft(Path.GetDirectoryName(path)!) - new FileInfo(unfinished).Length;
            if (!hurry() && room is null or > Recorder.LeastSpace && FilmCopy.Rewrite(unfinished, copy, hurry, pictures))
            {
                Insist(() => File.Move(copy, free));
                Insist(() => File.Delete(unfinished));
                return free;
            }

            Insist(() => File.Move(unfinished, free));
            return free;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"capture: a recording kept its unfinished name ({ex.GetType().Name})");
            return File.Exists(free) ? free : unfinished;
        }
    }

    /// <summary>
    /// Waits until nobody has it open, for a second at most. Windows says that it has finished
    /// writing a moment before it has, and what looks for viruses opens a file as soon as it can.
    /// </summary>
    internal static void Settle(string path)
    {
        for (var tries = 0; !IsFree(path) && tries < 100; tries++) Thread.Sleep(10);
    }

    /// <summary>For up to two seconds, for as long as somebody else has the file open.</summary>
    private static void Insist(Action action)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException) && tries < 100)
            {
                Thread.Sleep(20);
            }
        }
    }

    internal static void Discard(string path)
    {
        try
        {
            if (File.Exists(path)) Insist(() => File.Delete(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"capture: a part-written file was left behind ({ex.GetType().Name})");
        }
    }

    /// <summary>
    /// Gives names to what was left when Islet or the computer stopped in the middle. All of
    /// it but the last second or so can be played. Returns the new paths.
    /// </summary>
    internal static IReadOnlyList<string> Rescue(string folder)
    {
        var rescued = new List<string>();
        if (folder.Length == 0) return rescued;

        try
        {
            if (!Directory.Exists(folder)) return rescued;

            // Only half of something that is there whole.
            foreach (var half in Directory.EnumerateFiles(folder, "Recording *.mp4" + Copying).ToList())
            {
                if (IsFree(half)) Discard(half);
            }

            foreach (var left in Directory.EnumerateFiles(folder, "Recording *.mp4" + Unfinished).ToList())
            {
                // One that is being written now, by another copy of Islet, cannot be opened.
                if (!IsFree(left)) continue;

                // Less than one picture. There was no time for any.
                if (new FileInfo(left).Length < 4096)
                {
                    Discard(left);
                    continue;
                }


                var name = Path.GetFileNameWithoutExtension(left[..^Unfinished.Length]) + " (interrupted).mp4";
                var path = Finish(left, Path.Combine(folder, name), static () => false);
                if (!path.EndsWith(Unfinished, StringComparison.Ordinal)) rescued.Add(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"capture: unfinished recordings were not looked for ({ex.GetType().Name})");
        }

        return rescued;
    }

    private static bool IsFree(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Null when Windows will not say, as with some network folders.</summary>
    internal static long? SpaceLeft(string folder) =>
        NativeMethods.GetDiskFreeSpace(folder, out var free, out _, out _) ? (long)Math.Min(free, long.MaxValue) : null;
}
