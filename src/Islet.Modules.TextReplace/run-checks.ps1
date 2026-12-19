# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the module's headless checks.

    Everything that can be wrong without looking wrong: CSV round-tripping,
    word-boundary matching, case handling, plist import and export, and the store's
    indexing. No keyboard hook is installed and nothing is typed anywhere, so this
    is safe to run while the module is live.

    Usage:  .\run-checks.ps1
            .\run-checks.ps1 -DataFile "$env:APPDATA\Islet\replacements.csv"

    With -DataFile the given CSV is additionally parsed and checked as real-world
    data: every row must round-trip unchanged and every trigger must be reachable
    by the matcher. Only counts and trigger names are printed, never expansions.
#>
[CmdletBinding()]
param(
    [string]$DataFile
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'tests\Islet.Modules.TextReplace.Tests.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

if ($DataFile) {
    & $dotnet run --project $project -c Debug -- $DataFile
} else {
    & $dotnet run --project $project -c Debug
}

exit $LASTEXITCODE
