# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs every fan-control check that can be made without touching
    firmware — which, as it turns out, is every check that matters.

    What is covered:

      the write allowlist      all 256 opcodes swept; everything outside the two
                               permitted writes must be refused before any WMI
                               connection is opened. 0x32 set fan table, 0x29 set
                               CPU power and 0x1A set fan mode are each named
                               separately, as is 0x2D — the READ — being refused
                               as a write, and 0x2E — the write — refused as a read.
      write payloads           three, five and zero-byte payloads are refused, so
                               the firmware is never handed a short buffer.
      percentage conversion    0, 1, 99 and 100 %, plus every value in between,
                               plus negatives and absurdities arriving down a pipe.
      the temperature override at the limit and above it, on either sensor, with
                               the latch and the hysteresis, and with max fans on —
                               which it still beats.
      the watchdog             a lease that is live, a lease expiring on the exact
                               tick, and a lease long gone.
      the floor at load        a request raised to what the firmware was observed
                               doing, and never lowered by a cooler reading.
      sleep and blindness      a tick that overran, and having no temperature at all.
      the restore point        written, read back, cleared — and the simulated
                               crash: a restore point left on disk with no clean
                               exit, including a half-written one.

    Nothing here is elevated and nothing here sends a BIOS command. Several checks
    deliberately CALL BiosCalls.Write, but only with opcodes the allowlist refuses,
    where the throw happens before any WMI connection exists. The runner is a plain
    console app without the helper's manifest, so it could not reach HP's classes
    even if it tried.

    The only writes to disk are into a throwaway folder under %TEMP%, which is
    deleted again. Safe to run while Islet is live.

    Usage:  .\run-checks.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'tests\Islet.FanProbe.Tests.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

& $dotnet run --project $project -c Debug

exit $LASTEXITCODE
