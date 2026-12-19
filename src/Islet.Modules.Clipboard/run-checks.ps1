# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the clipboard module's headless checks.

    Almost all of it is the URL cleaner, because that is the part of this module
    that can be wrong without looking wrong: every name on the removal list, every
    host-scoped name both on its own host and off it, every exception, the
    redirects that must never be touched, URLs with no query, with a fragment, with
    a "?" inside the fragment, malformed ones, things that are not URLs at all, and
    the case where stripping empties the query entirely. The three table loops walk
    the module's real lists rather than a copy, so a name added to the module is
    checked the moment it is added.

    Also: that the history entry keeps the original and can be found by it, and
    that every privacy setting is off by default.

    Nothing here touches the real clipboard, opens a window, registers a hot key,
    or hooks a session or power event, and nothing is written outside the build
    folder. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
            .\run-checks.ps1 -Verbose     # print the passing cases too
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'tests\Islet.Modules.Clipboard.Tests.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

if ($VerbosePreference -eq 'Continue') { $env:ISLET_CHECKS_VERBOSE = '1' }

try {
    & $dotnet run --project $project -c Debug
    exit $LASTEXITCODE
}
finally {
    Remove-Item Env:\ISLET_CHECKS_VERBOSE -ErrorAction SilentlyContinue
}
