# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for window layouts: matching, placement on
    monitors this machine does not have, following the monitors, the file, and the
    settings page.

    The desktop in them is a list in memory. Nothing opens or moves a window, claims a
    key, reads %APPDATA% or goes near the network, so it is safe to run while Islet is
    live. Real windows are run-live-checks.ps1.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Layouts.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
