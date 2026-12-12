# Draws the app icon (a lens over a jagged pulse line on a deep-blue squircle)
# into a multi-size .ico. Each size is drawn at 4x and downsampled. Run once; the output is committed.
param([string]$Out = "$PSScriptRoot\..\src\Crashlens\Assets\crashlens.ico")

Add-Type -AssemblyName System.Drawing

function New-Frame([int]$size) {
    $s = $size * 4
    $big = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $m = [single]($s * 0.01); $w = [single]($s - 2 * $m); $d = [single]($s * 0.45)
    $sq = New-Object System.Drawing.Drawing2D.GraphicsPath
    $sq.AddArc($m, $m, $d, $d, 180, 90); $sq.AddArc($m + $w - $d, $m, $d, $d, 270, 90)
    $sq.AddArc($m + $w - $d, $m + $w - $d, $d, $d, 0, 90); $sq.AddArc($m, $m + $w - $d, $d, $d, 90, 90)
    $sq.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, $s, $s
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 22, 42, 92)), ([System.Drawing.Color]::FromArgb(255, 8, 14, 34)), 90
    $g.FillPath($bg, $sq)
    $g.TranslateTransform([single]($s / 2), [single]($s / 2)); $g.ScaleTransform(1.25, 1.25); $g.TranslateTransform([single](-$s / 2), [single](-$s / 2))

    # Lens ring
    $cx = $s * 0.44; $cy = $s * 0.44; $r = $s * 0.24
    $ring = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 235, 240, 255)), ([single]($s * 0.065))
    $g.DrawEllipse($ring, [single]($cx - $r), [single]($cy - $r), [single](2 * $r), [single](2 * $r))
    # Handle
    $h = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 235, 240, 255)), ([single]($s * 0.085))
    $h.StartCap = 'Round'; $h.EndCap = 'Round'
    $g.DrawLine($h, [single]($cx + $r * 0.75), [single]($cy + $r * 0.75), [single]($s * 0.80), [single]($s * 0.80))
    # Pulse inside the lens (accent)
    $p = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 106, 92)), ([single]($s * 0.045))
    $p.LineJoin = 'Round'; $p.StartCap = 'Round'; $p.EndCap = 'Round'
    $pts = @(
        (New-Object System.Drawing.PointF ([single]($cx - $r * 0.70)), ([single]$cy)),
        (New-Object System.Drawing.PointF ([single]($cx - $r * 0.25)), ([single]$cy)),
        (New-Object System.Drawing.PointF ([single]($cx - $r * 0.05)), ([single]($cy - $r * 0.50))),
        (New-Object System.Drawing.PointF ([single]($cx + $r * 0.18)), ([single]($cy + $r * 0.45))),
        (New-Object System.Drawing.PointF ([single]($cx + $r * 0.35)), ([single]$cy)),
        (New-Object System.Drawing.PointF ([single]($cx + $r * 0.70)), ([single]$cy)))
    $g.DrawLines($p, $pts)
    $g.Dispose()

    $small = New-Object System.Drawing.Bitmap $size, $size
    $g2 = [System.Drawing.Graphics]::FromImage($small)
    $g2.InterpolationMode = 'HighQualityBicubic'
    $g2.DrawImage($big, 0, 0, $size, $size)
    $g2.Dispose(); $big.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $small.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $small.Dispose()
    , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = $sizes | ForEach-Object { , (New-Frame $_) }
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$fs = [System.IO.File]::Create($Out); $bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $b = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$frames[$i].Length); $bw.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($f in $frames) { $bw.Write($f) }
$bw.Close()
"wrote $Out"
