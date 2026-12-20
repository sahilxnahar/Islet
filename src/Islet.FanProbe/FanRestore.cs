// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.FanProbe;

/// <summary>
/// The note left on the table saying "the fans are not where the BIOS left them".
/// </summary>
/// <param name="HeldSince">When control was taken, for the log and for a person reading the file.</param>
/// <param name="Level">The level being held, so the log can say what it was putting right.</param>
/// <param name="MaxFan">Whether the firmware's max-fan flag was turned on.</param>
public sealed record FanRestorePoint(string HeldSince, int Level, bool MaxFan);

/// <summary>
/// The learned automatic curve, one byte per temperature bucket — plus the span
/// the observations were made over, without which there is no way to tell a real
/// curve from a flat reading that was never a curve at all.
/// </summary>
public sealed record FanFloorSnapshot(
    byte[] Buckets, double Coldest, double Hottest, byte Lowest, byte Highest);

[JsonSerializable(typeof(FanRestorePoint))]
[JsonSerializable(typeof(FanFloorSnapshot))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class FanRestoreJson : JsonSerializerContext;

/// <summary>
/// Requirement three: put the fans back even when nothing gets the chance to.
///
/// Reverting on a clean exit is easy and this does it elsewhere. This file is for
/// the other ending — Task Manager's End task, a bugcheck, the battery coming out.
/// None of those run any code of ours, so the only thing that can speak for the
/// last session is a file that was already on disk before it died.
///
/// So the moment control is taken, a restore point is written. The moment control
/// is handed back, it is deleted. The file existing at startup therefore *means*
/// the last run ended while it was holding the fans, and the first thing the next
/// run does is hand them back to the firmware before anything else happens.
///
/// Written through a local copy of Islet.Core's atomic write rather than a
/// reference to it. The precedent is PipeNaming in this same folder: this process
/// runs as administrator, and its dependency list is kept short enough to read in
/// one go on purpose. A half-written restore point is the one thing worse than
/// none, so the temp-write-flush-rename dance is copied in full, not trimmed.
/// </summary>
internal static class FanRestore
{
    /// <summary>
    /// Set by the checks so they can exercise crash recovery in a throwaway folder
    /// instead of in the real %APPDATA%\Islet. Nothing in the shipping program
    /// writes to it; it is internal and this assembly's only friend is the test
    /// runner.
    /// </summary>
    internal static string? DirectoryOverride { get; set; }

    /// <summary>
    /// Beside Islet's own logs, which is where a person already looks and where
    /// Islet.Core's game mode keeps the same kind of file.
    /// </summary>
    private static string Directory => DirectoryOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet");

    internal static string RestoreFile => Path.Combine(Directory, "fan-restore.json");

    internal static string FloorFile => Path.Combine(Directory, "fan-floor.json");

    internal static bool WasHolding => File.Exists(RestoreFile);

    internal static void Write(byte level, bool maxFan)
    {
        try
        {
            var point = new FanRestorePoint(
                HeldSince: DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                Level: level,
                MaxFan: maxFan);

            WriteAtomic(RestoreFile, JsonSerializer.Serialize(point, FanRestoreJson.Default.FanRestorePoint));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            FanLog.Write($"Could not record the fan restore point: {ex.Message}");
        }
    }

    /// <summary>Reads the note from a run that did not get to clear it.</summary>
    internal static FanRestorePoint? Read()
    {
        try
        {
            return File.Exists(RestoreFile)
                ? JsonSerializer.Deserialize(File.ReadAllText(RestoreFile), FanRestoreJson.Default.FanRestorePoint)
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A corrupt restore point still means "it was holding", which is the
            // part that matters; the caller only needs to know the file was there.
            return new FanRestorePoint("unknown", 0, false);
        }
    }

    internal static void Clear()
    {
        try
        {
            if (File.Exists(RestoreFile)) File.Delete(RestoreFile);
        }
        catch (IOException) { /* it will be overwritten next time control is taken */ }
        catch (UnauthorizedAccessException) { }
    }

    internal static void SaveFloor(FanFloorSnapshot snapshot)
    {
        try
        {
            WriteAtomic(FloorFile,
                JsonSerializer.Serialize(snapshot, FanRestoreJson.Default.FanFloorSnapshot));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            FanLog.Write($"Could not save the learned fan floor: {ex.Message}");
        }
    }

    internal static FanFloorSnapshot? LoadFloor()
    {
        try
        {
            if (!File.Exists(FloorFile)) return null;

            return JsonSerializer
                .Deserialize(File.ReadAllText(FloorFile), FanRestoreJson.Default.FanFloorSnapshot);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A lost floor table is a quieter machine for a few minutes, not a risk:
            // FloorTable falls back to its seed curve.
            return null;
        }
    }

    /// <summary>
    /// Write somewhere else, flush to the device, then swap. The flush is the part
    /// that is easy to leave out and is the whole reason this survives a power cut:
    /// without it the rename can reach the disk before the bytes do.
    /// </summary>
    private static void WriteAtomic(string path, string contents)
    {
        System.IO.Directory.CreateDirectory(Directory);

        var temporary = path + ".tmp";

        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
        {
            writer.Write(contents);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        if (!File.Exists(path))
        {
            File.Move(temporary, path);
            return;
        }

        try
        {
            File.Replace(temporary, path, path + ".bak", ignoreMetadataErrors: true);
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            File.Delete(path);
            File.Move(temporary, path);
        }
    }
}

/// <summary>
/// A log of its own, in the same folder as Islet's.
///
/// Islet.Core.Log is not reachable from here — this process does not reference it
/// — and the events worth recording are exactly the ones nobody is watching when
/// they happen: an override firing at 2 a.m., a lease expiring because Islet hung,
/// a restore point found at startup.
/// </summary>
internal static class FanLog
{
    private static readonly Lock Gate = new();

    private static string File => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet", "fan-control.log");

    internal static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(File)!);

                var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                System.IO.File.AppendAllText(File, $"{stamp}  {message}{Environment.NewLine}");

                // Never let a background process grow a log without limit.
                var info = new FileInfo(File);
                if (info.Length > 256 * 1024)
                {
                    var keep = System.IO.File.ReadAllLines(File);
                    System.IO.File.WriteAllLines(File, keep.Skip(keep.Length / 2));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // There is nowhere else to report this to, and failing to log must never
            // be the reason the fans misbehave.
        }
    }
}
