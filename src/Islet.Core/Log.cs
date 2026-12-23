// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;

namespace Islet.Core;

/// <summary>
/// A plain text log in %APPDATA%\Islet.
///
/// Users paste this into bug reports, so nothing private goes in it: no window
/// titles, no clipboard contents, no typed text. Module ids, states and exceptions
/// only. It is capped so it cannot quietly eat a disk.
/// </summary>
public static class Log
{
    private const long MaxBytes = 512 * 1024;
    private static readonly Lock Gate = new();

    /// <summary>
    /// %APPDATA%\Islet — the settings, the replacement list, the clipboard history
    /// and this log.
    ///
    /// <para>
    /// The one exception is the test seam described in <see cref="Updater.Feed"/>.
    /// When an update is being driven end to end against a local release, the copy of
    /// Islet under test must not read or write the real one: it would start the user's
    /// modules, install their keyboard hooks and claim their hot keys, on a machine
    /// where the real Islet may also be running. Setting <c>APPDATA</c> for the child
    /// process does not do it — <see cref="Environment.GetFolderPath"/> asks Windows
    /// for the known folder and ignores the variable — so there is a variable of our
    /// own. It is honoured only when <c>ISLET_UPDATE_FEED</c> is also set, so there is
    /// exactly one switch to be wrong about rather than two.
    /// </para>
    ///
    /// <para>
    /// The checks have a second way, <see cref="DirectoryKey"/>, set from inside
    /// their own process by <c>src\Shared\ThrowawayDataFolder.cs</c>. Without it
    /// every run of the checks wrote into the log and settings of whoever ran them.
    /// Nothing outside the process can set it.
    /// </para>
    /// </summary>
    public static string Directory { get; } = ResolveDirectory();

    internal const string DirectoryKey = "Islet.DataDirectory";

    private static string ResolveDirectory() => Resolve(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet"),
        Environment.GetEnvironmentVariable("ISLET_UPDATE_FEED"),
        Environment.GetEnvironmentVariable("ISLET_TEST_DATA"),
        AppContext.GetData(DirectoryKey) as string);

    /// <summary>The rule on its own, so it can be checked without moving any data.</summary>
    internal static string Resolve(string real, string? updateFeed, string? testData, string? inProcess)
    {
        if (!string.IsNullOrWhiteSpace(updateFeed) && IsFolder(testData)) return testData!;

        return IsFolder(inProcess) ? inProcess! : real;

        static bool IsFolder(string? path) =>
            !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);
    }

    public static string FilePath => System.IO.Path.Combine(Directory, "log.txt");

    private static readonly long Started = Stopwatch.GetTimestamp();

    /// <summary>
    /// A startup phase, with the milliseconds since this class was first touched.
    ///
    /// Startup is the one thing in this app that cannot be measured after the fact:
    /// by the time anyone notices it was slow, the run is over. The marks are cheap
    /// — a timestamp and a line — and they are the difference between "it feels
    /// slow" and knowing that 2.6 of the 5.8 seconds went into one module.
    /// </summary>
    public static void Phase(string what) =>
        Write($"[{Stopwatch.GetElapsedTime(Started).TotalMilliseconds,6:n0} ms] {what}");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);

                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                {
                    // Keep the tail: the interesting part of a log is always the end.
                    var kept = File.ReadLines(FilePath).TakeLast(500).ToArray();
                    File.WriteAllLines(FilePath, kept);
                }

                var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                File.AppendAllText(FilePath, $"{stamp}  {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // A logger that throws is worse than no logger.
        }
    }
}
