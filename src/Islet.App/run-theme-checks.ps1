# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.
#
# Checks the three palettes against each other.
#
# Theme.Dark.xaml, Theme.Light.xaml and Theme.HighContrast.xaml are swapped for one
# another at runtime, which only works while all three define the same keys with the
# same kinds of value. A key present in two of them and missing from the third is not
# a crash and not a warning: WPF resolves a DynamicResource it cannot find to nothing
# and carries on, so the symptom is invisible text somewhere nobody looked, in the
# palette nobody tests, which is the high contrast one.
#
# This is deliberately text analysis rather than a loaded dictionary. It needs no
# build, no display and no WPF, so it can run anywhere and costs a second.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$palettes = @{
    Dark         = Join-Path $root 'Theme.Dark.xaml'
    Light        = Join-Path $root 'Theme.Light.xaml'
    HighContrast = Join-Path $root 'Theme.HighContrast.xaml'
}

$failed = 0
function Fail([string] $Message) {
    Write-Host "  FAIL  $Message" -ForegroundColor Red
    $script:failed++
}

# Key -> element kind, e.g. "Accent" -> "SolidColorBrush".
function Read-Palette([string] $Path) {
    $map = [ordered]@{}
    foreach ($line in Get-Content -LiteralPath $Path) {
        if ($line -match '<\s*([A-Za-z:]+)[^>]*x:Key="([A-Za-z]+)"') {
            $kind = $Matches[1]
            # x:Static stands in for a literal Color; both are a Color to a consumer.
            if ($kind -eq 'x:Static') { $kind = 'Color' }
            $map[$Matches[2]] = $kind
        }
    }
    return $map
}

$read = @{}
foreach ($name in $palettes.Keys) {
    if (-not (Test-Path -LiteralPath $palettes[$name])) {
        Fail "$name palette is missing: $($palettes[$name])"
        continue
    }
    $read[$name] = Read-Palette $palettes[$name]
    Write-Host ("  {0,-13} {1} keys" -f $name, $read[$name].Count)
}

if ($failed -eq 0) {
    $reference = $read['Dark']

    foreach ($name in @('Light', 'HighContrast')) {
        $other = $read[$name]

        foreach ($key in $reference.Keys) {
            if (-not $other.Contains($key)) {
                Fail "$name is missing '$key', which Dark defines"
                continue
            }
            if ($other[$key] -ne $reference[$key]) {
                Fail ("$name defines '$key' as {0}; Dark has {1}" -f $other[$key], $reference[$key])
            }
        }

        foreach ($key in $other.Keys) {
            if (-not $reference.Contains($key)) {
                Fail "$name defines '$key', which Dark does not"
            }
        }
    }
}

# A reference to a palette key that no palette defines resolves to nothing, silently.
$src = Split-Path -Parent $root
$defined = [System.Collections.Generic.HashSet[string]]::new()
foreach ($file in Get-ChildItem -LiteralPath $src -Recurse -Filter *.xaml |
                  Where-Object { $_.FullName -notmatch '\\obj\\|\\bin\\' }) {
    foreach ($m in [regex]::Matches((Get-Content -LiteralPath $file.FullName -Raw), 'x:Key="([A-Za-z.]+)"')) {
        [void]$defined.Add($m.Groups[1].Value)
    }
}

$dangling = [ordered]@{}
foreach ($file in Get-ChildItem -LiteralPath $src -Recurse -Filter *.xaml |
                  Where-Object { $_.FullName -notmatch '\\obj\\|\\bin\\' }) {
    $text = Get-Content -LiteralPath $file.FullName -Raw
    foreach ($m in [regex]::Matches($text, '\{(?:Dynamic|Static)Resource\s+([A-Za-z.]+)\s*\}')) {
        $key = $m.Groups[1].Value
        if (-not $defined.Contains($key)) {
            $dangling[$key] = $file.Name
        }
    }
}

foreach ($key in $dangling.Keys) {
    Fail "nothing defines '$key', referenced in $($dangling[$key])"
}

Write-Host ''
if ($failed -eq 0) {
    Write-Host "  All palette checks passed." -ForegroundColor Green
    exit 0
}

Write-Host "  $failed palette check(s) failed." -ForegroundColor Red
exit 1
