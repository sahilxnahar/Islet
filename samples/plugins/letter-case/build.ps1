# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds the sample with the C# compiler that is part of Windows. Nothing has to be
    installed and nothing is downloaded.

    What comes out is bin\letter-case, a folder ready to be put in Islet's plug-ins folder.
    The source stays behind: a plug-in should have in it only what it needs to run.
#>

$ErrorActionPreference = 'Stop'

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path $framework)) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }

$out = Join-Path $PSScriptRoot 'bin\letter-case'
New-Item -ItemType Directory -Force $out | Out-Null

& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /optimize /warn:4 /warnaserror /target:exe `
    /reference:System.Web.Extensions.dll "/out:$out\letter-case.exe" (Join-Path $PSScriptRoot 'LetterCase.cs')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Copy-Item (Join-Path $PSScriptRoot 'plugin.json') $out
Write-Output "Built: $out"
