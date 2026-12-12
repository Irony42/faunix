# Draws Guettor's icon (two eyes shining in the night under a crescent moon, on a dark green rounded
# square) at every size Windows asks for and writes src\Guettor.App\Assets\guettor.ico (PNG entries).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot '..\src\Guettor.App\Assets\guettor.ico'
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-RoundRect([System.Drawing.RectangleF]$rect, [single]$radius) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Draw-Eye($g, [single]$cx, [single]$cy, [single]$r) {
    # Glow, then the bright pupil.
    $glow = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glow.AddEllipse($cx - $r * 2.6, $cy - $r * 2.6, $r * 5.2, $r * 5.2)
    $pg = New-Object System.Drawing.Drawing2D.PathGradientBrush $glow
    $pg.CenterColor = [System.Drawing.Color]::FromArgb(150, 255, 196, 92)
    $pg.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 255, 160, 60))
    $g.FillPath($pg, $glow)
    $eye = New-Object System.Drawing.Drawing2D.GraphicsPath
    $eye.AddEllipse($cx - $r, $cy - $r, $r * 2, $r * 2)
    $eb = New-Object System.Drawing.Drawing2D.PathGradientBrush $eye
    $eb.CenterColor = [System.Drawing.Color]::FromArgb(255, 255, 248, 220)
    $eb.SurroundColors = @([System.Drawing.Color]::FromArgb(255, 245, 170, 60))
    $g.FillPath($eb, $eye)
}

function Draw([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 64.0

    $rect = New-Object System.Drawing.RectangleF (1 * $s), (1 * $s), (62 * $s), (62 * $s)
    $path = New-RoundRect $rect (15 * $s)
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 30, 46, 36)), ([System.Drawing.Color]::FromArgb(255, 9, 14, 11)), 90
    $g.FillPath($bg, $path)

    # Crescent moon: a pale disc with a background-coloured disc cut out of it.
    if ($size -ge 24) {
        $moon = New-Object System.Drawing.Drawing2D.GraphicsPath
        $moon.AddEllipse(38 * $s, 9 * $s, 16 * $s, 16 * $s)
        $cut = New-Object System.Drawing.Drawing2D.GraphicsPath
        $cut.AddEllipse(43 * $s, 6 * $s, 15 * $s, 15 * $s)
        $region = New-Object System.Drawing.Region $moon
        $region.Exclude($cut)
        $g.FillRegion((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(235, 214, 232, 190))), $region)
    }

    # Grass line.
    $grass = New-Object System.Drawing.Drawing2D.GraphicsPath
    $pts = @(@(1, 56), @(8, 47), @(12, 53), @(18, 44), @(23, 52), @(30, 46), @(35, 53), @(41, 45), @(47, 52), @(54, 46), @(63, 54), @(63, 63), @(1, 63)) |
        ForEach-Object { New-Object System.Drawing.PointF ($_[0] * $s), ($_[1] * $s) }
    $grass.AddPolygon([System.Drawing.PointF[]]$pts)
    $g.SetClip($path)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 14, 22, 17))), $grass)
    $g.ResetClip()

    $r = [Math]::Max(1.2, 4.2 * $s)
    Draw-Eye $g (22 * $s) (36 * $s) $r
    Draw-Eye $g (38 * $s) (36 * $s) $r

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$images = foreach ($size in $sizes) { , (Draw $size) }
$file = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $file
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $size = $sizes[$i]
    $w.Write([byte]($(if ($size -ge 256) { 0 } else { $size })))
    $w.Write([byte]($(if ($size -ge 256) { 0 } else { $size })))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
[System.IO.File]::WriteAllBytes([System.IO.Path]::GetFullPath($out), $file.ToArray())
# A PNG of the largest size, for the README and the window's brand mark.
[System.IO.File]::WriteAllBytes([System.IO.Path]::GetFullPath((Join-Path (Split-Path $out) 'guettor-256.png')), $images[-1])
Write-Host "wrote $out ($($file.Length) bytes)"
