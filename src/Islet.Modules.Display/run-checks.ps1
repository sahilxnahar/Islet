# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Display module.

    The part that matters is the DDC/CI range scaling. A monitor's brightness range
    is rarely 0..100 — 0..54 and 30..100 are both real — and a percentage sent
    through unscaled is wrong on most monitors and silent about it, because the
    monitor clamps the value and reports success. There is no second monitor on the
    machine this was written on, so without these checks that arithmetic would never
    be exercised at all.

    Also covered: the cap that stops the software sheet going fully black, and the
    settings round trip including a corrupt, empty and newer-than-us file.

    No monitor is touched, no window is opened, nothing is written to %APPDATA% and
    nothing goes near the network. The only writes are into a throwaway folder under
    %TEMP%, which is deleted again. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Display.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
