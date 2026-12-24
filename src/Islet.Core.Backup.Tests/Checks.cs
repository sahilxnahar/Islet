// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;

namespace Islet.Core.Backup.Tests;

/// <summary>Runs every check and exits non-zero if one failed.</summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        ClassificationChecks.Run();
        BackupChecks.Run();
        RestoreChecks.Run();
        DiagnosticsChecks.Run();

        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? $"All {_passed} checks passed."
            : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    internal static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
    }

    internal static void Check(string name, bool condition, string? detail = null)
    {
        if (condition) { _passed++; return; }

        _failed++;
        Console.WriteLine($"  FAIL  {name}{(string.IsNullOrEmpty(detail) ? "" : "  -> " + detail)}");
    }

    internal static void Eq(string name, string? expected, string? actual) =>
        Check(name, string.Equals(expected, actual, StringComparison.Ordinal), $"expected [{expected}] got [{actual}]");

    /// <summary>A folder of its own for one check, gone afterwards.</summary>
    internal static void InFolder(Action<string> check)
    {
        var folder = Path.Combine(Path.GetTempPath(), "islet-checks", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            check(folder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
