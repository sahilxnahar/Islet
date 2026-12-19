// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;

namespace Islet.Core;

/// <summary>
/// Launches the one part of Islet that needs administrator, and reads back what it
/// found.
///
/// It is a separate executable rather than a code path inside Islet so that the
/// main app can stay asInvoker for ever. Elevation is per-process on Windows: an
/// app cannot raise its own privileges after it starts, and would not want to —
/// once Islet itself were marked requireAdministrator, every user would meet a UAC
/// prompt at every login for a clock.
/// </summary>
public static class FanProbe
{
    public static string ReportPath => Path.Combine(Log.Directory, "fan-probe.txt");

    public static bool HasReport => File.Exists(ReportPath);

    public static string? ReadReport()
    {
        try
        {
            return File.Exists(ReportPath) ? File.ReadAllText(ReportPath) : null;
        }
        catch (IOException ex)
        {
            Log.Write($"Could not read the fan probe report: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Finds Islet.FanProbe.exe. Beside Islet.exe in a release; in its own build
    /// folder when running from source.
    /// </summary>
    public static string? Locate()
    {
        var here = Path.GetDirectoryName(Environment.ProcessPath);
        if (string.IsNullOrEmpty(here)) return null;

        var beside = Path.Combine(here, "Islet.Sensors.exe");
        if (File.Exists(beside)) return beside;

        // Running from source: ...\src\Islet.App\bin\<cfg>\<tfm>\ → the probe's
        // matching folder. Only useful during development, harmless in a release.
        try
        {
            var tfm = new DirectoryInfo(here).Name;
            var config = new DirectoryInfo(here).Parent?.Name;
            var src = new DirectoryInfo(here).Parent?.Parent?.Parent?.Parent;
            if (config is null || src is null) return null;

            var dev = Path.Combine(src.FullName, "Islet.FanProbe", "bin", config, tfm, "Islet.Sensors.exe");
            return File.Exists(dev) ? dev : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts the probe. Windows shows the UAC prompt because of the probe's own
    /// manifest; if the user says no, Start throws and we report that plainly
    /// rather than nagging.
    /// </summary>
    public static (bool Started, string? Error) Run()
    {
        var exe = Locate();
        if (exe is null)
            return (false, "Islet.Sensors.exe is not next to Islet.exe.");

        try
        {
            var process = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            if (process is null) return (false, "Windows did not start the probe.");

            Log.Write("Fan probe started");
            return (true, null);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED: the user declined the prompt. Their call, not an error.
            Log.Write("Fan probe: elevation declined");
            return (false, "You declined the administrator prompt, so nothing was read.");
        }
        catch (Exception ex)
        {
            Log.Write($"Fan probe failed to start: {ex.Message}");
            return (false, ex.Message);
        }
    }
}
