// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What one winget invocation did.</summary>
internal sealed record WingetRun(int ExitCode, string Output)
{
    internal bool Succeeded => ExitCode == 0;
}

/// <summary>
/// Running winget, and waiting for it properly.
///
/// Islet opens no sockets. winget opens plenty, and that is the point of this page:
/// the machine already has a package manager that knows what is out of date, and
/// nothing gives it a face. So this module starts a process and reads its output,
/// and every byte that crosses the network is winget's doing, under its own rules
/// and its own sources.
///
/// The part that is easy to get wrong is the end of an upgrade. Several installers
/// ask for administrator rights of their own, and Windows puts the consent prompt
/// on the secure desktop while winget sits waiting for it. A page that says
/// "finished" at that moment is wrong in the worst direction: the person walks away
/// from a half-done install. So nothing is reported as finished until the winget
/// process has actually exited, and while it is waiting on a consent prompt the
/// page says that is what it is doing.
/// </summary>
internal static class WingetRunner
{
    /// <summary>Where winget is, or null if this machine has none.</summary>
    internal static string? Path()
    {
        var alias = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");

        if (File.Exists(alias)) return alias;

        var pathVariable = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathVariable)) return null;

        foreach (var folder in pathVariable.Split(System.IO.Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;

            try
            {
                var candidate = System.IO.Path.Combine(folder.Trim(), "winget.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { /* a junk PATH entry */ }
        }

        return null;
    }

    internal static bool IsAvailable => Path() is not null;

    /// <summary>
    /// Asks winget what is out of date, and reads the answer.
    ///
    /// <c>--include-unknown</c> is on because without it winget hides every package
    /// whose installed version it cannot work out — which on a normal machine is
    /// several of them, and hiding a pending update is worse than showing one whose
    /// current version reads "Unknown".
    /// </summary>
    internal static WingetUpgradeList ListUpgrades(CancellationToken cancel = default)
    {
        var run = Run(
            ["upgrade", "--include-unknown", "--accept-source-agreements", "--disable-interactivity"],
            onLine: null,
            cancel);

        if (!run.Succeeded && run.Output.Trim().Length == 0)
        {
            Log.Write($"upkeep: winget upgrade exited {run.ExitCode} with nothing to read");
            return WingetUpgradeList.Empty;
        }

        return WingetTable.Parse(run.Output);
    }

    /// <summary>
    /// Confirms a parsed row against the one machine-readable thing winget 1.30 will
    /// tell us: the DSC v3 package resource, which answers in JSON.
    ///
    /// It cannot enumerate and it does not know about available versions, so it
    /// cannot replace the table. What it can do is check that an id scraped out of a
    /// text table is a real installed package at the version the table claimed —
    /// which is exactly the thing a parsing mistake would get wrong. A row that
    /// fails this is shown with the disagreement rather than hidden.
    /// </summary>
    internal static (bool Exists, string? Version) Confirm(string id, string source, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(id)) return (false, null);

        var request = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["id"] = id,
            ["source"] = string.IsNullOrWhiteSpace(source) ? "winget" : source,
        });

        var run = Run(["dscv3", "package", "--get"], onLine: null, cancel, standardInput: request);
        if (run.Output.Trim().Length == 0) return (false, null);

        try
        {
            foreach (var line in run.Output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith('{')) continue;

                using var document = JsonDocument.Parse(trimmed);
                var root = document.RootElement;

                var exists = root.TryGetProperty("_exist", out var existElement)
                             && existElement.ValueKind == JsonValueKind.True;

                var version = root.TryGetProperty("version", out var versionElement)
                              && versionElement.ValueKind == JsonValueKind.String
                    ? versionElement.GetString()
                    : null;

                return (exists, version);
            }
        }
        catch (JsonException)
        {
            // winget answered with something that is not the JSON it documents.
            // Unconfirmed is the honest result; it is not a reason to refuse the row.
            Log.Write($"upkeep: winget dscv3 gave unreadable JSON for {id}");
        }

        return (false, null);
    }

    /// <summary>
    /// Upgrades one package, streaming winget's output as it arrives.
    ///
    /// <c>--id --exact</c> so a name that is a prefix of another cannot be upgraded
    /// by accident. The agreement flags are there because without them winget stops
    /// and waits for a keypress that nothing can send it, and the run hangs until
    /// it is killed.
    /// </summary>
    internal static WingetRun Upgrade(string id, Action<string>? onLine, CancellationToken cancel = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return Run(
            [
                "upgrade", "--id", id, "--exact",
                "--accept-source-agreements", "--accept-package-agreements",
                "--disable-interactivity",
            ],
            onLine,
            cancel);
    }

    /// <summary>
    /// What winget says is installed, as entries the inventory can merge.
    ///
    /// winget is the third opinion, not the first: nearly everything it lists is
    /// also in the registry, and the registry's entry is the one with the vendor's
    /// uninstaller in it. What this adds is a package id, which is sometimes the
    /// only way to remove something cleanly, and the handful of packages that are
    /// in no registry key at all.
    /// </summary>
    internal static IReadOnlyList<InstalledApp> ListInstalled(CancellationToken cancel = default)
    {
        var run = Run(
            ["list", "--accept-source-agreements", "--disable-interactivity"],
            onLine: null,
            cancel);

        if (run.Output.Trim().Length == 0)
        {
            Log.Write($"upkeep: winget list exited {run.ExitCode} with nothing to read");
            return [];
        }

        var apps = new List<InstalledApp>();

        foreach (var row in WingetTable.ParseList(run.Output))
        {
            apps.Add(new InstalledApp
            {
                Name = row.Name,
                Version = row.Version.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? null : row.Version,

                // A truncated id is not an id. It is kept off the record rather
                // than handed back to winget, which would match nothing or, worse,
                // something else with the same beginning.
                WingetId = row.IdIsTruncated ? null : row.Id,
                Origins = [AppOrigin.Winget],
            });
        }

        return apps;
    }

    /// <summary>
    /// Removes one package through winget.
    ///
    /// This is still the vendor's uninstaller: winget looks the package up and runs
    /// whatever the publisher registered, with the publisher's own silent switches.
    /// It is used when there is no usable <c>UninstallString</c> of our own to run.
    /// </summary>
    internal static WingetRun Uninstall(string id, Action<string>? onLine, CancellationToken cancel = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return Run(
            [
                "uninstall", "--id", id, "--exact",
                "--accept-source-agreements",
                "--disable-interactivity",
            ],
            onLine,
            cancel);
    }

    /// <summary>True while Windows is showing a consent prompt on the secure desktop.</summary>
    internal static bool IsConsentPromptShowing()
    {
        try
        {
            var found = Process.GetProcessesByName("consent");
            try
            {
                return found.Length > 0;
            }
            finally
            {
                foreach (var process in found) process.Dispose();
            }
        }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    // ---- the process itself ----

    private static WingetRun Run(
        IReadOnlyList<string> arguments,
        Action<string>? onLine,
        CancellationToken cancel,
        string? standardInput = null)
    {
        var executable = Path();
        if (executable is null) return new WingetRun(-1, "winget is not installed on this machine.");

        var info = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = standardInput is not null,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        var collected = new StringBuilder();

        try
        {
            using var process = new Process { StartInfo = info };

            var sink = new object();

            void Take(string? line)
            {
                if (line is null) return;

                lock (sink)
                {
                    collected.Append(line).Append('\n');
                }

                onLine?.Invoke(line);
            }

            process.OutputDataReceived += (_, e) => Take(e.Data);
            process.ErrorDataReceived += (_, e) => Take(e.Data);

            if (!process.Start()) return new WingetRun(-1, "winget would not start.");

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            if (standardInput is not null)
            {
                process.StandardInput.Write(standardInput);
                process.StandardInput.Close();
            }

            // Wait for the process, not for a timeout. An upgrade that is sitting on
            // a consent prompt can take as long as the person takes to answer it,
            // and killing it half-way through an install is far worse than waiting.
            while (!process.WaitForExit(200))
            {
                if (!cancel.IsCancellationRequested) continue;

                // Cancelling stops us listening. It does not stop the installer:
                // killing winget mid-install leaves a package in pieces, so the
                // process is left to finish and only the waiting ends.
                Log.Write("upkeep: stopped watching a winget run; it is still going");
                return new WingetRun(-2, collected.ToString());
            }

            // The handlers can still be delivering the last lines after exit.
            process.WaitForExit();

            lock (sink)
            {
                return new WingetRun(process.ExitCode, collected.ToString());
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Write($"upkeep: winget would not run: {ex.Message}");
            return new WingetRun(-1, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            Log.Write($"upkeep: winget run failed: {ex.Message}");
            return new WingetRun(-1, ex.Message);
        }
    }
}
