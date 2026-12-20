# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the module's live checks.

    THIS MOVES REAL WINDOWS AND USES YOUR REAL MOUSE AND KEYBOARD. It opens
    Notepad and a File Explorer window, snaps each of them to every position,
    measures where they landed against the work area of the monitor they are on,
    and closes them again. It then opens two probe windows of its own and drives
    the switcher and the tab strip against those.

    While it runs it will, through SendInput:

      - press Ctrl+Alt+Left and Ctrl+Alt+Right;
      - register a shortcut of its own on the first free one of Ctrl+Alt+F9 to
        F12, press it, and put your shortcuts.json back the way it found it;
      - move the pointer and click, on a row of the switcher and on a tab of the
        strip. Every click re-checks immediately beforehand that the window it
        means to click is both in front and the window actually at that point,
        and skips the click rather than guessing if it is not.

    So do not type or use the mouse while it runs — it takes about two minutes.

    It ends one process: a probe it started itself. It never ends any other.

    None of this can be checked headlessly: the invisible resize border only has a
    size when DWM is composing one, the work area only shrinks when there is a task
    bar and an appbar in it, and a window only refuses to move when it is maximised.

    Usage:  .\run-checks.ps1
            .\run-checks.ps1 -Results C:\temp\snap.txt

    Note for Windows 11: Notepad keeps unsaved tabs in a session and restores them
    when it is launched, so a run can leave you with more Notepad windows than you
    started with. Nothing is typed into any of them and nothing is lost, but you
    may want to tidy up afterwards.
#>
[CmdletBinding()]
param(
    [string]$Results = (Join-Path $env:TEMP 'islet-snap-live.txt'),
    [string]$Shots = (Join-Path $env:TEMP 'islet-snap-shots')
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'harness\Islet.Modules.Snap.Harness.csproj'

# The .NET 10 SDK is installed per-user and is not on PATH.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

& $dotnet build $project -c Debug
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = Join-Path $root 'harness\bin\Debug\net10.0-windows10.0.19041.0\Islet.Modules.Snap.Harness.exe'
& $exe $Results $Shots
$code = $LASTEXITCODE


# The harness can exit without writing results at all — a build that produced no
# exe, a crash before the first check. Reading the file blindly then printed
# "Get-Content: cannot find path" as the last thing on screen, which buries the
# exit code that actually says what happened.
if (Test-Path $Results) {
    Get-Content $Results
} else {
    Write-Host "The harness wrote no results file. It exited with $code." -ForegroundColor Red
    Write-Host "Look above this line for the real failure; there is nothing to summarise."
}

# A running Islet with snap switched on owns the snap hot keys, watches the same
# desktop, and acts on the probe windows this harness opens — which shows up as
# a window measured at -32000,-32000 (minimised) in a check that was about
# placement, intermittently and never in the same place twice. It is not a
# regression in the module, and chasing it as one costs an hour.
$islet = @(Get-Process Islet -ErrorAction SilentlyContinue)
if ($islet.Count -gt 0) {
    Write-Host ""
    Write-Host "Note: Islet is running (pid $($islet[0].Id))." -ForegroundColor Yellow
    Write-Host "If its snap module is on, it owns the shortcuts and is acting on the same"
    Write-Host "windows as this harness. Intermittent failures showing a minimised window"
    Write-Host "(-32000,-32000) are that, not the module. Switch snap off in Islet, or"
    Write-Host "close it, for a clean run."
}

exit $code
