# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Connection page.

    Almost nothing here is about this computer. There is one machine to develop on
    and it is on Wi-Fi, on 5 GHz, with WPA2, on a network whose name Windows is
    willing to give up. Every interesting case belongs to a machine it is not: the
    desktop on a cable, the laptop with both links up, the one whose only live
    adapter is a hypervisor's switch, the channel that two bands number the same
    way, the name Windows withholds because location is off. All of those are built
    by hand and handed to the same functions the page uses.

    The speed-test checks run against a pretend server this program starts on
    localhost and stops again. Nothing goes to the internet. No window is opened,
    no setting is written, and nothing in %APPDATA% is touched: the results file is
    only ever parsed from a string here, never read or saved.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Network.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
