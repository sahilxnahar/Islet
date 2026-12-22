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

    /// <summary>
    /// What the shortcut passes, and what makes signing in different from
    /// double-clicking the program.
    ///
    /// Islet started with no arguments opens its window, because a program that
    /// puts a tray icon up and shows nothing looks like one that failed to start.
    /// Signing in is not that: the user did not ask for Islet just now, they asked
    /// for it once, weeks ago, and what they want at the login screen is their
    /// desktop. A shortcut without this flag threw the window at the user every
    /// morning and left its built pages behind for the rest of the session: 58 MB of
    /// private bytes, 98 MB of working set, measured by walking all 26 pages.
    /// </summary>
    private const string BackgroundArgument = "--background";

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


    /// <summary>
    /// True when the shortcut is ours but was written before it carried
    /// <see cref="BackgroundArgument"/> — every copy installed up to version 0.1.0.
    ///
    /// Deliberately narrower than <see cref="IsStale"/>: it answers false unless the
    /// shortcut already points at THIS program. A shortcut aimed at another copy of
    /// Islet is that copy's business, and repointing it here is the silent theft
    /// IsStale's comment is about — running the portable zip once would otherwise
    /// take over what starts at login.
    /// </summary>
    public static bool NeedsBackgroundFlag()
    {
        if (!IsEnabled) return false;

        try
        {
            var target = ReadShortcutTarget(LinkPath);
            if (!string.Equals(target, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var arguments = ReadShortcutArguments(LinkPath);
            return arguments.IndexOf(BackgroundArgument, StringComparison.OrdinalIgnoreCase) < 0;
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
            link.Arguments = BackgroundArgument;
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


    private static string ReadShortcutArguments(string linkPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return "";

        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(linkPath);
            return (string)link.Arguments;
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
