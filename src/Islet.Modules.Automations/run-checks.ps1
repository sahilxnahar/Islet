# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Automations module.

    Against a pretend PC, with a cable to pull out and a clock to move, and pretend modules
    whose commands only write down that they were run. Nothing is opened, switched or shown,
    and the rules go in a throwaway folder. Safe to run while Islet is live.

    The live half is harness\, and is run by hand.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Automations.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
