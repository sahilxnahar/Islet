# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Islet window itself: the sidebar, the
    Features page and its setups, Home, the switches, and the contrast of every palette.

    The window is a real one, cloaked so that nobody sees it. No module is started, and the
    settings go in a throwaway folder. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
            .\run-checks.ps1 -Draw C:\somewhere      also saves pictures of the pages, in
                                                     every theme and at several sizes
#>
param([string]$Draw)

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.App.Tests.csproj'

# No --nologo: dotnet run does not know it and hands it to the checks, which take it for
# the name of a part to run.
$with = if ($Draw) { @('--', '--draw', $Draw) } else { @() }
& $dotnet run --project $project -c Release @with
$first = $LASTEXITCODE
if ($Draw) { exit $first }

# Once more in the made-up language, which needs a run of its own.
& $dotnet run --project $project -c Release --no-build -- --pretend
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
exit $first
