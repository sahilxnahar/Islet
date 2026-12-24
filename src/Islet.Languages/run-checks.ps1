# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the checks for Islet's languages, in two parts.

    First the language system itself: values in another order, plurals, the same English
    word with two meanings, a translation that is missing or broken, the setting, a real
    page, and that nothing about how files are read or written changes with the language.

    Then the text of the modules that have been converted: anything not marked for
    translation, a sentence the tool cannot read, a value the translation lost, and a
    language file that is behind the English. A module nobody has converted is not held to
    any of it. See Islet.Core\Languages\README.md.

    Nothing here shows a window, changes a Windows setting or goes near the network, and
    the files it writes are in a folder of its own under %TEMP%. Safe to run while Islet is
    running.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

& $dotnet run --project (Join-Path $PSScriptRoot 'tests\Islet.Languages.Tests.csproj') -c Release --nologo
$checks = $LASTEXITCODE

& $dotnet run --project (Join-Path $PSScriptRoot 'tool\Islet.Languages.Tool.csproj') -c Release --nologo -- check
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
exit $checks
