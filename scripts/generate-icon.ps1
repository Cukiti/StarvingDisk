# Regenera Assets/app.ico (útil si quieres rediseñar el icono).
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

function New-AppBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $bg = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 15, 23, 42))
    $pad = [Math]::Max(1, [int]($size * 0.06))
    $rect = New-Object System.Drawing.Rectangle $pad, $pad, ($size - 2*$pad), ($size - 2*$pad)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = [Math]::Max(2, [int]($size * 0.22))
    $d = $r * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.FillPath($bg, $path)

    $accent = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 56, 189, 248))
    $success = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 52, 211, 153))
    $cx = $size * 0.5; $cy = $size * 0.48; $w = $size * 0.42; $h = $size * 0.28
    $g.FillRectangle($accent, (New-Object System.Drawing.RectangleF ($cx - $w/2), ($cy - $h/2), $w, $h))

    $pen = New-Object System.Drawing.Pen $success, ([Math]::Max(2.0, $size * 0.08))
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pts = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new($size * 0.32, $size * 0.52),
        [System.Drawing.PointF]::new($size * 0.45, $size * 0.66),
        [System.Drawing.PointF]::new($size * 0.72, $size * 0.34)
    )
    $g.DrawLines($pen, $pts)
    $g.Dispose(); $pen.Dispose(); $accent.Dispose(); $success.Dispose(); $bg.Dispose(); $path.Dispose()
    return $bmp
}

function Get-IconBytes([System.Drawing.Bitmap[]]$bitmaps) {
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$bitmaps.Count)
    $streams = New-Object System.Collections.Generic.List[System.IO.MemoryStream]
    foreach ($bmp in $bitmaps) {
        $imgMs = New-Object System.IO.MemoryStream
        $bmp.Save($imgMs, [System.Drawing.Imaging.ImageFormat]::Png)
        $streams.Add($imgMs) | Out-Null
    }
    $offset = 6 + (16 * $bitmaps.Count)
    for ($i = 0; $i -lt $bitmaps.Count; $i++) {
        $bmp = $bitmaps[$i]; $data = $streams[$i].ToArray()
        $bw.Write([byte]$(if ($bmp.Width -ge 256) { 0 } else { $bmp.Width }))
        $bw.Write([byte]$(if ($bmp.Height -ge 256) { 0 } else { $bmp.Height }))
        $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$data.Length); $bw.Write([uint32]$offset)
        $offset += $data.Length
    }
    foreach ($s in $streams) { $bw.Write($s.ToArray()); $s.Dispose() }
    $bw.Flush(); $bytes = $ms.ToArray(); $bw.Dispose(); $ms.Dispose(); return $bytes
}

$root = Split-Path $PSScriptRoot -Parent
$dir = Join-Path $root "StarvingDisk\Assets"
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$bmps = @(16,32,48,64,128,256) | ForEach-Object { New-AppBitmap $_ }
$ico = Join-Path $dir "app.ico"
[System.IO.File]::WriteAllBytes($ico, (Get-IconBytes $bmps))
$bmps[-1].Save((Join-Path $dir "app-256.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$bmps | ForEach-Object { $_.Dispose() }
Write-Host "Icono regenerado: $ico"
