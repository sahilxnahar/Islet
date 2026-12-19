// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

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

    public static string Directory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet");

    public static string FilePath => System.IO.Path.Combine(Directory, "log.txt");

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
