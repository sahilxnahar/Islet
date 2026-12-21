# Reads the per-app audio override store from the user's own shell, outside any
# sandbox, so the probe's writes can be confirmed against the real HKCU hive.
$path = 'HKCU:\Software\Microsoft\Multimedia\Audio\DefaultEndpoint'
if (-not (Test-Path $path)) { Write-Output 'DefaultEndpoint key does not exist'; exit }
Get-ChildItem $path | ForEach-Object {
    Write-Output ('--- ' + $_.PSChildName)
    foreach ($n in $_.GetValueNames()) {
        $label = if ($n -eq '') { '(exe)' } else { $n }
        Write-Output ('    ' + $label + ' = ' + $_.GetValue($n))
    }
}
