# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Convert module.

    Every picture is made here, in a temporary folder, and every result is read back. No
    window is shown, nothing in %APPDATA%\Islet is touched. Safe to run while Islet is live.
    HEIC, and audio and video, are tried only where this computer can do them.

    Usage:  .\run-checks.ps1

    How much memory a batch of 200 photos takes, which is too slow for every time:
            .\tests\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Convert.Tests.exe --memory 200
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Convert.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
