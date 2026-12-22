# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the capability service and the
    "This machine" page.

    The part that matters is that almost nothing here is about this computer. There
    is one machine to develop on — a laptop with a battery, one screen, a discrete
    GPU, a Bluetooth radio and a board whose fan readings are junk — and every
    interesting answer belongs to a machine it is not: the desktop with no battery,
    the dock with three monitors, the board with no fan interface, the Ryzen laptop
    with no NVIDIA tool, the panel that will not give up a brightness range. All of
    those are built by hand and handed to the same pure functions the page uses.

    Nothing is probed, no window is opened, nothing is written to %APPDATA% and
    nothing goes near the network. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Machine.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
