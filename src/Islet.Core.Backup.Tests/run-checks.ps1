# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Checks settings backup, restore and the diagnostics report.

    Works only in folders it makes under %TEMP% and deletes again. It never opens
    %APPDATA%\Islet, never touches the clipboard and never uses the network, so it is
    safe to run while Islet is running.

    Usage:  .\run-checks.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot 'Islet.Core.Backup.Tests.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

& $dotnet run --project $project -c Debug

exit $LASTEXITCODE
