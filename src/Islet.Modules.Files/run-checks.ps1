# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the checks for the Files module: renaming, photo dates, duplicates
    and who has a file open.

    They work on real files, all of them made for the run in folders of their own under
    TEMP and removed again. Nothing looks at any other file. The programs that hold files
    open, and the ones asked to close, are this program started again, with their window
    off the screen and no keyboard or mouse involved. Safe to run while Islet is live.

    -Live adds two things that leave the folder: two small text files go to the real
    Recycle Bin and stay there, and a temporary folder is registered with Windows as a
    cloud folder for a moment.

    Usage:  .\run-checks.ps1  [-Live]
#>

param([switch] $Live)

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$tests = Join-Path $PSScriptRoot 'tests'
& $dotnet build (Join-Path $tests 'Islet.Modules.Files.Tests.csproj') -c Release --nologo -m:2 -v:q
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$program = Get-ChildItem (Join-Path $tests 'bin\Release') -Recurse -Filter 'Islet.Modules.Files.Tests.exe' |
    Sort-Object LastWriteTime | Select-Object -Last 1
if (-not $program) { throw 'The checks were not built.' }

$parts = @('rename', 'photo', 'duplicates', 'in-use')
if ($Live) { $parts += 'live' }

# Side by side: they share nothing, and most of their time is spent waiting for the disk.
$running = foreach ($part in $parts) {
    $out = Join-Path ([IO.Path]::GetTempPath()) "islet-files-$part-$PID.txt"
    [pscustomobject]@{
        Out     = $out
        Process = Start-Process $program.FullName $part -PassThru -NoNewWindow -RedirectStandardOutput $out -RedirectStandardError "$out.err"
    }
}

# Asked for now, or the exit code is lost when the program ends.
foreach ($run in $running) { $null = $run.Process.Handle }

$failed = $false
foreach ($run in $running) {
    if (-not $run.Process.WaitForExit(300000)) { $run.Process.Kill(); $run.Process.WaitForExit() }
    Get-Content $run.Out, "$($run.Out).err" -Encoding utf8
    if ($run.Process.ExitCode -ne 0) { $failed = $true }
    Remove-Item $run.Out, "$($run.Out).err" -ErrorAction SilentlyContinue
}

if (-not $Live) { "(Not run without -Live: a real trip to the Recycle Bin, and a real file that is only in the cloud.)" }

if ($failed) { 'SOME CHECKS FAILED.'; exit 1 }
'Every part passed.'
exit 0
