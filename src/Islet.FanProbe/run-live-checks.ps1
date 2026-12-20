# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    The checks that need the real helper running, rather than its logic in a test
    harness: the named pipe, the lease, the restore point on a hard kill, and the
    recovery on the next start.

    This starts Islet.Sensors.exe --serve, so it RAISES A UAC PROMPT. It does not
    pass --allow-fan-control, so the controller decides and logs but sends no BIOS
    write — the point of this script is the watchdog and the crash recovery, both
    of which are firmware-independent.

    What it proves, in order:

      1. The pipe answers, and 'status' comes back.
      2. 'hold 30' takes control: the status says so and the restore point appears
         on disk, which is what a crash would leave behind.
      3. Killing the helper with Stop-Process -Force — the closest thing to a
         bugcheck that can be arranged on purpose — leaves the restore point in
         place, because no exit handler runs.
      4. Starting it again finds that restore point, hands the fans back, logs it,
         and clears the file.
      5. Left alone without renewal, the lease expires and control is dropped
         without anybody asking.

    Usage:  .\run-live-checks.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $root 'bin\Debug\net10.0-windows10.0.19041.0\Islet.Sensors.exe'
if (-not (Test-Path $exe)) { throw "Build it first: $exe is not there." }

$appData = Join-Path $env:APPDATA 'Islet'
$restoreFile = Join-Path $appData 'fan-restore.json'
$logFile = Join-Path $appData 'fan-control.log'

# Must match PipeNaming.cs: SHA-256 of the user name, first four bytes, hex.
$sha = [System.Security.Cryptography.SHA256]::Create()
$digest = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($env:USERNAME))
$pipeName = 'Islet.Sensors.' + (($digest[0..3] | ForEach-Object { $_.ToString('X2') }) -join '')

$script:passed = 0
$script:failed = 0

function Test-Claim([string]$What, $Ok, [string]$Detail) {
    $Ok = [bool]$Ok
    if ($Ok) {
        $script:passed++
        Write-Host "  ok    $What"
    } else {
        $script:failed++
        Write-Host "  FAIL  $What" -ForegroundColor Red
        if ($Detail) { Write-Host "          $Detail" -ForegroundColor Red }
    }
}

function Send-Request([string]$Request) {
    $pipe = New-Object System.IO.Pipes.NamedPipeClientStream '.', $pipeName, 'InOut'
    $noBom = New-Object System.Text.UTF8Encoding $false
    try {
        $pipe.Connect(3000)
        $writer = New-Object System.IO.StreamWriter($pipe, $noBom)
        $writer.AutoFlush = $true
        $reader = New-Object System.IO.StreamReader $pipe
        $writer.WriteLine($Request)
        return $reader.ReadLine()
    } finally {
        $pipe.Dispose()
    }
}

function Start-Helper {
    $p = Start-Process -FilePath $exe -ArgumentList '--serve', '0' -Verb RunAs -PassThru
    Start-Sleep -Seconds 4
    return $p
}

Write-Host 'Islet fan control — live checks'
Write-Host '==============================='
Write-Host ''
Write-Host "pipe: $pipeName"
Write-Host ''

# Start from a clean slate so that 'the restore point appeared' means something.
if (Test-Path $restoreFile) { Remove-Item $restoreFile -Force }

Write-Host 'The pipe and the lease'
Write-Host '----------------------'

$helper = Start-Helper
try {
    $status = Send-Request 'status' | ConvertFrom-Json
    Test-Claim 'the helper answers a status request' ($null -ne $status) 'no reply'
    Test-Claim 'it starts with the fans under BIOS control' (-not $status.holding) $status.reason

    $held = Send-Request 'hold 30' | ConvertFrom-Json
    Start-Sleep -Seconds 3
    $held = Send-Request 'status' | ConvertFrom-Json

    Test-Claim 'hold 30 takes control' ($held.holding) $held.reason
    Test-Claim 'and reports a level, not a percentage it made up' ($held.level -ge 20 -and $held.level -le 55) "level $($held.level)"
    Test-Claim 'the lease is counting down' ($held.leaseSecondsRemaining -gt 0 -and $held.leaseSecondsRemaining -le 15) "$($held.leaseSecondsRemaining) s"
    Test-Claim 'a temperature is being read' ($null -ne $held.gpuC -or $null -ne $held.cpuZoneC) 'both sensors were null'
    Test-Claim 'the restore point is on disk while holding' (Test-Path $restoreFile) $restoreFile

    Write-Host ''
    Write-Host 'The hard kill'
    Write-Host '-------------'

    # No exit handler gets to run. This is the case the restore point exists for.
    Start-Process -FilePath 'taskkill.exe' -ArgumentList '/F','/PID',$helper.Id -Verb RunAs -Wait
    Start-Sleep -Seconds 2

    Test-Claim 'a killed helper leaves the restore point behind' (Test-Path $restoreFile) 'it was cleared, which it should not have been'

    Write-Host ''
    Write-Host 'Recovery on the next start'
    Write-Host '--------------------------'

    $before = if (Test-Path $logFile) { (Get-Content $logFile).Count } else { 0 }

    $helper = Start-Helper
    Start-Sleep -Seconds 3

    Test-Claim 'the next start clears the restore point' (-not (Test-Path $restoreFile)) 'it is still there'

    $after = if (Test-Path $logFile) { Get-Content $logFile } else { @() }
    $recovered = $after | Select-Object -Skip $before | Where-Object { $_ -match 'did not shut down cleanly' }

    Test-Claim 'and says so in the log' ($null -ne $recovered) 'nothing was logged about the recovery'
    if ($recovered) { Write-Host "          $(@($recovered)[0])" }

    $fresh = Send-Request 'status' | ConvertFrom-Json
    Test-Claim 'and does not resume holding on its own' (-not $fresh.holding) $fresh.reason

    Write-Host ''
    Write-Host 'The lease expiring'
    Write-Host '------------------'

    Send-Request 'hold 30' | Out-Null
    Start-Sleep -Seconds 3
    $holding = Send-Request 'status' | ConvertFrom-Json
    Test-Claim 'holding again' ($holding.holding) $holding.reason

    # Say nothing for longer than the lease. 'status' does not renew it; only
    # 'hold' and 'max' do, which is the whole point.
    Write-Host '  ... saying nothing for 20 seconds ...'
    Start-Sleep -Seconds 20

    $expired = Send-Request 'status' | ConvertFrom-Json
    Test-Claim 'the lease expired on its own and the fans went back' (-not $expired.holding) $expired.reason
    Test-Claim 'and it says why' ($expired.reason -match 'stopped asking') $expired.reason
    Test-Claim 'the restore point is gone too' (-not (Test-Path $restoreFile)) 'still on disk'
}
finally {
    Start-Process -FilePath 'taskkill.exe' -ArgumentList '/F','/IM','Islet.Sensors.exe' -Verb RunAs -Wait
}

Write-Host ''
Write-Host "$script:passed passed, $script:failed failed."
exit $(if ($script:failed -eq 0) { 0 } else { 1 })
