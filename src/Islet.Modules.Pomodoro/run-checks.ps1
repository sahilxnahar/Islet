# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Pomodoro module.

    Everything here is the cycle, which is the part of this module that is wrong in a
    way nobody notices for a week:

      - where a block ends, to the second, because one tick early announces a block
        somebody is still in;
      - that a break follows a focus block, which is the whole technique;
      - that the long break lands on the fourth block and not the third — the one
        piece of arithmetic every wrong implementation gets wrong;
      - what a second press of the shortcut does to a block already running, which
        must not be "throw it away and begin again";
      - that a held block does not count down while the wall clock does;
      - what happens to a block the machine slept through;
      - and the settings round trip, including an empty, truncated and hand-edited
        file.

    None of it needs a real clock: PomodoroClock is told what time it is on every
    call, so a day of focus blocks runs through in microseconds. Nothing opens a
    window, starts a dispatcher timer, writes to %APPDATA% or goes near the network.
    The settings round trip works inside a throwaway folder under %TEMP%, which is
    deleted again. Safe to run while Islet is live.

    The island itself is not checked here — the pill, the panel and the buttons need a
    screen. That is harness\Harness.cs, and it is run by hand.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Pomodoro.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
