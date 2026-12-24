# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the "At sign-in" module.

    Command lines, the on/off record, task files, app manifests, the shell's log and
    which process belongs to which entry, all over plain data. Nothing reads this
    computer's startup entries, writes to the registry or opens a window. Safe to run
    while Islet is live.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Startup.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
