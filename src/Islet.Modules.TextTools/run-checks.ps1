# Islet â€” a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Text Tools module.

    Against pretend programs with pretend selections, and voices that make no sound. No key
    is pressed, no window is shown, and the clipboard that is written to is not yours: that
    part runs in a process with a window station, and so a clipboard, of its own. Safe to
    run while Islet is live.

    The live half is harness\, and is run by hand.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.TextTools.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
