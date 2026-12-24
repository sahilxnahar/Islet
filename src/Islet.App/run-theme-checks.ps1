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

# The type scale and the spacing steps exist twice: as resources in Theme.xaml, for
# XAML, and as constants in Islet.Core/TypeScale.cs, for the views built in code.
# One of them being edited alone is how an app ends up with two scales, so compare.
$theme = Join-Path $root 'Theme.xaml'
$scale = Join-Path (Split-Path -Parent $root) 'Islet.Core\TypeScale.cs'

if ((Test-Path -LiteralPath $theme) -and (Test-Path -LiteralPath $scale)) {
    $fromXaml = [ordered]@{}
    foreach ($m in [regex]::Matches((Get-Content -LiteralPath $theme -Raw),
                                    '<system:Double x:Key="(Type|Space)([A-Za-z]+)">([\d.]+)</system:Double>')) {
        $fromXaml["$($m.Groups[1].Value).$($m.Groups[2].Value)"] = $m.Groups[3].Value
    }

    $fromCode = [ordered]@{}
    $owner = $null
    foreach ($line in Get-Content -LiteralPath $scale) {
        if ($line -match '^\s*public static class (TypeScale|Space)\b') {
            $owner = if ($Matches[1] -eq 'TypeScale') { 'Type' } else { 'Space' }
        }
        if ($owner -and $line -match '^\s*public const double ([A-Za-z]+) = ([\d.]+);') {
            $fromCode["$owner.$($Matches[1])"] = $Matches[2]
        }
    }

    Write-Host ("  {0,-13} {1} steps" -f 'Scale', $fromXaml.Count)

    foreach ($key in $fromXaml.Keys) {
        if (-not $fromCode.Contains($key)) {
            Fail "TypeScale.cs is missing '$key', which Theme.xaml defines as $($fromXaml[$key])"
        }
        elseif ([double] $fromCode[$key] -ne [double] $fromXaml[$key]) {
            Fail ("'$key' is {0} in TypeScale.cs and {1} in Theme.xaml" -f $fromCode[$key], $fromXaml[$key])
        }
    }
    foreach ($key in $fromCode.Keys) {
        if (-not $fromXaml.Contains($key)) {
            Fail "TypeScale.cs defines '$key', which Theme.xaml does not"
        }
    }
}
else {
    Fail 'Theme.xaml or Islet.Core\TypeScale.cs is missing; the scale cannot be compared'
}

# A screen reader presses a tick box or a switch through UI Automation, which changes
# IsChecked and never raises Click. A switch wired to Click looks switched under
# Narrator and does nothing, and twenty-nine of them did. Checked and Unchecked are
# raised however it was pressed.
$wired = 0
$sources = Get-ChildItem -LiteralPath (Split-Path -Parent $root) -Recurse -Filter *.cs |
    Where-Object { $_.FullName -notmatch '[\\/](obj|bin|tests|update-tests|harness|probe)[\\/]' }
foreach ($file in $sources) {
    $code = Get-Content -LiteralPath $file.FullName -Raw
    if (-not $code) { continue }

    # Log.Directory is the one place that says where Islet keeps things. A settings
    # file that works it out for itself ignores the throwaway folder the checks use,
    # and writes over the settings of whoever is running them. Eleven modules did.
    if ($file.Name -ne 'Log.cs' -and $file.FullName -notmatch 'FanProbe' -and
        $code -match 'SpecialFolder\.ApplicationData\)\s*,\s*"Islet"') {
        Fail "$($file.Name): builds the settings folder by hand; use Log.Directory"
    }

    $names = @{}

    $page = $file.FullName -replace '\.cs$', ''
    if ($page -like '*.xaml' -and (Test-Path -LiteralPath $page)) {
        $markup = Get-Content -LiteralPath $page -Raw
        foreach ($m in [regex]::Matches($markup, '<(CheckBox|ToggleButton)\b[^>]*>')) {
            if ($m.Value -match 'x:Name="(\w+)"') { $names[$Matches[1]] = $true }
            if ($m.Value -match '\sClick="') { Fail "$(Split-Path -Leaf $page): a switch uses Click, which a screen reader does not raise" }
        }
    }
    foreach ($m in [regex]::Matches($code, '(\w+)\s*=\s*new (CheckBox|ToggleButton)\b')) { $names[$m.Groups[1].Value] = $true }
    foreach ($m in [regex]::Matches($code, '\b(?:CheckBox|ToggleButton) (\w+)\s*[;=]')) { $names[$m.Groups[1].Value] = $true }
    foreach ($m in [regex]::Matches($code, 'foreach \(var (\w+) in new[^{]*\{([^}]*)\}')) {
        foreach ($item in $m.Groups[2].Value -split '[,\s]+') { if ($item -and $names[$item]) { $names[$m.Groups[1].Value] = $true } }
    }
    $wired += $names.Count

    foreach ($m in [regex]::Matches($code, '\b(\w+)\.Click\s*\+=')) {
        if ($names[$m.Groups[1].Value]) {
            Fail "$($file.Name): $($m.Groups[1].Value) uses Click, which a screen reader does not raise; use Checked and Unchecked"
        }
    }
}
Write-Host ("  {0,-13} {1} looked at" -f 'Switches', $wired)

Write-Host ''
if ($failed -eq 0) {
    Write-Host "  All palette checks passed." -ForegroundColor Green
    exit 0
}

Write-Host "  $failed palette check(s) failed." -ForegroundColor Red
exit 1
