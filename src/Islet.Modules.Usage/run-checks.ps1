# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Usage module.

    Against a pretend computer: its clock, its windows, its lock screen and its sleep.
    Nothing is shown, nothing about what this computer is being used for is looked at, and
    the record goes in a throwaway folder. Safe to run while Islet is live.

    The live half is harness\, and is run by hand.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Usage.Tests.csproj'

& $dotnet run --project $project -c Release
exit $LASTEXITCODE
