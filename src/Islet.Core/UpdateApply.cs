// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace Islet.Core;

/// <summary>What the update is doing right now, for a button that has to say something.</summary>
/// <param name="Text">Already phrased for the user: "Downloading… 42%".</param>
/// <param name="Percent">0 to 100 where it is known, null where it is not.</param>
public readonly record struct UpdateStage(string Text, int? Percent);

/// <summary>
/// An update that has been downloaded, checked, and — for a portable copy — unpacked,
/// and is waiting for Islet to close so it can be put in place.
/// </summary>
/// <param name="Kind">Which of the two paths applies; see <see cref="UpdateSite"/>.</param>
/// <param name="Version">The version being installed, for the log and the settings note.</param>
/// <param name="Payload">The verified installer, or the unpacked folder.</param>
/// <param name="Site">Where the copy being replaced lives.</param>
public sealed record StagedUpdate(InstallKind Kind, Version Version, string Payload, InstallSite Site);

/// <summary>
/// Putting a downloaded update in place.
///
/// <para>
/// The hard part of updating a tray app is not the download, it is that the thing
/// being replaced is the thing doing the replacing. Windows will not let a process
/// overwrite its own image, and Islet also holds a low-level keyboard hook while the
/// text-replacement module runs. The hook is owned by the process and the operating
/// system drops it when the process ends, so there is nothing to release by hand —
/// but the process does have to be gone before its files can be touched.
/// </para>
/// <para>
/// So the order is fixed, and it is the whole design:
/// </para>
/// <list type="number">
///   <item>Download, checksum and unpack <b>while Islet is running</b>. A failed
///   download, a bad hash or a corrupt zip changes nothing at all.</item>
///   <item>Hand the staged update to the app, which shuts down.</item>
///   <item>Start the installer, or the swap helper, from <c>App.OnExit</c> — after
///   the tray icon is gone and every module is stopped.</item>
/// </list>
/// <para>
/// <b>If the swap dies halfway.</b> The portable path moves the old folder aside
/// rather than deleting it, moves the new one into place, starts it, and waits for
/// the new copy to say it got as far as running. Only then is the old folder
/// removed. If the new copy does not start — a bad build, a missing file, an
/// antivirus product that quarantined something — the helper puts the old folder
/// back exactly where it was and starts it, leaving the broken version beside it as
/// <c>Islet.failed</c> and a line in <see cref="HelperLog"/> saying so. The one failure it
/// cannot paper over is a crash between the two moves, when neither folder is in
/// place; the helper logs the folder the old version is sitting in and that folder
/// is never deleted, so the recovery is a rename rather than a reinstall.
/// </para>
/// <para>
/// None of this touches %APPDATA%\Islet. An update replaces the program and leaves
/// the settings, the replacement list and the clipboard history where they were.
/// </para>
/// </summary>
public static class UpdateApply
{
    /// <summary>Downloads, staging markers and the helper's own log all live here.</summary>
    public static string WorkFolder { get; } = Path.Combine(Log.Directory, "update");

    /// <summary>What the swap helper writes to, so a failed swap leaves evidence.</summary>
    public static string HelperLog => Path.Combine(WorkFolder, "update.log");

    /// <summary>
    /// Downloads and verifies, and for a portable copy also unpacks. Returns null if
    /// anything at all went wrong, having left nothing behind.
    /// </summary>
    public static async Task<StagedUpdate?> PrepareAsync(
        InstallSite site,
        UpdateInfo update,
        IProgress<UpdateStage>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(update);

        var asset = site.Kind switch
        {
            InstallKind.Installer => update.Installer,
            InstallKind.Portable => update.Portable,
            _ => null,
        };

        if (asset is null)
        {
            Log.Write($"Release {update.Tag} carries nothing that suits a {site.Kind} copy.");
            return null;
        }

        var download = new Progress<DownloadProgress>(p =>
            progress?.Report(new UpdateStage($"Downloading… {p.Describe()}", p.Percent)));

        Directory.CreateDirectory(WorkFolder);
        var file = await UpdateDownload
            .FetchAsync(asset, WorkFolder, download, cancellationToken)
            .ConfigureAwait(false);

        if (file is null) return null;

        if (site.Kind == InstallKind.Installer)
        {
            return new StagedUpdate(InstallKind.Installer, update.Version, file, site);
        }

        progress?.Report(new UpdateStage("Unpacking…", null));

        var staging = await UnpackAsync(file, site, update.Version, progress, cancellationToken)
            .ConfigureAwait(false);

        // The zip is 80-odd MB and its job is done the moment it is unpacked.
        UpdateDownload.TryDelete(file);

        if (staging is null) return null;

        return new StagedUpdate(InstallKind.Portable, update.Version, staging, site);
    }

    /// <summary>
    /// Unpacks the zip into a folder beside the one being replaced.
    ///
    /// <para>
    /// Beside it, rather than in %TEMP%, for one reason: the swap is a rename, and a
    /// rename is only instant and only atomic within a volume. Unpacking to %TEMP% on
    /// C: and installing to D: would turn the swap into a copy of two hundred
    /// megabytes happening while there is no working Islet on the machine, which is
    /// the longest possible window for the power to go off.
    /// </para>
    /// </summary>
    private static async Task<string?> UnpackAsync(
        string zip, InstallSite site, Version version,
        IProgress<UpdateStage>? progress, CancellationToken cancellationToken)
    {
        var parent = Path.GetDirectoryName(site.Directory);
        if (string.IsNullOrEmpty(parent))
        {
            Log.Write("Update refused: Islet is running from a drive root, which cannot be swapped.");
            return null;
        }

        var staging = Path.Combine(parent, $"Islet.update-{version.ToString(3)}");

        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);

            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(staging)) + Path.DirectorySeparatorChar;

            using var archive = ZipFile.OpenRead(zip);
            var entries = archive.Entries.Where(e => e.Length > 0 || !e.FullName.EndsWith('/')).ToList();
            var done = 0;

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var destination = Path.GetFullPath(Path.Combine(staging, entry.FullName));

                // The zip was checksummed, not vouched for. An entry named
                // "..\..\Windows\System32\something" would otherwise write outside the
                // folder this code thinks it is confined to.
                if (!destination.StartsWith(full, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Write($"Update refused: the archive contains an entry that points outside it ({entry.FullName}).");
                    Directory.Delete(staging, recursive: true);
                    return null;
                }

                if (entry.FullName.EndsWith('/'))
                {
                    Directory.CreateDirectory(destination);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination, overwrite: true);

                done++;
                if (done % 16 == 0 || done == entries.Count)
                {
                    progress?.Report(new UpdateStage("Unpacking…", done * 100 / Math.Max(1, entries.Count)));
                }
            }

            // Some zips carry everything under one top-level folder and some do not.
            // publish.ps1 makes a flat one, but a release built by hand might not, and
            // swapping in a folder whose Islet.exe is one level down is a swap that
            // produces a version of Islet that cannot start.
            var root = await ResolveRootAsync(staging).ConfigureAwait(false);
            if (root is null)
            {
                Log.Write("Update refused: the archive does not contain an Islet.exe.");
                Directory.Delete(staging, recursive: true);
                return null;
            }

            Log.Write($"Unpacked {entries.Count} files for {version.ToString(3)}.");
            return root;
        }
        catch (OperationCanceledException)
        {
            TryDeleteFolder(staging);
            throw;
        }
        catch (Exception ex)
        {
            Log.Write($"Could not unpack the update: {ex.Message}");
            TryDeleteFolder(staging);
            return null;
        }
    }

    private static Task<string?> ResolveRootAsync(string staging)
    {
        if (File.Exists(Path.Combine(staging, "Islet.exe"))) return Task.FromResult<string?>(staging);

        var nested = Directory.EnumerateDirectories(staging)
            .FirstOrDefault(d => File.Exists(Path.Combine(d, "Islet.exe")));

        return Task.FromResult(nested);
    }

    /// <summary>
    /// Starts the installer, or the swap helper, and returns immediately.
    ///
    /// <para>
    /// <b>Call this from App.OnExit and nowhere else.</b> By then the tray icon is
    /// disposed, every module is stopped and the keyboard hook went with them, so the
    /// installer's own Restart Manager handling is a backstop rather than the
    /// mechanism, and the swap helper's wait on this process id is a formality rather
    /// than a race.
    /// </para>
    /// </summary>
    public static void Start(StagedUpdate staged)
    {
        ArgumentNullException.ThrowIfNull(staged);

        try
        {
            if (staged.Kind == InstallKind.Installer) StartInstaller(staged);
            else StartSwap(staged);
        }
        catch (Exception ex)
        {
            Log.Write($"Could not start the update: {ex.Message}");
        }
    }

    /// <summary>
    /// /SILENT rather than /VERYSILENT on purpose: it shows a progress window and asks
    /// nothing. An update that replaces a running program with no visible sign it is
    /// happening is how people conclude an app has crashed.
    ///
    /// <para>
    /// Rollback on this path belongs to Inno Setup, which keeps the file list it
    /// installed and restores it if the install aborts. /RELAUNCH is a switch
    /// Islet.iss reads itself, gating a [Run] entry that starts the new Islet — an
    /// explicit restart rather than hoping the Restart Manager restarts what it
    /// closed.
    /// </para>
    /// </summary>
    private static void StartInstaller(StagedUpdate staged)
    {
        using var _ = Process.Start(new ProcessStartInfo
        {
            FileName = staged.Payload,
            Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH",
            UseShellExecute = false,
        });

        Log.Write($"Setup for {staged.Version.ToString(3)} started; Islet is exiting so it can be replaced.");
    }

    private static void StartSwap(StagedUpdate staged)
    {
        Directory.CreateDirectory(WorkFolder);

        var token = Guid.NewGuid().ToString("N");
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var parent = Path.GetDirectoryName(staged.Site.Directory)!;

        var script = Path.Combine(WorkFolder, $"swap-{stamp}.ps1");
        File.WriteAllText(script, UpdateSwap.Script(
            processId: Environment.ProcessId,
            install: staged.Site.Directory,
            staging: staged.Payload,
            backup: Path.Combine(parent, $"Islet.previous-{stamp}"),
            marker: StartedMarker(token),
            log: HelperLog,
            token: token));

        using var _ = Process.Start(new ProcessStartInfo
        {
            FileName = UpdateSwap.PowerShell,
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = parent,
        });

        Log.Write($"Swap helper for {staged.Version.ToString(3)} started; Islet is exiting so it can be replaced.");
    }

    /// <summary>
    /// The file a freshly swapped Islet writes to say it started. The swap helper
    /// waits for it and rolls back if it never appears; see the class remarks.
    /// </summary>
    public static string StartedMarker(string token) =>
        Path.Combine(WorkFolder, $"started-{token}");

    /// <summary>
    /// Called from startup when Islet was launched with <c>--updated &lt;token&gt;</c>:
    /// the swap helper is sitting in a loop watching for this file, and will put the
    /// old version back if it does not appear.
    /// </summary>
    public static void ReportStarted(string token)
    {
        try
        {
            Directory.CreateDirectory(WorkFolder);
            File.WriteAllText(StartedMarker(token), DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            Log.Write("Reported a successful start to the update helper.");
        }
        catch (Exception ex)
        {
            // The helper will roll back, which is wrong but safe: the user ends up on
            // the version they had, with an explanation in update.log.
            Log.Write($"Could not tell the update helper that Islet started: {ex.Message}");
        }
    }

    /// <summary>
    /// Sweeps up after previous updates: downloads that were left behind, swap scripts
    /// that have run, and the folder the old version was kept in.
    ///
    /// <para>
    /// <c>Islet.failed</c> is deliberately NOT removed. If a rollback happened, that
    /// folder is the only copy of the version that would not start and the only thing
    /// a bug report could be written from.
    /// </para>
    /// </summary>
    public static void Tidy()
    {
        try
        {
            if (!Directory.Exists(WorkFolder)) return;

            var old = DateTime.UtcNow.AddDays(-1);

            foreach (var file in Directory.EnumerateFiles(WorkFolder))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("update.log", StringComparison.OrdinalIgnoreCase)) continue;
                if (File.GetLastWriteTimeUtc(file) >= old) continue;

                UpdateDownload.TryDelete(file);
            }

            var site = UpdateSite.Detect();
            var parent = Path.GetDirectoryName(site.Directory);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return;

            foreach (var folder in Directory.EnumerateDirectories(parent, "Islet.previous-*")
                         .Concat(Directory.EnumerateDirectories(parent, "Islet.update-*")))
            {
                if (Directory.GetLastWriteTimeUtc(folder) >= old) continue;
                TryDeleteFolder(folder);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Could not tidy the update folder: {ex.Message}");
        }
    }

    private static void TryDeleteFolder(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            Log.Write($"Could not remove '{path}': {ex.Message}");
        }
    }
}
