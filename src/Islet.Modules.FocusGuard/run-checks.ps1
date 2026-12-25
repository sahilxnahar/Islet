# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Focus guard module.

    Against a pretend clock and pretend windows, so that hours go by at once and none of yours is touched.
    Nothing is shown and the settings go in a throwaway folder. Safe to run while Islet is live.

    The live half is harness\, and is run by hand.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.FocusGuard.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
