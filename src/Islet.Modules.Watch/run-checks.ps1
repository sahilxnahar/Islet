# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Watch module.

    Capture itself needs a real window on a real screen and is not checked here;
    it was driven by hand instead, and the harness beside this script is what
    drove it. What these checks cover is everything around the capture, which is
    where the quiet wrongness lives:

      - region clamping, because a window that is resized after a watch was made
        leaves a region hanging off the edge of the frame, and a crop that runs
        past the texture reads whatever happens to be next to it;
      - the scaling arithmetic that turns a drag over a still picture into pixels
        in the captured frame, and back again to draw the selection;
      - title-pattern matching and reattachment, including the asterisk a text
        editor puts in front of a file with unsaved changes — that one was a real
        bug and these checks are what found it;
      - the settings round trip, including a corrupt, empty and hand-edited file;
      - the frame clock, which is the only thing standing between four frames a
        second and as many as the window cares to produce.

    No window is captured, no Direct3D device is created, nothing is written to
    %APPDATA% and nothing goes near the network. The only writes are into a
    throwaway folder under %TEMP%, which is deleted again. Safe to run while
    Islet is live.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Watch.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
