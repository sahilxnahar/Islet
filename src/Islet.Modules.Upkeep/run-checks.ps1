# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Upkeep module.

    The part that matters is the allowlist. It is the only thing between this module
    and somebody's work, and unlike most code its failure mode is silent and
    permanent — a containment check that is wrong by one character deletes a home
    directory and reports a success. So most of the suite is an attempt to get a
    path past it: the user's Documents, System32, a path with `..` in it, a junction
    pointing out of a cache folder, the user's own project folders, and a sibling
    folder whose name shares a prefix with a real root. Each one must be refused.

    The other half is the winget table parser, checked against real output captured
    from this machine plus the shapes that break naive parsers: no updates at all, a
    package name long enough to push the columns out of line, a translated header, a
    truncated id, a row with no source, and output that is not a table at all.

    The uninstaller added a third group: matching an application's name to a folder,
    which is the only other place in Islet where a mistake destroys somebody's work.
    Its checks run against a container the suite makes under %TEMP%, not against the
    real %APPDATA%, and they are written as the four ways this feature goes wrong —
    an app whose name is an ordinary word, two apps sharing a prefix, a publisher
    folder holding somebody else's application, and an app with no publisher.

    What it does to the machine: it makes one folder under %TEMP%, writes a few
    files of zeroes into it, makes a junction inside it, deletes the lot again, and
    reads — without writing — one folder Windows refuses everybody. It changes no
    permissions, empties no Recycle Bin, touches nothing in the real cleanup
    catalogue, opens no window and makes no network call. Safe to run while Islet is
    live.

    -Live adds the three checks that cannot be done without touching the machine,
    because they are about whether a Win32 flag took rather than about logic:

      * one small file under %TEMP% is sent to the Recycle Bin, and the bin is asked
        whether it grew. The file is left in the bin — that is the evidence.
      * one registry key of the suite's own, HKCU\Software\Islet-Upkeep-Check-<random>,
        is created, exported with reg.exe, read back and removed.
      * two files and one folder with "delete-me" in their names are written into
        this user's Startup folder and removed again. They are empty.

    Without -Live those three report SKIP and the run changes nothing outside %TEMP%.

    A check that cannot set its trap up reports SKIP rather than passing, so a run
    that says "all passed" with skips in it has not proved what it looks like.

    Usage:  .\run-checks.ps1
            .\run-checks.ps1 -Live
#>

param([switch]$Live)

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Upkeep.Tests.csproj'

if ($Live) { & $dotnet run --project $project -c Release --nologo -- --live }
else { & $dotnet run --project $project -c Release --nologo }

exit $LASTEXITCODE
