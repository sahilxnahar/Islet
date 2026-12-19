# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Input module.

    What matters here is the wheel-versus-trackpad classifier. The machine this was
    written on has a trackpad and no mouse, so the one case the feature exists for
    cannot be produced on it at all. The classifier is therefore a pure object that
    is told what raw input saw, and the checks feed it recorded shapes of both
    devices: a wheel's discrete 120-unit notches at human speed, and a precision
    touchpad's dense stream of part-notches. Without these checks that logic would
    never be exercised on this hardware.

    Also covered: the device-path reduction that works out which raw-input handles
    belong to a touchpad, the countdown arithmetic at the second it reaches zero,
    the escape sequence against a cloth holding keys down, and the interop
    structure sizes — a wrong field offset in RAWINPUT does not fail, it silently
    reads the wrong number.

    ONE THING TO KNOW BEFORE RUNNING IT. The lock checks install real low-level
    hooks and really do swallow input, because a try/finally that has never been
    made to run is a claim rather than a fact. Total time with input blocked is
    about 0.8 seconds, in three bursts; the longest single one is 600 ms. If the
    finally did not work, this is the check that would find out instead of the
    user. Nothing is injected, so it cannot type or click anywhere.

    Nothing is written to %APPDATA%, no window is opened, nothing goes near the
    network, and no device is touched. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Input.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
