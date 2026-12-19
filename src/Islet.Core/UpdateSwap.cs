// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;

namespace Islet.Core;

/// <summary>
/// The helper that swaps one Islet folder for another, written out as a PowerShell
/// script and run after Islet has exited.
///
/// <para>
/// <b>Why a script and not a second executable.</b> The obvious design is a tiny
/// <c>Islet.Updater.exe</c> shipped beside Islet.exe. It is worse here for three
/// reasons that are all about this project specifically. It would be part of the
/// payload being swapped, so it would have to copy itself out of the folder before it
/// could replace the folder — the same self-replacement problem, one level down. It
/// would add a second unsigned executable to a release that already trips SmartScreen
/// once. And a release is 200 MB of self-contained .NET, so the helper would either
/// carry its own runtime or depend on the one it is in the middle of moving. Windows
/// PowerShell 5.1 is on every machine Islet supports — the floor is Windows 10 1809 —
/// it is already there when the folder is mid-rename, and the script is plain text
/// that a suspicious user can read before it runs. That last point is not a small
/// thing for a program asking to replace itself.
/// </para>
/// <para>
/// The script is five steps and a rollback. Wait for Islet to exit; rename the old
/// folder aside; move the new folder into its place; start it; wait for it to say it
/// started. Only after that last signal is the old folder deleted. If the new copy
/// never reports in, the script stops it, moves it aside as <c>Islet.failed</c>, puts
/// the old folder back under its original name and starts it again — so the worst
/// ordinary outcome is the version the user already had, running, with an explanation
/// in <c>update.log</c>.
/// </para>
/// </summary>
internal static class UpdateSwap
{
    /// <summary>
    /// The full path rather than the bare name. PATH can be anything, and an update
    /// helper is not the place to find out that this machine's "powershell" is
    /// something else.
    /// </summary>
    public static string PowerShell { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>
    /// Quoting for a PowerShell single-quoted string, where the only character with a
    /// meaning is the quote itself and it is escaped by doubling. Paths with an
    /// apostrophe in them are rare and not hypothetical: a user called "Nolan's
    /// Laptop" is enough.
    /// </summary>
    internal static string Quote(string value) =>
        "'" + (value ?? "").Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>
    /// The whole script. Everything that varies is a <c>$variable</c> assigned in the
    /// preamble, so the body below is a constant that can be read once and trusted —
    /// no string substitution happens inside the logic itself.
    /// </summary>
    public static string Script(
        int processId,
        string install,
        string staging,
        string backup,
        string marker,
        string log,
        string token)
    {
        var preamble = string.Join(Environment.NewLine,
            "# Islet update helper, written by Islet.Core\\UpdateSwap.cs on " +
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + ".",
            "#",
            "# It swaps one Islet folder for another after Islet has exited, and puts the",
            "# old one back if the new one does not start. It is deleted a day after it",
            "# runs. Nothing in it touches %APPDATA%\\Islet, which holds your settings,",
            "# your replacement list and your clipboard history.",
            "",
            "$ErrorActionPreference = 'Stop'",
            "",
            "# $PID is a PowerShell automatic variable, so the process to wait for is",
            "# deliberately not called that.",
            "$waitFor = " + processId.ToString(CultureInfo.InvariantCulture),
            "$install = " + Quote(install),
            "$staging = " + Quote(staging),
            "$backup  = " + Quote(backup),
            "$marker  = " + Quote(marker),
            "$log     = " + Quote(log),
            "$token   = " + Quote(token),
            "");

        return preamble + Body;
    }

    private const string Body = """
        $exe = Join-Path $install 'Islet.exe'

        function Write-Note([string] $Message) {
            $line = '{0}  {1}' -f (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'), $Message
            try { Add-Content -LiteralPath $log -Value $line -Encoding utf8 } catch { }
        }

        Write-Note "Swap starting. install=$install staging=$staging"

        # -------------------------------------------------------------------
        # 1. Wait for Islet to go.
        #
        # It is already shutting down -- this script is started from App.OnExit -- so
        # this is normally over in well under a second. Sixty seconds is for the case
        # where a module's teardown is stuck: better to give up having changed nothing
        # than to start renaming folders out from under a live process.

        $deadline = (Get-Date).AddSeconds(60)
        while ((Get-Date) -lt $deadline) {
            if (-not (Get-Process -Id $waitFor -ErrorAction SilentlyContinue)) { break }
            Start-Sleep -Milliseconds 250
        }

        if (Get-Process -Id $waitFor -ErrorAction SilentlyContinue) {
            Write-Note 'Islet was still running after 60 seconds. Nothing has been changed.'
            exit 1
        }

        # The process object disappears a moment before the last handles to its files
        # do. Without this pause the first Move-Item below loses often enough on a slow
        # disk to matter.
        Start-Sleep -Milliseconds 750

        # -------------------------------------------------------------------
        # 2. Move the old folder aside. Renamed, never deleted: until step 5 says the
        #    new version actually runs, this folder is the working Islet.

        try {
            Move-Item -LiteralPath $install -Destination $backup -Force
        } catch {
            Write-Note "Could not move the old folder aside: $_"
            Write-Note 'Nothing has been changed. Islet is where it always was.'
            exit 1
        }

        # -------------------------------------------------------------------
        # 3. Move the new folder into place.
        #
        # This is the one moment when there is no Islet at $install. It is a rename
        # within a volume, so it is as close to instantaneous as the file system
        # offers -- which is why the download is unpacked beside the install folder
        # rather than in %TEMP%, which could be on another drive.

        try {
            Move-Item -LiteralPath $staging -Destination $install -Force
        } catch {
            Write-Note "Could not move the new folder into place: $_"
            Write-Note 'Putting the old version back.'
            try {
                Move-Item -LiteralPath $backup -Destination $install -Force
                Start-Process -FilePath $exe
                Write-Note 'The old version is back and running.'
            } catch {
                Write-Note "COULD NOT PUT IT BACK: $_"
                Write-Note "The working copy of Islet is in $backup. Rename that folder to $install."
            }
            exit 1
        }

        # -------------------------------------------------------------------
        # 4. Start the new version, and ask it to report in.
        #
        # --updated <token> makes it write $marker once it has got as far as having its
        # modules running. A process that exists is not the same as a program that
        # works, and that difference is the whole value of this step.

        if (Test-Path -LiteralPath $marker) {
            Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue
        }

        $started = $null
        try {
            $started = Start-Process -FilePath $exe -ArgumentList '--updated', $token -PassThru
        } catch {
            Write-Note "Could not start the new Islet: $_"
        }

        $ok = $false

        # If it would not start at all there is nothing to wait for. Measured the hard
        # way: the first version of this waited the full ninety seconds after
        # Start-Process had already thrown "not a valid application for this OS
        # platform", which is a minute and a half of the user having no Islet while the
        # answer was already known.
        if ($started) {
            $deadline = (Get-Date).AddSeconds(90)
            while ((Get-Date) -lt $deadline) {
                if (Test-Path -LiteralPath $marker) { $ok = $true; break }
                if ($started.HasExited) {
                    Write-Note "The new Islet exited with code $($started.ExitCode) before it finished starting."
                    break
                }
                Start-Sleep -Milliseconds 500
            }
        }

        # -------------------------------------------------------------------
        # 5. It worked: the old folder is no longer needed.

        if ($ok) {
            Write-Note 'The new version started. Removing the old one.'
            Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue
            exit 0
        }

        # -------------------------------------------------------------------
        # 5b. It did not: put the old version back and run it.
        #
        # The broken copy is kept as Islet.failed rather than deleted. It is the only
        # evidence of what went wrong, and a user who has just watched an update fail
        # deserves something better than "it did not work".

        Write-Note 'The new version did not report that it started. Rolling back.'

        if ($started -and -not $started.HasExited) {
            Stop-Process -Id $started.Id -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 750
        }

        $failed = $install + '.failed'
        if (Test-Path -LiteralPath $failed) {
            Remove-Item -LiteralPath $failed -Recurse -Force -ErrorAction SilentlyContinue
        }

        try {
            Move-Item -LiteralPath $install -Destination $failed -Force
            Move-Item -LiteralPath $backup -Destination $install -Force
            Write-Note "Rolled back. The version that would not start has been left in $failed."
            Start-Process -FilePath $exe
            Write-Note 'The old version is running again.'
        } catch {
            Write-Note "ROLLBACK FAILED: $_"
            Write-Note "The working copy of Islet is in $backup. Rename that folder to $install."
        }

        exit 1
        """;
}
