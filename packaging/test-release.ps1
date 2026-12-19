# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
.SYNOPSIS
    Builds two versions of Islet and a release that offers the newer one, on this
    machine, so the update path can be run end to end before anything is published.

.DESCRIPTION
    **This is test scaffolding, not part of a release.** Nothing it produces ships,
    nothing in the app knows it exists, and the only way the app ever reads what it
    writes is the ISLET_UPDATE_FEED environment variable, which is documented in
    Islet.Core\Updater.cs as a test seam and is restricted to local files and
    loopback for the reason given there.

    It exists because the alternative is worse. There is no published release of
    Islet, so until there is, the download-verify-swap-restart path has no way to
    run at all -- and an update mechanism whose first execution is on a stranger's
    machine is how installers brick machines. This builds the missing release.

    What it leaves behind, under -Root (%TEMP%\islet-update-test by default):

        install\                     a portable Islet at -FromVersion, to be updated
        appdata\Islet\               a private data folder for it, so the real
                                     %APPDATA%\Islet -- settings, replacement list,
                                     clipboard history, log -- is untouched and the
                                     user's modules are not started
        feed\Islet-<to>-win-x64.zip  the newer version, as publish.ps1 would build it
        feed\...zip.sha256           its checksum, in sha256sum format
        feed\latest.json             a GitHub release object pointing at those files

    Then either point the app at the file:

        $env:ISLET_UPDATE_FEED = "<root>\feed\latest.json"
        $env:ISLET_TEST_DATA   = "<root>\appdata\Islet"

    or serve the folder over loopback with -Serve, which exercises the HTTP path
    the real thing uses:

        pwsh -File packaging\test-release.ps1 -Serve

.PARAMETER FromVersion
    The version the copy under install\ reports. Default 0.1.0.

.PARAMETER ToVersion
    The version the release offers. Default 0.2.0.

.PARAMETER Serve
    Serve feed\ on http://127.0.0.1:<Port>/ and block until Ctrl-C. Without this the
    release is written as file:// URLs, which the app also accepts.

.PARAMETER Break
    Put a deliberately broken Islet.exe in the zip, to watch the swap helper roll
    back. The rest of the payload is real, so everything up to "start the new
    version" behaves exactly as it does in the working case.
#>

#requires -Version 7

[CmdletBinding()]
param(
    [string] $Root = (Join-Path $env:TEMP 'islet-update-test'),
    [string] $FromVersion = '0.1.0',
    [string] $ToVersion = '0.2.0',
    [int]    $Port = 8099,
    [switch] $Serve,
    [switch] $Break,
    [switch] $SkipBuild,
    [switch] $Installer
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$packaging = $PSScriptRoot
$repoRoot  = Split-Path -Parent $packaging
$appProj   = Join-Path $repoRoot 'src\Islet.App\Islet.App.csproj'
$probeProj = Join-Path $repoRoot 'src\Islet.FanProbe\Islet.FanProbe.csproj'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$install = Join-Path $Root 'install'
$appdata = Join-Path $Root 'appdata'
$feed    = Join-Path $Root 'feed'
$staging = Join-Path $Root 'build'

function Build-Islet {
    param([string] $Version, [string] $Into)

    Write-Host "Building Islet $Version into $Into ..." -ForegroundColor Cyan

    # Framework-dependent and no ReadyToRun, unlike a real release. A self-contained
    # publish is 211 MB and takes minutes; this is about 2 MB and takes seconds, and
    # every part of the update path this exercises -- the zip, the checksum, the
    # rename, the handshake -- is indifferent to which it is. The SDK is on this
    # machine by definition, since it just built the thing.
    $args = @(
        'publish', $appProj
        '-c', 'Debug'
        '--no-self-contained'
        '--nologo'
        '-v', 'quiet'
        "-p:Version=$Version"
        "-p:InformationalVersion=$Version"
        "-p:AssemblyVersion=$Version"
        "-p:FileVersion=$Version"
        '-o', $Into
    )

    & $dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $Version (exit $LASTEXITCODE)." }

    # Islet.App copies the sensor helper during Build rather than Publish, so a
    # publish on its own leaves it out. The real publish.ps1 has the same note.
    & $dotnet publish $probeProj -c Debug --no-self-contained --nologo -v quiet -o $Into
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for Islet.FanProbe (exit $LASTEXITCODE)." }
}

if (-not $SkipBuild) {
    foreach ($dir in @($install, $feed, $staging)) {
        if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    }

    New-Item -ItemType Directory -Force -Path $Root, $appdata, $feed | Out-Null

    Build-Islet -Version $FromVersion -Into $install
    Build-Islet -Version $ToVersion -Into $staging

    if ($Break) {
        # A text file with an .exe name. Windows refuses to start it, the new version
        # never reports in, and the swap helper has to notice and put the old one back.
        Write-Host 'Breaking the new Islet.exe on purpose.' -ForegroundColor Yellow
        Set-Content -Path (Join-Path $staging 'Islet.exe') -Value 'not an executable' -Encoding ascii
    }

    # Islet reads its settings from %APPDATA%\Islet. The test copy is pointed at a
    # private folder with ISLET_TEST_DATA -- setting APPDATA does not work, and was
    # tried first: GetFolderPath asks Windows for the known folder and ignores the
    # variable, so the first attempt at this started every one of the user's modules.
    # With it, nothing here touches the real settings, replacement list, clipboard
    # history or log, and the first-run welcome dialog, which would otherwise block
    # a headless run, is answered below.
    #
    # Every module is switched off. The update path does not involve any of them, and
    # a test run that puts an island and a menu bar on somebody's screen for two
    # minutes is a rude way to find that out.
    $isletData = Join-Path $appdata 'Islet'
    New-Item -ItemType Directory -Force -Path $isletData | Out-Null

    $modules = @{}
    foreach ($id in @('dynamic-island', 'menu-bar', 'mixer', 'game-mode', 'text-replace',
                      'clipboard', 'convert', 'quick-panel', 'palette', 'snap',
                      'tray-tidy', 'alerts', 'display')) {
        $modules[$id] = $false
    }

    @{
        hasSeenWelcome = $true
        checkForUpdates = $false   # the button is pressed by hand; no background check
        modules = $modules
    } | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $isletData 'settings.json') -Encoding utf8

    # ---------------------------------------------------------------------
    # The release itself: a zip, a .sha256 in the same format publish.ps1 writes,
    # and a GitHub release object with the same field names the real API uses.

    $zipName = "Islet-$ToVersion-win-x64.zip"
    $zipPath = Join-Path $feed $zipName
    Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zipPath -CompressionLevel Fastest

    $hash = (Get-FileHash -Algorithm SHA256 -Path $zipPath).Hash.ToUpperInvariant()
    Set-Content -Path "$zipPath.sha256" -Value "$hash  $zipName" -Encoding ascii -NoNewline

    Write-Host ("  {0}  {1:N1} MB  {2}" -f $zipName, ((Get-Item $zipPath).Length / 1MB), $hash) -ForegroundColor Green

    # ---------------------------------------------------------------------
    # The other half of the release: the installer, for the other of the two paths.
    #
    # The installed path is the one most people will be on and the one that cannot
    # be checked by reading code: whether Setup closes a running Islet, whether
    # /RELAUNCH actually relaunches, and whether an upgrade lands in the folder the
    # previous install chose are all facts about Inno Setup, not about this
    # repository.

    if ($Installer) {
        $iscc = @(
            (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source)
            (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
            (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
            (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
        ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

        if (-not $iscc) { throw 'Inno Setup 6 is not installed, so -Installer cannot build anything.' }

        $iss = Join-Path $packaging 'installer\Islet.iss'

        foreach ($pair in @(@{ Version = $FromVersion; Source = $install },
                            @{ Version = $ToVersion;  Source = $staging })) {
            Write-Host ("Building Islet-Setup-{0}.exe ..." -f $pair.Version)
            & $iscc "/Q" "/DAppVersion=$($pair.Version)" "/DSourceDir=$($pair.Source)" "/DOutputDir=$feed" $iss
            if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed for $($pair.Version) (exit $LASTEXITCODE)." }
        }

        $setupName = "Islet-Setup-$ToVersion.exe"
        $setupPath = Join-Path $feed $setupName
        $setupHash = (Get-FileHash -Algorithm SHA256 -Path $setupPath).Hash.ToUpperInvariant()
        Set-Content -Path "$setupPath.sha256" -Value "$setupHash  $setupName" -Encoding ascii -NoNewline

        Write-Host ("  {0}  {1:N1} MB  {2}" -f $setupName, ((Get-Item $setupPath).Length / 1MB), $setupHash) -ForegroundColor Green
    }

    Remove-Item -Recurse -Force $staging
}

$zipName = "Islet-$ToVersion-win-x64.zip"
$zipPath = Join-Path $feed $zipName

function Write-Feed {
    param([string] $BaseUrl)

    $release = [ordered]@{
        tag_name   = "v$ToVersion"
        name       = "Islet $ToVersion"
        draft      = $false
        prerelease = $false
        html_url   = "$BaseUrl/notes.html"
        body       = "A test release built by packaging\test-release.ps1. It is not a real release."
        assets     = @(
            [ordered]@{ name = $zipName;          browser_download_url = "$BaseUrl/$zipName" }
            [ordered]@{ name = "$zipName.sha256"; browser_download_url = "$BaseUrl/$zipName.sha256" }
        )
    }

    # A real release carries both. Listing the installer only when it was built keeps
    # the zip-only run honest: Updater would otherwise offer an installed copy a file
    # the feed does not have.
    $setupName = "Islet-Setup-$ToVersion.exe"
    if (Test-Path (Join-Path $feed $setupName)) {
        $release.assets += [ordered]@{ name = $setupName; browser_download_url = "$BaseUrl/$setupName" }
        $release.assets += [ordered]@{ name = "$setupName.sha256"; browser_download_url = "$BaseUrl/$setupName.sha256" }
    }

    $json = $release | ConvertTo-Json -Depth 5
    Set-Content -Path (Join-Path $feed 'latest.json') -Value $json -Encoding utf8
    return $json
}

if (-not $Serve) {
    $base = 'file:///' + ($feed -replace '\\', '/')
    Write-Feed -BaseUrl $base | Out-Null

    Write-Host ''
    Write-Host 'Ready. To run the update by hand:' -ForegroundColor Cyan
    Write-Host ''
    Write-Host ('  $env:ISLET_UPDATE_FEED = "{0}"' -f (Join-Path $feed 'latest.json'))
    Write-Host ('  $env:ISLET_TEST_DATA   = "{0}"' -f (Join-Path $appdata 'Islet'))
    Write-Host ('  & "{0}"' -f (Join-Path $install 'Islet.exe'))
    Write-Host ''
    Write-Host '  then: General -> Check for updates now -> Download and install -> Restart to finish'
    Write-Host ''
    return
}

# -------------------------------------------------------------------------
# Serving it over loopback.
#
# HttpListener rather than a dependency: it is in the framework, it binds to
# 127.0.0.1 without an administrator-registered URL reservation, and it is about
# twenty lines. The point is to exercise the same HttpClient path a real release
# takes -- content length, streaming, a separate request for the .sha256 -- rather
# than the file:// shortcut.

$base = "http://127.0.0.1:$Port"
Write-Feed -BaseUrl $base | Out-Null

$listener = [System.Net.HttpListener]::new()
$listener.Prefixes.Add("$base/")
$listener.Start()

Write-Host ''
Write-Host "Serving $feed at $base/" -ForegroundColor Cyan
Write-Host ''
Write-Host ('  $env:ISLET_UPDATE_FEED = "{0}/latest.json"' -f $base)
Write-Host ('  $env:ISLET_TEST_DATA   = "{0}"' -f (Join-Path $appdata 'Islet'))
Write-Host ('  & "{0}"' -f (Join-Path $install 'Islet.exe'))
Write-Host ''
Write-Host 'Ctrl-C to stop.' -ForegroundColor Yellow

try {
    while ($listener.IsListening) {
        $context = $listener.GetContext()
        $name = [System.IO.Path]::GetFileName($context.Request.Url.LocalPath)
        $path = Join-Path $feed $name

        if ($name -and (Test-Path -LiteralPath $path -PathType Leaf)) {
            $bytes = [System.IO.File]::ReadAllBytes($path)
            $context.Response.ContentType = if ($name.EndsWith('.json')) { 'application/json' } else { 'application/octet-stream' }
            $context.Response.ContentLength64 = $bytes.Length
            $context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
            Write-Host ("  200  {0}  ({1:N0} bytes)" -f $name, $bytes.Length)
        } else {
            $context.Response.StatusCode = 404
            Write-Host ("  404  {0}" -f $name) -ForegroundColor Yellow
        }

        $context.Response.Close()
    }
} finally {
    $listener.Stop()
    $listener.Close()
}
