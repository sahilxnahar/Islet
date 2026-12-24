# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the things the island notices.

    What they cover is the decisions, which are the part of this that is wrong in
    ways nobody notices:

      - when a file counts as finished, including the Chromium rename, a file that
        grows for minutes, a stalled download whose size is not moving, a browser
        letting go of its handle between chunks, and every partial-download marker
        this module knows about;
      - when a device's battery is worth interrupting somebody about: once per
        discharge rather than once per poll, re-arming only on a real charge rather
        than on a reading wobbling around the threshold, and never for a device that
        has just been unplugged;
      - which notifications are new, what is said about them, and that nothing is said
        while Do Not Disturb is on, after it, or about an app that was left out;
      - when a calendar event happens: repeat rules, time zones, clock changes, and
        dates taken out of a series, moved or cancelled;
      - when a meeting is worth mentioning, and that it is only mentioned twice;
      - the settings round trip, including a folder that has been deleted since it
        was chosen.

    What they do NOT cover, because it cannot be covered without the machine:
    whether DEVPKEY_Device_BatteryLevel returns anything here. That was answered by
    running against the real device list, and the answer — along with the two other
    APIs that returned nothing — is in README.md beside this script.

    Nothing here opens a window, downloads anything, walks the device list, reads a
    real notification or a real calendar, writes to
    %APPDATA% or goes near the network. The only writes are into a throwaway folder
    under %TEMP%, which is deleted again. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.DynamicIsland.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
