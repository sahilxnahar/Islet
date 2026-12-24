# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Saves, moves and restores real windows. Not run by CI, which has no desktop.

    Every window it touches is one it opened: the module is given a desktop that can
    see only the processes this starts. It presses no keys, clicks nothing and asks for
    no administrator prompt, so it is safe while the machine is in use, but windows do
    appear and move about for some seconds. They close themselves if this is stopped.

    The three parts run at the same time. They cannot see each other's windows. The one
    for sets starts copies of this program under other names, and nothing else.

    Usage:  .\run-live-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'harness\Islet.Modules.Layouts.Harness.csproj'
& $dotnet build $project -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = Join-Path $PSScriptRoot 'harness\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Layouts.Harness.exe'
$failed = 0

'arrange', 'refuse', 'sets' | ForEach-Object -Parallel {
    $said = & $using:exe $_
    [pscustomobject]@{ Part = $_; Said = $said; Code = $LASTEXITCODE }
} | ForEach-Object {
    Write-Host "`n== $($_.Part) =="
    $_.Said | Write-Host
    if ($_.Code -ne 0) { $failed++ }
}

exit $failed
