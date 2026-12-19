// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Text;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What happened when the vendor's uninstaller was run.</summary>
internal sealed record UninstallOutcome(
    bool Started,
    bool Finished,
    int ExitCode,
    string Route,
    string? Message)
{
    /// <summary>True when the uninstaller ran to completion and said it was happy.</summary>
    internal bool LooksSuccessful => Started && Finished && ExitCode is 0 or 1605 or 3010;
}

/// <summary>
/// Running the program's own uninstaller, and waiting for it.
///
/// This module does not remove applications. It asks the publisher's uninstaller
/// to remove the application, and then looks at what is left. The distinction is
/// the whole of the design: an uninstaller knows which of the files in its folder
/// are its, which registry keys it wrote, which shared component it installed that
/// three other programs are using, and what has to be unregistered before the
/// files go. Nothing outside it knows any of that, and a tool that deletes a
/// program's folder itself is not being thorough, it is guessing with somebody's
/// machine.
///
/// So: the vendor's uninstaller runs first, always, and nothing else happens until
/// it has exited. Only then is there any question of leftovers — and a leftover is
/// by definition something the uninstaller decided not to remove, which is a
/// reason to be careful rather than a reason to be bold.
///
/// The three routes, in the order they are tried:
///
///   1. A Store package, removed through the package manager.
///   2. The <c>UninstallString</c> from the registry, run exactly as it is written.
///   3. winget, which looks the package up and runs the publisher's uninstaller
///      with the publisher's own silent switches.
///
/// Nothing here elevates. An application installed for every user needs
/// administrator rights to remove and Islet does not take them; those rows say so
/// and hand over the command.
/// </summary>
internal static class UninstallRunner
{
    /// <summary>
    /// Runs the uninstaller and waits. Long: as long as the person takes over the
    /// vendor's own dialogs. Callers are on a background thread and the page says
    /// what it is waiting for.
    /// </summary>
    internal static UninstallOutcome Run(InstalledApp app, Action<string>? onLine, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (app.NeedsElevation)
        {
            return new UninstallOutcome(
                false, false, -1, "none",
                app.ElevationReason ?? "This needs administrator rights, which Islet does not ask for.");
        }

        if (app.AppxFullName is { Length: > 0 } package)
        {
            return RemovePackage(package, onLine);
        }

        var command = app.QuietUninstallCommand ?? app.UninstallCommand;
        if (command is { Length: > 0 })
        {
            var outcome = RunCommand(command, onLine, cancel);

            // A route that could not even start is worth falling through from:
            // winget may know a way to remove something whose registered
            // uninstaller has gone missing.
            if (outcome.Started || app.WingetId is not { Length: > 0 }) return outcome;

            Log.Write($"upkeep: {app.Name}'s own uninstaller would not start; trying winget");
        }

        if (app.WingetId is { Length: > 0 } id)
        {
            onLine?.Invoke($"winget uninstall --id {id} --exact");

            var run = WingetRunner.Uninstall(id, onLine, cancel);
            return new UninstallOutcome(true, run.ExitCode != -2, run.ExitCode, "winget", null);
        }

        return new UninstallOutcome(
            false, false, -1, "none",
            "Nothing on this machine records a way to remove it: no uninstaller, no package, and winget does not know it.");
    }

    private static UninstallOutcome RemovePackage(string fullName, Action<string>? onLine)
    {
        onLine?.Invoke($"Removing the Store package {fullName}\u2026");

        try
        {
            var manager = new Windows.Management.Deployment.PackageManager();
            var result = manager.RemovePackageAsync(fullName).AsTask().GetAwaiter().GetResult();

            if (result.IsRegistered)
            {
                return new UninstallOutcome(true, true, -1, "Store package",
                    $"Windows reported it is still registered. {result.ErrorText}");
            }

            return new UninstallOutcome(true, true, 0, "Store package", null);
        }
#pragma warning disable CA1031 // A failed uninstall must be reported, not thrown out of a background task.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.Write($"upkeep: removing the package {fullName} failed: {ex.Message}");
            return new UninstallOutcome(true, true, -1, "Store package", ex.Message);
        }
    }

    private static UninstallOutcome RunCommand(string command, Action<string>? onLine, CancellationToken cancel)
    {
        var (executable, arguments) = Split(command);

        if (executable is null)
        {
            return new UninstallOutcome(false, false, -1, "registered uninstaller",
                $"The registered uninstall command could not be read: {command}");
        }

        onLine?.Invoke($"Running the publisher's uninstaller: {command}");

        var info = new ProcessStartInfo
        {
            FileName = executable,
            // The arguments go across as one string on purpose. They were written
            // by the publisher's installer for a command line, not built here, and
            // re-quoting them word by word changes what the uninstaller is asked
            // to do. This is the one place where passing the string through is the
            // careful choice rather than the lazy one.
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = false,
        };

        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return new UninstallOutcome(false, false, -1, "registered uninstaller",
                    "Windows would not start the uninstaller.");
            }

            // Wait for it to exit, however long that is. An uninstaller showing a
            // dialog, or waiting behind a consent prompt of its own, takes as long
            // as the person takes; killing it halfway leaves a half-removed
            // program, which is the worst of every outcome.
            while (!process.WaitForExit(250))
            {
                if (!cancel.IsCancellationRequested) continue;

                Log.Write("upkeep: stopped waiting for an uninstaller; it is still going");
                return new UninstallOutcome(true, false, -2, "registered uninstaller",
                    "Islet stopped waiting. The uninstaller is still running; nothing was looked for.");
            }

            return new UninstallOutcome(true, true, process.ExitCode, "registered uninstaller", null);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // 740 is "requires elevation". It happens for an uninstaller whose
            // manifest asks for administrator rights even though the program was
            // installed for one user. Islet does not elevate; it says so.
            var message = ex.NativeErrorCode == 740
                ? "Windows says this uninstaller needs administrator rights. Islet does not ask for them \u2014 " +
                  "run the command yourself from a console started as administrator."
                : ex.Message;

            Log.Write($"upkeep: the uninstaller would not run: {ex.Message}");
            return new UninstallOutcome(false, false, -1, "registered uninstaller", message);
        }
        catch (InvalidOperationException ex)
        {
            Log.Write($"upkeep: the uninstaller would not run: {ex.Message}");
            return new UninstallOutcome(false, false, -1, "registered uninstaller", ex.Message);
        }
        catch (IOException ex)
        {
            Log.Write($"upkeep: the uninstaller would not run: {ex.Message}");
            return new UninstallOutcome(false, false, -1, "registered uninstaller", ex.Message);
        }
    }

    /// <summary>
    /// Splits a registered uninstall command into the program and its arguments.
    ///
    /// The format is whatever the installer felt like writing. Three shapes cover
    /// everything seen in practice: a quoted path with arguments after it, a
    /// <c>MsiExec.exe /X{GUID}</c>, and an unquoted path with spaces in it —
    /// which is ambiguous, and is resolved by looking for where the executable
    /// name ends rather than by splitting on the first space, because
    /// <c>C:\Program Files\Thing\unins000.exe /SILENT</c> would otherwise come out
    /// as a program called <c>C:\Program</c>.
    /// </summary>
    internal static (string? Executable, string Arguments) Split(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return (null, string.Empty);

        var trimmed = command.Trim();

        if (trimmed.StartsWith('"'))
        {
            var close = trimmed.IndexOf('"', 1);
            if (close <= 1) return (null, string.Empty);

            return (trimmed[1..close], trimmed[(close + 1)..].Trim());
        }

        // The whole thing, if that is a file. Catches a path with spaces and no
        // arguments, which is the shape that breaks every naive split.
        try
        {
            if (File.Exists(trimmed)) return (trimmed, string.Empty);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }

        var exe = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0)
        {
            var end = exe + 4;
            if (end == trimmed.Length || trimmed[end] == ' ')
            {
                return (trimmed[..end], trimmed[end..].Trim());
            }
        }

        var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? (trimmed, string.Empty) : (trimmed[..space], trimmed[(space + 1)..].Trim());
    }

    /// <summary>
    /// Whether the application is still registered, asked after the uninstaller
    /// has finished.
    ///
    /// The uninstaller's exit code is its opinion. This is the machine's: the list
    /// is read again and the application looked for. An uninstaller that exits
    /// zero and leaves its entry behind is common enough — several of them start a
    /// second process and exit immediately — and reporting "removed" on the
    /// strength of an exit code would be reporting the wrong thing.
    /// </summary>
    internal static bool StillInstalled(InstalledApp app, IReadOnlyList<InstalledApp> freshList)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(freshList);

        foreach (var other in freshList)
        {
            if (other.NormalisedName.Length == 0) continue;
            if (other.NormalisedName != app.NormalisedName) continue;

            if (app.NormalisedPublisher.Length > 0
                && other.NormalisedPublisher.Length > 0
                && other.NormalisedPublisher != app.NormalisedPublisher)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    /// <summary>The console line a person can run themselves when Islet will not.</summary>
    internal static string ManualCommandFor(InstalledApp app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (app.AppxFullName is { Length: > 0 } package)
        {
            return $"Remove-AppxPackage -Package \"{package}\"";
        }

        var command = app.QuietUninstallCommand ?? app.UninstallCommand;
        if (command is { Length: > 0 }) return command;

        return app.WingetId is { Length: > 0 } id
            ? $"winget uninstall --id {id} --exact"
            : "There is nothing recorded to run.";
    }

    /// <summary>The log line for one run, written whatever the outcome.</summary>
    internal static void Record(InstalledApp app, UninstallOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(outcome);

        var note = new StringBuilder("upkeep: uninstall of ")
            .Append(app.Name)
            .Append(" via ")
            .Append(outcome.Route)
            .Append(outcome.Started ? " started" : " did not start");

        if (outcome.Started) note.Append(outcome.Finished ? $", exited {outcome.ExitCode}" : ", still running");
        if (outcome.Message is { Length: > 0 }) note.Append(" \u2014 ").Append(outcome.Message);

        Log.Write(note.ToString());
    }
}
