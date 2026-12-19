# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the radial menu.

    The part that matters is the geometry. A radial menu is only worth building if
    pointing in a direction beats reading a list, and that is only true when the
    slot under the pointer is decided by the angle and nothing else. Every way of
    getting that wrong — the sign on y in screen coordinates, the half-wedge shift
    that centres the first slot on twelve o'clock, the wrap at twelve, a slot count
    that does not divide 360 — leaves a menu that looks perfectly fine in a
    screenshot and feels wrong in the hand. A person driving it by hand will never
    put the pointer exactly on a boundary, so none of it shows up in live testing.

    Also covered: the dead zone, including that it is a circle rather than a square;
    that the drawing and the hit-testing agree at every degree; and the settings
    round trip, including a corrupt file, an empty one, a file from a later version
    and one hand-edited to nest two levels deep.

    No window is opened, no shortcut is taken, nothing is written to %APPDATA% and
    nothing goes near the network. The only writes are into a throwaway folder under
    %TEMP%, which is deleted again. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Radial.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
