// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Text;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>One row of <c>schtasks /query /v /fo csv</c>, reduced to the two fields that matter.</summary>
internal sealed record ScheduledTaskRow(string Name, string Command);

/// <summary>
/// Scheduled tasks an uninstaller forgot.
///
/// The updater task is the classic one: a program installs a task that runs every
/// day to check for a new version, the uninstaller removes the program and leaves
/// the task, and from then on Windows runs something that is not there and writes
/// a failure into the task history for ever.
///
/// Tasks are read with <c>schtasks.exe</c> rather than the Task Scheduler COM API:
/// it is on every Windows, it needs no reference, and reading does not need
/// administrator rights. What it gives back is a CSV whose column names are
/// translated, so the header is read when it is there and the documented column
/// order is used when it is not.
///
/// A task is not a file and has no Recycle Bin. So, exactly as with the registry,
/// its definition is written out as XML before it is removed, and a task whose XML
/// could not be written is not removed.
/// </summary>
internal static class ScheduledTaskLeftovers
{
    /// <summary>
    /// Tasks that look like this application's. The strong case is a task whose
    /// command runs something inside the folder the program was installed in; a
    /// name match alone counts only when the program it runs is gone.
    /// </summary>
    internal static List<Leftover> Find(InstalledApp app, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        var found = new List<Leftover>();

        var install = app.InstallLocation is { Length: > 0 }
            ? Allowlist.Resolve(app.InstallLocation)
            : null;

        var byName = AppName.CanMatchByName(app.Name);

        // With no recorded install folder and no name worth matching there is
        // nothing to compare against, and running schtasks would be a waste.
        if (install is null && !byName) return found;

        foreach (var task in Query(cancel))
        {
            cancel.ThrowIfCancellationRequested();

            var pointsAtTheApp = install is not null
                                 && RegistryLeftovers.CommandPointsInto(task.Command, install);

            var leaf = task.Name.Split('\\')[^1];
            var nameMatches = byName && AppName.SameName(leaf, app.Name);

            if (!pointsAtTheApp && !nameMatches) continue;

            var exe = RegistryLeftovers.ExecutableOf(task.Command);
            if (exe is not null && File.Exists(exe))
            {
                Log.Write($"upkeep: scheduled task \u201c{task.Name}\u201d still runs {exe}; left alone");
                continue;
            }

            string? refused = null;
            if (task.Name.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase))
            {
                refused = "It is one of Windows' own tasks. Islet will not touch those whatever its name matches.";
            }

            found.Add(new Leftover
            {
                Kind = LeftoverKind.ScheduledTask,
                Target = task.Name,
                Evidence = pointsAtTheApp ? LeftoverEvidence.RecordedPath : LeftoverEvidence.NameOnly,
                Why = pointsAtTheApp
                    ? $"A scheduled task that runs {task.Command}, inside the folder the program was installed in. That program is gone, so the task fails every time it runs."
                    : $"A scheduled task named for the application. It runs {task.Command}, which is no longer there.",
                Contents = "one task",
                RefusedReason = refused,
                ManualCommand = $"schtasks /delete /tn \"{task.Name}\" /f",
            });
        }

        return found;
    }

    /// <summary>Every task on the machine this account may see, as name and command.</summary>
    internal static List<ScheduledTaskRow> Query(CancellationToken cancel = default)
    {
        var output = Run(["/query", "/fo", "csv", "/v"], cancel);
        return output is null ? [] : ParseCsv(output);
    }

    /// <summary>
    /// Reads schtasks' CSV.
    ///
    /// The header is in the machine's display language, so the column names are
    /// matched when they are English and the documented positions — task name
    /// second, command ninth — are used when they are not. A row that has neither
    /// is skipped rather than guessed at.
    /// </summary>
    internal static List<ScheduledTaskRow> ParseCsv(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var rows = new List<ScheduledTaskRow>();

        var nameColumn = 1;
        var commandColumn = 8;
        var headerSeen = false;

        foreach (var line in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (line.Trim().Length == 0) continue;

            var fields = SplitCsv(line);
            if (fields.Count < 2) continue;

            // schtasks repeats the header between folders, so every one is read.
            var looksLikeHeader = fields.Any(f => f.Equals("TaskName", StringComparison.OrdinalIgnoreCase));
            if (looksLikeHeader)
            {
                for (var i = 0; i < fields.Count; i++)
                {
                    if (fields[i].Equals("TaskName", StringComparison.OrdinalIgnoreCase)) nameColumn = i;
                    else if (fields[i].Equals("Task To Run", StringComparison.OrdinalIgnoreCase)) commandColumn = i;
                }

                headerSeen = true;
                continue;
            }

            if (nameColumn >= fields.Count) continue;

            var name = fields[nameColumn].Trim();
            if (name.Length == 0) continue;
            if (!name.StartsWith('\\')) continue;

            var command = commandColumn < fields.Count ? fields[commandColumn].Trim() : string.Empty;

            // Without a header there is no way to know the layout was the expected
            // one, so a command that is plainly not one is dropped rather than
            // matched against.
            if (!headerSeen && command.Length > 0 && !command.Contains('\\', StringComparison.Ordinal))
            {
                command = string.Empty;
            }

            rows.Add(new ScheduledTaskRow(name, command));
        }

        return rows;
    }

    /// <summary>A CSV line, with doubled quotes inside quoted fields.</summary>
    internal static List<string> SplitCsv(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (quoted)
            {
                if (c != '"') { current.Append(c); continue; }

                if (i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; continue; }

                quoted = false;
                continue;
            }

            if (c == '"') { quoted = true; continue; }
            if (c == ',') { fields.Add(current.ToString()); current.Clear(); continue; }

            current.Append(c);
        }

        fields.Add(current.ToString());
        return fields;
    }

    /// <summary>
    /// Writes a task's XML definition into the backup folder. Null if it could not
    /// be written, which stops the removal.
    /// </summary>
    internal static string? Export(string taskName, string intoFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskName);
        ArgumentException.ThrowIfNullOrWhiteSpace(intoFolder);

        var xml = Run(["/query", "/tn", taskName, "/xml"], CancellationToken.None);
        if (string.IsNullOrWhiteSpace(xml)) return null;

        try
        {
            Directory.CreateDirectory(intoFolder);

            var file = Path.Combine(intoFolder, "task-" + RegistryLeftovers.SafeFileName(taskName) + ".xml");
            File.WriteAllText(file, xml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return file;
        }
        catch (IOException ex) { Log.Write($"upkeep: could not write the XML for {taskName}: {ex.Message}"); return null; }
        catch (UnauthorizedAccessException ex) { Log.Write($"upkeep: could not write the XML for {taskName}: {ex.Message}"); return null; }
    }

    /// <summary>Removes a task. Windows refuses without administrator rights for some of them.</summary>
    internal static bool Delete(string taskName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskName);

        if (taskName.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase))
        {
            Log.Write($"upkeep: refused to remove a Windows task: {taskName}");
            return false;
        }

        return Run(["/delete", "/tn", taskName, "/f"], CancellationToken.None) is not null;
    }

    private static string? Run(IReadOnlyList<string> arguments, CancellationToken cancel)
    {
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };

            foreach (var argument in arguments) info.ArgumentList.Add(argument);

            using var process = Process.Start(info);
            if (process is null) return null;

            // Read in the background: reading to the end here would wait for the
            // program to finish, and the cancel below would never be looked at.
            var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            _ = process.StandardError.ReadToEndAsync(CancellationToken.None);

            while (!process.WaitForExit(200))
            {
                if (!cancel.IsCancellationRequested) continue;

                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }

                return null;
            }

            return process.ExitCode == 0 ? output.GetAwaiter().GetResult() : null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Write($"upkeep: schtasks would not run: {ex.Message}");
            return null;
        }
        catch (InvalidOperationException ex)
        {
            Log.Write($"upkeep: schtasks failed: {ex.Message}");
            return null;
        }
        catch (IOException ex)
        {
            Log.Write($"upkeep: schtasks failed: {ex.Message}");
            return null;
        }
    }
}
