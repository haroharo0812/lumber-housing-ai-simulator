# アプリのアイコン (家 + 木 + 回路の点) を描いて、PNG 7 サイズを束ねた .ico を作る。
# クラウド事業者やメーカーのロゴは製品自身のアイコンに使えないため、自前で描く。
param([string]$Out = (Join-Path $PSScriptRoot '..\src\LumberAiSim.App\app.ico'))

Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 256.0
    # 背景の丸い板 (紺)
    $plate = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $s), ([System.Drawing.Color]::FromArgb(255, 30, 90, 168)), ([System.Drawing.Color]::FromArgb(255, 15, 50, 110))
    $g.FillEllipse($plate, (8 * $k), (8 * $k), (240 * $k), (240 * $k))
    # 家 (白): 屋根 + 壁
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $roof = @(
        (New-Object System.Drawing.PointF (128 * $k), (56 * $k)),
        (New-Object System.Drawing.PointF (206 * $k), (128 * $k)),
        (New-Object System.Drawing.PointF (50 * $k), (128 * $k))
    )
    $g.FillPolygon($white, $roof)
    $g.FillRectangle($white, (72 * $k), (124 * $k), (112 * $k), (80 * $k))
    # 木 (緑の丸 + 幹) を壁の中に
    $green = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 29, 107, 54))
    $trunk = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 120, 72, 30))
    $g.FillRectangle($trunk, (122 * $k), (168 * $k), (12 * $k), (34 * $k))
    $g.FillEllipse($green, (102 * $k), (134 * $k), (52 * $k), (46 * $k))
    # 回路の点と線 (橙) = AI/IoT
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 196, 61)), ([Math]::Max(1.2, 8 * $k))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawLine($pen, (176 * $k), (150 * $k), (176 * $k), (190 * $k))
    $g.DrawLine($pen, (176 * $k), (190 * $k), (156 * $k), (190 * $k))
    $dot = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 196, 61))
    foreach ($c in @(@(176, 150), @(156, 190))) {
        $r = [Math]::Max(1.5, 11 * $k)
        $g.FillEllipse($dot, ($c[0] * $k - $r), ($c[1] * $k - $r), (2 * $r), (2 * $r))
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $bmp.Dispose()
}
$fs = [System.IO.File]::Create($Out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $b = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
Write-Output "icon: $Out"
