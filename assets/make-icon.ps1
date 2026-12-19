# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

# Draws the Islet mark at every size Windows asks for, and packs an .ico.
#
# Done with System.Drawing rather than an SVG rasteriser so the repository needs
# no toolchain to rebuild its own icon: PowerShell and .NET are already there.
#
# The mark changes below 32px. At 16 and 20 pixels the camera cut-out is smaller
# than a pixel and turns into grey mush, so the small sizes draw the pill alone.

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function New-IsletBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [double]$size
    $tile = $size -ge 32

    if ($tile) {
        $r = [double]($s * 0.227)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddArc(0, 0, $r * 2, $r * 2, 180, 90)
        $path.AddArc($s - $r * 2, 0, $r * 2, $r * 2, 270, 90)
        $path.AddArc($s - $r * 2, $s - $r * 2, $r * 2, $r * 2, 0, 90)
        $path.AddArc(0, $s - $r * 2, $r * 2, $r * 2, 90, 90)
        $path.CloseFigure()

        $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            (New-Object System.Drawing.PointF(([single]0), ([single]0))),
            (New-Object System.Drawing.PointF(([single]0), ([single]$s))),
            [System.Drawing.Color]::FromArgb(255, 29, 28, 36),
            [System.Drawing.Color]::FromArgb(255, 18, 18, 24))
        $g.FillPath($bg, $path)
        $bg.Dispose(); $path.Dispose()
    }

    # Below 32px the pill fills the tile instead of sitting inside one.
    if ($tile) { $pw = $s * 0.656; $ph = $s * 0.250 } else { $pw = $s * 0.86; $ph = $s * 0.42 }
    $px = ($s - $pw) / 2.0
    $py = if ($tile) { ($s - $ph) / 2.0 - $s * 0.070 } else { ($s - $ph) / 2.0 }
    $pr = $ph / 2.0

    $pill = New-Object System.Drawing.Drawing2D.GraphicsPath
    $pill.AddArc($px, $py, $pr * 2, $ph, 90, 180)
    $pill.AddArc($px + $pw - $pr * 2, $py, $pr * 2, $ph, 270, 180)
    $pill.CloseFigure()

    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(([single]$px), ([single]$py))),
        (New-Object System.Drawing.PointF(([single]($px + $pw)), ([single]($py + $ph)))),
        [System.Drawing.Color]::FromArgb(255, 125, 211, 252),
        [System.Drawing.Color]::FromArgb(255, 167, 139, 250))
    $g.FillPath($fill, $pill)
    $fill.Dispose(); $pill.Dispose()

    # A faint reflection beneath it. The app is called Islet, and an island
    # over still water is what makes the mark mean its name rather than
    # being a capsule that happens to be there. Only at 64px and up: below
    # that it is two grey rows of pixels and reads as a printing fault.
    if ($size -ge 64) {
        $rH = $ph * 0.30
        $rW = $pw * 0.72
        $rX = $px + ($pw - $rW) / 2.0
        $rY = $py + $ph + $ph * 0.26
        $rR = $rH / 2.0
        $refl = New-Object System.Drawing.Drawing2D.GraphicsPath
        $refl.AddArc($rX, $rY, ($rR * 2), $rH, 90, 180)
        $refl.AddArc(($rX + $rW - $rR * 2), $rY, ($rR * 2), $rH, 270, 180)
        $refl.CloseFigure()
        $rb = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            (New-Object System.Drawing.PointF(([single]$rX), ([single]$rY))),
            (New-Object System.Drawing.PointF(([single]$rX), ([single]($rY + $rH)))),
            [System.Drawing.Color]::FromArgb(92, 146, 190, 250),
            [System.Drawing.Color]::FromArgb(0, 167, 139, 250))
        $g.FillPath($rb, $refl)
        $rb.Dispose(); $refl.Dispose()
    }

    # A glass highlight along the top of the capsule. It is what keeps the
    # mark from reading as a plain pill, and it costs nothing at small sizes
    # because it simply disappears below 32px.
    if ($size -ge 32) {
        $hiH = $ph * 0.30
        $hiX = $px + $pr * 0.55
        $hiW = $pw - $pr * 1.1
        $hiR = $hiH / 2.0
        $hi = New-Object System.Drawing.Drawing2D.GraphicsPath
        $hi.AddArc($hiX, ($py + $ph * 0.14), ($hiR * 2), $hiH, 90, 180)
        $hi.AddArc(($hiX + $hiW - $hiR * 2), ($py + $ph * 0.14), ($hiR * 2), $hiH, 270, 180)
        $hi.CloseFigure()
        $gloss = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(64, 255, 255, 255))
        $g.FillPath($gloss, $hi)
        $gloss.Dispose(); $hi.Dispose()
    }

    $g.Dispose()
    return $bmp
}

foreach ($px in 128, 256, 512) {
    $bmp = New-IsletBitmap $px
    $bmp.Save((Join-Path $here "logo-$px.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "logo-$px.png"
}

# The .ico, written by hand. System.Drawing can only save a single-image icon,
# and Windows picks the wrong size when the file holds only one.
#
# Sizes below 256 are stored as DIB (the old BMP layout), not PNG. A PNG-only
# .ico is legal and Explorer reads it, but several older parsers — including
# System.Drawing.Icon, which is what tooling tends to use to check an icon —
# read the PNG bytes as a bitmap header and render coloured noise. DIB for the
# small sizes and PNG for 256 is what every icon editor emits, and it works
# everywhere.
function Get-DibBytes([System.Drawing.Bitmap]$bmp) {
    $w = $bmp.Width; $h = $bmp.Height
    $rect = [System.Drawing.Rectangle]::new(0, 0, $w, $h)
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
                          [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $pixels = New-Object byte[] ($stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $ms = [System.IO.MemoryStream]::new()
    $bw = [System.IO.BinaryWriter]::new($ms)

    # BITMAPINFOHEADER. The height is doubled because an icon DIB holds the
    # colour image and the AND mask stacked in one bitmap.
    $bw.Write([uint32]40)
    $bw.Write([int32]$w)
    $bw.Write([int32]($h * 2))
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]0)
    $bw.Write([uint32]($w * $h * 4))
    $bw.Write([int32]0); $bw.Write([int32]0)
    $bw.Write([uint32]0); $bw.Write([uint32]0)

    # Rows bottom-up, which is how a DIB is stored.
    for ($y = $h - 1; $y -ge 0; $y--) {
        $bw.Write($pixels, $y * $stride, $w * 4)
    }

    # The AND mask: all zeros, because the 32-bit alpha channel already carries
    # transparency. It still has to be present and 4-byte aligned per row.
    $maskRow = [int][Math]::Ceiling($w / 8.0)
    if ($maskRow % 4 -ne 0) { $maskRow += 4 - ($maskRow % 4) }
    $bw.Write((New-Object byte[] ($maskRow * $h)))

    $bw.Flush()
    $bytes = $ms.ToArray()
    $bw.Dispose(); $ms.Dispose()
    return $bytes
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$entries = @()
foreach ($px in $sizes) {
    $bmp = New-IsletBitmap $px
    if ($px -ge 256) {
        $ms = [System.IO.MemoryStream]::new()
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bytes = $ms.ToArray()
        $ms.Dispose()
    } else {
        $bytes = Get-DibBytes $bmp
    }
    $entries += , @{ Size = $px; Bytes = $bytes }
    $bmp.Dispose()
}

$icoPath = Join-Path $here 'icon.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = [System.IO.BinaryWriter]::new($fs)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$entries.Count)

$offset = 6 + (16 * $entries.Count)
foreach ($e in $entries) {
    $dim = if ($e.Size -ge 256) { 0 } else { $e.Size }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$e.Bytes.Length)
    $bw.Write([uint32]$offset)
    $offset += $e.Bytes.Length
}
# The [byte[]] cast is not decoration: without it PowerShell binds the array
# to a one-byte BinaryWriter overload and writes 1 byte per icon, producing a
# file whose directory is correct and whose image data is absent.
foreach ($e in $entries) { $bw.Write([byte[]]$e.Bytes) }
$bw.Flush(); $bw.Dispose(); $fs.Dispose()

Write-Host "icon.ico ($($entries.Count) sizes, $((Get-Item $icoPath).Length) bytes)"
