# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Runs the language tool. With nothing after it, brings every language file up to date
    with the English in the code, which is the thing to do after changing any text.

    Usage:  .\update.ps1                            bring the files up to date
            .\update.ps1 new ta                     start a language, here Tamil
            .\update.ps1 report                     how much is left, project by project
            .\update.ps1 report Islet.Modules.Snap --list    and what it is
            .\update.ps1 check                      what run-checks.ps1 asks
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

# In brackets, or one word on its own would be text and arrive letter by letter.
$what = @(if ($args.Count -eq 0) { "update" } else { $args })

& $dotnet run --project (Join-Path $PSScriptRoot 'tool\Islet.Languages.Tool.csproj') -c Release --nologo -- @what
exit $LASTEXITCODE
