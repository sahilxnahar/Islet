# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the menu bar.

    What is checked is the part of this module that is arithmetic rather than
    pixels, because that is where the bugs that matter live: the Celsius and
    Fahrenheit conversion in both directions, the megabyte-versus-megabit
    conversion in both directions, every colour band at and either side of its
    threshold, formatting at zero and at absurdly large values, and — the one
    that decides whether the bar is honest — that a readout whose sensor answered
    nothing is left off the strip entirely rather than drawn with a dash in it.

    Nothing is written to %APPDATA%\Islet, no window is opened, no sensor is
    touched and nothing goes near the network. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
            .\run-checks.ps1 -Probe      read this machine's real sensors instead

    -Probe is not a check. It prints what every sensor on this particular
    computer answered, including the ones that answered nothing, so that
    "available here" is settled by the hardware rather than assumed.
#>
[CmdletBinding()]
param(
    [switch] $Probe
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'tests\Islet.Modules.MenuBar.Tests.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

if ($Probe) {
    & $dotnet run --project $project -c Debug -- --probe
} else {
    & $dotnet run --project $project -c Debug
}

exit $LASTEXITCODE
