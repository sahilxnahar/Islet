# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for Islet's update path.

    A second suite beside run-checks.ps1 rather than more cases inside it, because
    the two make different promises about the machine they run on. This one is
    about the things that can be wrong without looking wrong when a program
    replaces itself: whether 1.10.0 is newer than 1.9.0, whether a pre-release
    beats the release it precedes, what a .sha256 file says and what happens when
    one byte of the download is different, and how a copy of Islet works out
    whether Setup installed it, somebody unzipped it, or it is a developer's build
    output that must not be touched.

    What it does NOT do, on purpose: download anything, start a process, run the
    swap helper, or write to any Islet install folder. The swap script is checked
    by reading it — running it would replace this machine's Islet — including the
    one ordering the rollback depends on, that the old version is removed only
    after the new one has reported that it started.

    It writes into a throwaway folder under %TEMP% and deletes it again. The code
    under test appends a few lines to %APPDATA%\Islet\log.txt saying what it
    decided, which is the log doing its job. Nothing else there is touched, and in
    particular settings.json, the replacement list and the clipboard history are
    not read or written. Safe to run while Islet is live.

    Usage:  .\run-update-checks.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'update-tests\Islet.Core.UpdateTests.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

# ISLET_UPDATE_FEED is the updater's test seam. If it happens to be set in this
# shell -- it is, while someone is driving an end-to-end test -- the checks would
# be running against different rules than the ones that ship, and the asset-locality
# cases would invert. Clearing it for this process only is cheaper than explaining
# the failure later.
$env:ISLET_UPDATE_FEED = $null

& $dotnet run --project $project -c Debug

exit $LASTEXITCODE
