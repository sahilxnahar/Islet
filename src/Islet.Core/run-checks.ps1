# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for Islet.Core, plus the pure logic in the
    Clipboard and Convert modules.

    Everything that can be wrong without looking wrong: the settings file's round
    trip and what happens to a corrupt or out-of-date one, the byte and rate
    formatting the island and menu bar print, the temperature thresholds and the
    absent-sensor path, the battery record, the port byte swap, the hot-key parser
    both ways, the clipboard history's trimming and de-duplication and the privacy
    markers it honours, and what this machine can convert to what.

    Nothing is registered as a hot key, no startup shortcut is created, nothing is
    written to %APPDATA%\Islet and nothing touches the network. The only writes are
    into a throwaway folder under %TEMP%, which is deleted again. Safe to run while
    Islet is live.

    Usage:  .\run-checks.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'tests\Islet.Core.Tests.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

& $dotnet run --project $project -c Debug

exit $LASTEXITCODE
