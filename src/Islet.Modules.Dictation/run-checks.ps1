# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Dictation module.

    Against a pretend microphone, a pretend desk and a pretend internet. It listens to nobody,
    types nowhere and downloads nothing, and the settings go in a throwaway folder. Safe to
    run while Islet is live.

    The live half is harness\, and is run by hand.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Dictation.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
