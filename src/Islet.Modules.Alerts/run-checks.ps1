# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the alerts module's headless checks.

    The rule engine is the part of this module that can be wrong without looking
    wrong: a threshold is visible on a settings page, but "fires on a spike" and
    "notifies every five seconds until the disk is emptied" only show up in use, by
    which point the user has switched the module off.

    Every check here drives the engine through a synthetic clock, so a five-minute
    rule and twelve hours of a full disk both run in milliseconds. Nothing is read
    from a sensor and nothing is shown on screen, so this is safe to run while
    Islet is live.

    Usage:  .\run-checks.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'tests\Islet.Modules.Alerts.Tests.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

& $dotnet run --project $project -c Debug

exit $LASTEXITCODE
