// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;

namespace Islet.Core;

/// <summary>
/// Start-at-login, as a shortcut in the user's own Startup folder.
///
/// Not HKCU\...\Run, on purpose. A .lnk is a file the user can see, move and delete
/// in Explorer without a registry editor; several tools audit the Run key and report
/// entries there as suspicious; and nothing here needs a registry write to work.
///
/// The shortcut's presence is the truth, not a flag in settings.json: the two cannot
/// drift apart if nothing but the file is ever consulted.
/// </summary>
public static class StartupShortcut
{
    private static string Folder =>
        Environment.GetFolderPath(Environment.SpecialFolder.Startup);

    private static string LinkPath => Path.Combine(Folder, "Islet.lnk");

    public static bool IsEnabled => File.Exists(LinkPath);

    public static bool Enable()
    {
        try
        {
            var target = Environment.ProcessPath;
            if (string.IsNullOrEmpty(target))
            {
                Log.Write("Cannot create the startup shortcut: no process path");
                return false;
            }

            System.IO.Directory.CreateDirectory(Folder);
            CreateShortcut(LinkPath, target, Path.GetDirectoryName(target) ?? "");
            Log.Write("Start at login enabled");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"Could not enable start at login: {ex.Message}");
            return false;
        }
    }

    public static bool Disable()
    {
        try
        {
            if (File.Exists(LinkPath)) File.Delete(LinkPath);
            Log.Write("Start at login disabled");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"Could not disable start at login: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// A .lnk stores an absolute path, so a shortcut made before the folder moved
    /// points at nothing. Checked at startup rather than left to puzzle the user.
    /// </summary>
    public static bool IsStale()
    {
        if (!IsEnabled) return false;

        try
        {
            var target = ReadShortcutTarget(LinkPath);
            if (string.IsNullOrEmpty(target)) return false;

            // Stale means broken, not "not me". Repointing whenever the target is
            // merely a different copy means any second copy that is ever run takes
            // the shortcut: run the portable zip out of Downloads once and the
            // installed Islet stops being the one that starts at login, silently,
            // until the Downloads folder is cleared and it stops starting at all.
            //
            // It cost this project a week of booting an unoptimised build out of
            // bin\Release without noticing.
            if (string.Equals(target, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return !File.Exists(target);
        }
        catch
        {
            return false;
        }
    }

    // ------------------------------------------------------------------
    // WScript.Shell through late binding. The alternative is the IShellLink COM
    // interface, which is about 80 lines of interop for the same two operations.

    private static void CreateShortcut(string linkPath, string target, string workingDirectory)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
                        ?? throw new InvalidOperationException("WScript.Shell is unavailable.");

        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(linkPath);
            link.TargetPath = target;
            link.WorkingDirectory = workingDirectory;
            link.Description = "Islet";
            link.Save();
        }
        finally
        {
            ReleaseCom(shell);
        }
    }

    private static string ReadShortcutTarget(string linkPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return "";

        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(linkPath);
            return (string)link.TargetPath;
        }
        finally
        {
            ReleaseCom(shell);
        }
    }

    private static void ReleaseCom(object instance)
    {
        try
        {
            if (System.Runtime.InteropServices.Marshal.IsComObject(instance))
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(instance);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }
}
