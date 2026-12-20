# Genera el icono de la aplicacion (multi-resolucion, PNG dentro de ICO).
# Requiere Windows PowerShell 5.1+ (System.Drawing). Salida:
#   src\DellDjFirmwareInstaller\Assets\app.ico
#   assets\app.ico
#   assets\app-256.png
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root "assets"
$appAssets = Join-Path $root "src\DellDjFirmwareInstaller\Assets"
New-Item -ItemType Directory -Force -Path $assets, $appAssets | Out-Null

function New-IconBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($s * 0.045)
    $w = [float]($s - 2 * $pad)
    $r = [float]($s * 0.23)
    $d = $r * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $rect = New-Object System.Drawing.RectangleF($pad, $pad, $w, $w)
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 34, 104, 255),
        [System.Drawing.Color]::FromArgb(255, 8, 18, 40),
        45.0)
    $g.FillPath($bg, $path)
    $bg.Dispose()

    # Borde interior sutil
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(70, 160, 200, 255), [Math]::Max(1.0, $s * 0.012))
    $g.DrawPath($pen, $path)
    $pen.Dispose()

    # Monograma DJ
    $fontSize = [float]($s * 0.43)
    $font = New-Object System.Drawing.Font("Segoe UI", $fontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $textRect = New-Object System.Drawing.RectangleF(0, [float](-$s * 0.075), $s, $s)
    $g.DrawString("DJ", $font, $white, $textRect, $sf)
    $white.Dispose(); $font.Dispose(); $sf.Dispose()

    # Barras de ecualizacion en la parte inferior (solo tamanos >= 24)
    if ($s -ge 24) {
        $heights = @(0.045, 0.075, 0.055, 0.09, 0.06)
        $barW = [float]($s * 0.055)
        $gap = [float]($s * 0.028)
        $total = $heights.Count * $barW + ($heights.Count - 1) * $gap
        $x = [float](($s - $total) / 2)
        $baseY = [float]($s * 0.80)
        $barBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 120, 225, 255))
        foreach ($h in $heights) {
            $bh = [float]($s * $h)
            $rr = [Math]::Min($barW / 2, $bh / 2)
            $bp = New-Object System.Drawing.Drawing2D.GraphicsPath
            $bw = $barW; $bd = $rr * 2
            $bx = $x; $by = $baseY - $bh
            $bp.AddArc($bx, $by, $bd, $bd, 180, 90)
            $bp.AddArc($bx + $bw - $bd, $by, $bd, $bd, 270, 90)
            $bp.AddArc($bx + $bw - $bd, $by + $bh - $bd, $bd, $bd, 0, 90)
            $bp.AddArc($bx, $by + $bh - $bd, $bd, $bd, 90, 90)
            $bp.CloseFigure()
            $g.FillPath($barBrush, $bp)
            $bp.Dispose()
            $x += $barW + $gap
        }
        $barBrush.Dispose()
    }

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += ,@($s, $ms.ToArray())
    if ($s -eq 256) {
        [System.IO.File]::WriteAllBytes((Join-Path $assets "app-256.png"), $ms.ToArray())
    }
    $ms.Dispose()
    $bmp.Dispose()
}

# Contenedor ICO: cabecera + entradas + PNGs
$ico = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ico)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$pngs.Count)
$offset = 6 + 16 * $pngs.Count
foreach ($entry in $pngs) {
    $s = [int]$entry[0]; $bytes = [byte[]]$entry[1]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $bytes.Length
}
foreach ($entry in $pngs) { $bw.Write([byte[]]$entry[1]) }
$bw.Flush()
$icoBytes = $ico.ToArray()
$bw.Dispose(); $ico.Dispose()

$icoA = Join-Path $appAssets "app.ico"
$icoB = Join-Path $assets "app.ico"
[System.IO.File]::WriteAllBytes($icoA, $icoBytes)
[System.IO.File]::WriteAllBytes($icoB, $icoBytes)
Write-Host "Icono generado: $icoA ($($icoBytes.Length) bytes, $($pngs.Count) tamanos)"
