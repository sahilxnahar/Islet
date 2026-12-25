# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
.SYNOPSIS
    Builds everything a release of Islet consists of: the program, a portable zip,
    the installer, and the checksums the winget manifest needs.

.DESCRIPTION
    One command, so that cutting a release is not a sequence of steps somebody has
    to remember correctly at eleven at night.

        pwsh -File packaging\publish.ps1

    leaves you with

        packaging\out\Islet-<version>-win-x64\      the program
        packaging\dist\Islet-<version>-win-x64.zip  the portable download
        packaging\dist\Islet-Setup-<version>.exe    the installer
        packaging\dist\*.sha256                     checksums for both
        packaging\dist\release.md                   the numbers to paste

    Why these publish settings and not others — with the sizes and start times
    actually measured on this project — is in packaging\README.md under
    "Choosing the publish profile". The short version: self-contained so that it
    runs on a machine with no .NET and no administrator to install one;
    ReadyToRun because a tray app's whole job is to already be there; not
    single-file because single-file makes the release bigger and slower here, not
    smaller and faster; and not trimmed because the SDK refuses to trim a Windows
    Forms application at all, which this is.

.PARAMETER Version
    Overrides the version. The default is read from Directory.Build.props, which is
    the one place a version should ever be written.

.PARAMETER SkipInstaller
    Build the program and the zip but not the installer. Useful when Inno Setup is
    not installed, which it is not on a plain machine.

.PARAMETER StampManifests
    Rewrite packaging\winget\*.installer.yaml with this build's version, release URL
    and SHA-256. Run this after you have tagged, so the URL it writes is real.

.PARAMETER Repository
    The GitHub "owner/name" the release will live under. It is written into the
    winget manifest URLs and nothing else; the app reads its own copy from
    Updater.Repository.
#>

#requires -Version 7

[CmdletBinding()]
param(
    [string] $Version,
    [string] $Configuration = 'Release',
    [string] $RuntimeIdentifier = 'win-x64',
    [string] $Repository = 'sahilxnahar/Islet',
    [switch] $SkipInstaller,
    [switch] $StampManifests,
    [switch] $FrameworkDependent
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$packaging = $PSScriptRoot
$repoRoot  = Split-Path -Parent $packaging
$appProj   = Join-Path $repoRoot 'src\Islet.App\Islet.App.csproj'
$probeProj = Join-Path $repoRoot 'src\Islet.FanProbe\Islet.FanProbe.csproj'
$issFile   = Join-Path $packaging 'installer\Islet.iss'

# --------------------------------------------------------------------------
# The SDK.
#
# dotnet is not necessarily on PATH -- a user-scope .NET install puts it under
# %LOCALAPPDATA%, which nothing adds to PATH.
#
# Finding dotnet.exe is not enough, and assuming it is wastes a confusing minute:
# a machine can have the runtime in C:\Program Files\dotnet (on PATH, no SDK) and
# the SDK in %LOCALAPPDATA%\Microsoft\dotnet (off PATH), and the first one found
# answers "publish" with "No .NET SDKs were found". So ask each candidate whether
# it actually has an SDK and take the first that says yes.

function Resolve-Dotnet {
    $candidates = @(
        (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source)
        (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe')
        (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
        (Join-Path ${env:ProgramFiles(x86)} 'dotnet\dotnet.exe')
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique

    foreach ($candidate in $candidates) {
        $sdks = & $candidate --list-sdks 2>$null
        if ($LASTEXITCODE -eq 0 -and $sdks) { return $candidate }
    }

    if ($candidates) {
        throw ("Found dotnet at '{0}' but no .NET SDK is installed there. " -f $candidates[0]) +
              'Install the .NET 10 SDK: https://aka.ms/dotnet/download'
    }

    throw 'Could not find dotnet. Install the .NET 10 SDK, or put dotnet on PATH.'
}

$dotnet = Resolve-Dotnet

# --------------------------------------------------------------------------
# The version.
#
# Directory.Build.props owns it. Reading it here rather than taking it as an
# argument means the installer, the zip name, the winget manifest and the assembly
# can never disagree about what is being released.

if (-not $Version) {
    $props = Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw
    if ($props -notmatch '<Version>\s*([0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)\s*</Version>') {
        throw 'Could not read <Version> from Directory.Build.props. Pass -Version instead.'
    }
    $Version = $Matches[1]
}

$stem      = "Islet-$Version-$RuntimeIdentifier"
$outDir    = Join-Path $packaging "out\$stem"
$distDir   = Join-Path $packaging 'dist'

Write-Host ''
Write-Host "Islet $Version  ($Configuration, $RuntimeIdentifier)" -ForegroundColor Cyan
Write-Host ("-" * 60)

foreach ($dir in @($outDir, $distDir)) {
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}

# --------------------------------------------------------------------------
# The publish profile itself.
#
# PublishSingleFile is deliberately absent. It looks like the obvious choice for a
# tray app and it is the wrong one here, for a reason specific to this repository:
# Islet ships three executables: Islet.exe, the elevated sensor helper Islet.Sensors.exe,
# and dictation's Islet.Dictation.exe. Side by side in one folder they share a single copy
# of the .NET runtime. Published as single files they get one each, and the release
# grows by about 90 MB to buy nothing -- the user sees one setup.exe either way,
# because that is what an installer is for.
#
# PublishTrimmed is absent because the SDK rejects it outright: NETSDK1175, "Windows
# Forms is not supported or recommended with trimming enabled". Islet references
# WinForms for NotifyIcon. Forcing it through with the private escape-hatch
# properties produces a build that is barely smaller and is unsupported by both the
# WPF and WinForms teams; see packaging\README.md.

$publishArgs = @(
    'publish'
    '-c', $Configuration
    '-r', $RuntimeIdentifier
    '--nologo'
    '-v', 'minimal'
    '-p:PublishReadyToRun=true'

    # One project at a time. Islet.Dictation is reached twice, from Islet.App and from its
    # module, with different settings and the same obj folder, and side by side the two
    # compilers stop each other: CS2012, the file is being used by another process.
    '-m:1'

    # Stops the build stamping a different informational version than the one being
    # shipped, which otherwise shows up in the About box as "0.1.0+<commit sha>".
    "-p:Version=$Version"
    "-p:InformationalVersion=$Version"
)

if ($FrameworkDependent) {
    $publishArgs += '--no-self-contained'
    Write-Host 'Framework-dependent: this build needs the .NET Desktop Runtime installed.' -ForegroundColor Yellow
} else {
    $publishArgs += '--self-contained'
}

Write-Host 'Publishing Islet.exe ...'
& $dotnet @publishArgs $appProj -o $outDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for Islet.App (exit $LASTEXITCODE)." }

# The sensor helper, into the same folder.
#
# Islet.App.csproj copies this during Build, not Publish, and its copy target globs
# a path with no runtime identifier in it -- so a RID-specific publish silently
# produces a release with no Islet.Sensors.exe in it, and fan and temperature
# readings fail at runtime with "Islet.Sensors.exe is not next to Islet.exe."
# Publishing it explicitly here is what makes the release complete.
Write-Host 'Publishing Islet.Sensors.exe ...'
& $dotnet @publishArgs $probeProj -o $outDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for Islet.FanProbe (exit $LASTEXITCODE)." }

$exePath = Join-Path $outDir 'Islet.exe'
if (-not (Test-Path $exePath)) { throw "Publish finished but produced no Islet.exe in $outDir." }
if (-not (Test-Path (Join-Path $outDir 'Islet.Sensors.exe'))) {
    throw "Publish finished but produced no Islet.Sensors.exe in $outDir."
}

# Dictation's speech process. It comes along with the app's own publish, by reference, so
# nothing above asks for it by name, and nothing would say so if that ever stopped.
if (-not (Test-Path (Join-Path $outDir 'Islet.Dictation.exe'))) {
    throw "Publish finished but produced no Islet.Dictation.exe in $outDir."
}

$payload = Get-ChildItem -Recurse -File $outDir
$payloadBytes = ($payload | Measure-Object -Property Length -Sum).Sum
Write-Host ("  {0} files, {1:N1} MB" -f $payload.Count, ($payloadBytes / 1MB)) -ForegroundColor Green

# --------------------------------------------------------------------------
# The portable zip, for people who would rather not run an installer.

$zipPath = Join-Path $distDir "$stem.zip"
Write-Host 'Compressing the portable zip ...'
Compress-Archive -Path (Join-Path $outDir '*') -DestinationPath $zipPath -CompressionLevel Optimal
Write-Host ("  {0:N1} MB" -f ((Get-Item $zipPath).Length / 1MB)) -ForegroundColor Green

# --------------------------------------------------------------------------
# The installer.

function Resolve-Iscc {
    $candidates = @(
        (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source)
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }
    return $null
}

$setupPath = $null

if ($SkipInstaller) {
    Write-Host 'Skipping the installer (-SkipInstaller).' -ForegroundColor Yellow
} else {
    $iscc = Resolve-Iscc
    if (-not $iscc) {
        Write-Host ''
        Write-Host 'Inno Setup 6 is not installed, so no installer was built.' -ForegroundColor Yellow
        Write-Host '  winget install --id JRSoftware.InnoSetup --scope user' -ForegroundColor Yellow
        Write-Host '  (or https://jrsoftware.org/isdl.php -- the installer offers a' -ForegroundColor Yellow
        Write-Host '   per-user install, so this needs no administrator either.)' -ForegroundColor Yellow
    } else {
        Write-Host 'Building the installer ...'
        & $iscc "/DAppVersion=$Version" "/DSourceDir=$outDir" "/DOutputDir=$distDir" $issFile
        if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed (exit $LASTEXITCODE)." }

        $setupPath = Join-Path $distDir "Islet-Setup-$Version.exe"
        if (-not (Test-Path $setupPath)) { throw "Inno Setup reported success but produced no $setupPath." }
        Write-Host ("  {0:N1} MB" -f ((Get-Item $setupPath).Length / 1MB)) -ForegroundColor Green
    }
}

# --------------------------------------------------------------------------
# Checksums.
#
# Two jobs. The .sha256 beside each download is what a careful person checks by
# hand, and what the app's own updater fetches before it runs anything it
# downloaded. The hash printed at the end is what goes into the winget manifest.

function Write-Checksum {
    param([string] $Path)

    $hash = (Get-FileHash -Algorithm SHA256 -Path $Path).Hash.ToUpperInvariant()
    $name = Split-Path -Leaf $Path

    # "<hash>  <filename>", the format sha256sum reads, so that
    # `sha256sum -c Islet-Setup-0.1.0.exe.sha256` works as people expect.
    Set-Content -Path "$Path.sha256" -Value "$hash  $name" -Encoding ascii -NoNewline
    return $hash
}

$zipHash   = Write-Checksum $zipPath
$setupHash = if ($setupPath) { Write-Checksum $setupPath } else { $null }

# --------------------------------------------------------------------------
# Stamping the winget manifest.

if ($StampManifests) {
    if (-not $setupHash) {
        Write-Host 'Nothing to stamp: no installer was built.' -ForegroundColor Yellow
    } else {
        $manifestDir = Join-Path $packaging 'winget'
        $installerUrl = "https://github.com/$Repository/releases/download/v$Version/Islet-Setup-$Version.exe"

        foreach ($manifest in Get-ChildItem -Path $manifestDir -Filter '*.yaml') {
            $text = Get-Content $manifest.FullName -Raw
            $text = $text -replace '(?m)^PackageVersion:.*$', "PackageVersion: $Version"
            $text = $text -replace '(?m)^(\s*)InstallerUrl:.*$', "`${1}InstallerUrl: $installerUrl"
            $text = $text -replace '(?m)^(\s*)InstallerSha256:.*$', "`${1}InstallerSha256: $setupHash"
            $text = $text -replace '(?m)^(\s*)ReleaseDate:.*$', ("`${1}ReleaseDate: " + (Get-Date -Format 'yyyy-MM-dd'))
            Set-Content -Path $manifest.FullName -Value $text -NoNewline
        }

        Write-Host "Stamped packaging\winget\*.yaml for $Version." -ForegroundColor Green

        if (Get-Command winget -ErrorAction SilentlyContinue) {
            winget validate --manifest $manifestDir
        }
    }
}

# --------------------------------------------------------------------------
# What to do with all this.

$notes = @()
$notes += "# Islet $Version"
$notes += ''
$notes += '| File | Size | SHA-256 |'
$notes += '|---|---|---|'
$notes += ('| `{0}` | {1:N1} MB | `{2}` |' -f (Split-Path -Leaf $zipPath), ((Get-Item $zipPath).Length / 1MB), $zipHash)
if ($setupPath) {
    $notes += ('| `{0}` | {1:N1} MB | `{2}` |' -f (Split-Path -Leaf $setupPath), ((Get-Item $setupPath).Length / 1MB), $setupHash)
}
$notes += ''
# No winget line here. It used to print `winget install --id SahilNahar.Islet`,
# which is a command that fails: the manifest is step 6 of packaging/README.md's
# checklist, it has never been submitted, and `winget search` finds nothing. A
# release page is the first thing a stranger sees, and the worst thing on it is
# an install command that does not work. Put the line back when the manifest is
# actually in winget-pkgs, not before.
$notes += 'Take `Islet-Setup-<version>.exe` unless you specifically want the portable zip; they contain the same program. Both are per-user: no administrator rights, and nothing is written outside your own profile.'
$notes += ''
$notes += 'The downloads are not code-signed, so Windows warns about an unknown publisher the first time — **More info**, then **Run anyway**. The hashes above, and the `.sha256` beside each file, are there so you can check what you got.'

$notesPath = Join-Path $distDir 'release.md'
Set-Content -Path $notesPath -Value ($notes -join "`n")

Write-Host ''
Write-Host 'Done.' -ForegroundColor Cyan
Write-Host "  payload   $outDir"
Write-Host "  zip       $zipPath"
if ($setupPath) { Write-Host "  installer $setupPath" }
Write-Host "  notes     $notesPath"
Write-Host ''
if ($setupHash) { Write-Host "  installer SHA-256  $setupHash" }
Write-Host "  zip       SHA-256  $zipHash"
Write-Host ''
Write-Host 'Next: tag v' -NoNewline; Write-Host $Version -NoNewline
Write-Host ', upload dist\* to the GitHub release, then re-run with -StampManifests.'
