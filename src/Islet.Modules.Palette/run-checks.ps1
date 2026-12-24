# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the command palette: what is found for
    what is typed and in what order, a module that throws, a module that is off, the
    confirmation, what the modules offer, the answers to sums and the like, and
    finding apps and files, against a pretend Start menu and a pretend index. For
    plug-ins it starts small scripts and programs of its own, in a throwaway folder,
    and ends them.

    No window is shown, no module is started, no shortcut is claimed and no command
    is run except the checks' own. Settings go into a throwaway folder under %TEMP%.
    Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Palette.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
