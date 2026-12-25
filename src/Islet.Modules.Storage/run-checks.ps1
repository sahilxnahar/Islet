# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Storage and memory module.

    Folders are made in a temporary folder, with links, junctions, second names, compressed files,
    one nobody may open and very long paths in them, and are gone afterwards. The Recycle Bin and
    the programs are pretend ones. Some checks open a window far off the screen, which never
    takes the keyboard. Nothing of yours is looked at. Safe to run while Islet is live.

    The live half is harness\, and is run by hand: how long a real drive takes and what that
    costs, a real cloud folder, the real Recycle Bin, and pictures of both pages.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Storage.Tests.csproj'

& $dotnet run --project $project -c Release
exit $LASTEXITCODE
