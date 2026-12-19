# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
.SYNOPSIS
    Draws packaging\Islet.ico: the tray pill, at the five sizes Windows asks for.

.DESCRIPTION
    Islet has no icon file in the repository. TrayIcon.CreateIcon draws the
    notification-area icon in code so that it always matches the current small-icon
    metric, which is the right call for the tray and the wrong one everywhere else:
    a Start Menu shortcut, an Add/Remove Programs entry and the setup executable all
    need a real .ico on disk.

    This script is that icon's source. It mirrors the geometry and the gradient of
    TrayIcon.CreateIcon, so the thing in the Start Menu is the thing in the tray.

    The output is committed, so a release does not depend on running this. Re-run it
    only if TrayIcon.CreateIcon changes:

        powershell.exe -NoProfile -ExecutionPolicy Bypass -File packaging\make-icon.ps1

    Windows PowerShell 5.1 on purpose, not pwsh: System.Drawing is in the .NET
    Framework that 5.1 runs on and is present on every Windows machine, whereas
    pwsh would need the System.Drawing.Common package restored first.
#>

[CmdletBinding()]
param(
    # Resolved below rather than here: Windows PowerShell 5.1 leaves $PSScriptRoot
    # empty while it is binding parameter defaults.
    [string] $OutputPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $PSCommandPath }
    $OutputPath = Join-Path $here 'Islet.ico'
}

Add-Type -AssemblyName System.Drawing

# 256 is what File Explorer's extra-large view and the Start Menu want; 16 is the
# title bar and the ARP list. The ones between stop Windows scaling 256 down badly.
$sizes = @(16, 20, 24, 32, 48, 64, 128, 256)

function New-PillBitmap {
    param([int] $Size)

    $bitmap = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear([System.Drawing.Color]::Transparent)

        # Same proportions as TrayIcon.CreateIcon.
        $height = [Math]::Max(4, [int][Math]::Round($Size * 0.42))
        $width  = [Math]::Max(8, [int][Math]::Round($Size * 0.86))
        $x = ($Size - $width) / 2.0
        $y = ($Size - $height) / 2.0
        $radius = $height / 2.0

        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        try {
            $path.AddArc($x, $y, $radius * 2, $height, 90, 180)
            $path.AddArc($x + $width - $radius * 2, $y, $radius * 2, $height, 270, 180)
            $path.CloseFigure()

            # sky-300 to violet-400, the same two stops the tray icon uses.
            $from = New-Object System.Drawing.PointF($x, $y)
            $to   = New-Object System.Drawing.PointF(($x + $width), ($y + $height))
            $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
                $from, $to,
                [System.Drawing.Color]::FromArgb(255, 125, 211, 252),
                [System.Drawing.Color]::FromArgb(255, 167, 139, 250))
            try {
                $g.FillPath($brush, $path)
            } finally { $brush.Dispose() }
        } finally { $path.Dispose() }
    } finally { $g.Dispose() }

    return $bitmap
}

# ---------------------------------------------------------------------------
# Write the ICO container by hand.
#
# System.Drawing can read an .ico but has no way to write a multi-image one, and
# Icon.Save on a bitmap-derived icon writes a single 32x32 BMP frame. The format is
# small enough to assemble directly: a 6-byte ICONDIR, one 16-byte ICONDIRENTRY per
# image, then the images. Each image here is a complete PNG file, which every
# Windows version since Vista reads, and which keeps 256x256 from costing 256 KB.

$images = @()
foreach ($size in $sizes) {
    $bitmap = New-PillBitmap -Size $size
    try {
        $stream = New-Object System.IO.MemoryStream
        try {
            $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
            $images += , @{ Size = $size; Bytes = $stream.ToArray() }
        } finally { $stream.Dispose() }
    } finally { $bitmap.Dispose() }
}

$output = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($output)
try {
    # ICONDIR
    $writer.Write([UInt16] 0)               # reserved
    $writer.Write([UInt16] 1)               # 1 = icon
    $writer.Write([UInt16] $images.Count)

    # ICONDIRENTRY per image. Offsets follow the whole directory.
    $offset = 6 + (16 * $images.Count)
    foreach ($image in $images) {
        # 256 is stored as 0: the field is one byte.
        $dimension = if ($image.Size -ge 256) { 0 } else { $image.Size }
        $writer.Write([Byte] $dimension)    # width
        $writer.Write([Byte] $dimension)    # height
        $writer.Write([Byte] 0)             # palette entries, 0 = none
        $writer.Write([Byte] 0)             # reserved
        $writer.Write([UInt16] 1)           # colour planes
        $writer.Write([UInt16] 32)          # bits per pixel
        $writer.Write([UInt32] $image.Bytes.Length)
        $writer.Write([UInt32] $offset)
        $offset += $image.Bytes.Length
    }

    foreach ($image in $images) { $writer.Write($image.Bytes) }

    $writer.Flush()
    [System.IO.File]::WriteAllBytes($OutputPath, $output.ToArray())
} finally {
    $writer.Dispose()
    $output.Dispose()
}

$written = Get-Item $OutputPath
Write-Host ("Wrote {0} ({1:N0} bytes, {2} images: {3})" -f `
    $written.FullName, $written.Length, $images.Count, ($sizes -join ', '))
