param(
    [string]$AppSource = 'C:\Users\dbaev\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-67d6a559-99ee-4241-b42c-1b12266d2882\files\media\vnc-app-icon.jpg',
    [string]$OutDir = (Join-Path $PSScriptRoot '..\design\icons'),
    [double]$FillPercent = 95
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = [IO.Path]::GetFullPath($OutDir)
[void][IO.Directory]::CreateDirectory($out)
if ($FillPercent -lt 50 -or $FillPercent -gt 100) { throw 'FillPercent must be between 50 and 100' }

function Test-MockupBackground([Drawing.Color]$p, [Drawing.Color]$sample) {
    $dr = [Math]::Abs([int]$p.R - [int]$sample.R)
    $dg = [Math]::Abs([int]$p.G - [int]$sample.G)
    $db = [Math]::Abs([int]$p.B - [int]$sample.B)
    $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
    $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
    $chroma = $maxc - $minc
    return ($dr -le 22 -and $dg -le 22 -and $db -le 22 -and $chroma -lt 18 -and $p.R -gt 190 -and $p.G -gt 190 -and $p.B -gt 190)
}

function Test-IconContent([Drawing.Color]$p) {
    $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
    $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
    $chroma = $maxc - $minc
    # Blue squircle (+ soft blue AA) or white monitor glyph.
    if ($p.B -gt $p.R + 5 -and $chroma -gt 10) { return $true }
    if ($p.R -gt 230 -and $p.G -gt 230 -and $p.B -gt 230) { return $true }
    return $false
}

$src = [Drawing.Bitmap]::FromFile([IO.Path]::GetFullPath($AppSource))
try {
    $w = $src.Width; $h = $src.Height
    $sample = $src.GetPixel(0, 0)
    $mockup = New-Object 'bool[,]' $w, $h
    $queue = [Collections.Generic.Queue[Drawing.Point]]::new()
    for ($x = 0; $x -lt $w; $x++) {
        $queue.Enqueue([Drawing.Point]::new($x, 0))
        $queue.Enqueue([Drawing.Point]::new($x, $h - 1))
    }
    for ($y = 0; $y -lt $h; $y++) {
        $queue.Enqueue([Drawing.Point]::new(0, $y))
        $queue.Enqueue([Drawing.Point]::new($w - 1, $y))
    }
    while ($queue.Count -gt 0) {
        $pt = $queue.Dequeue(); $x = $pt.X; $y = $pt.Y
        if ($x -lt 0 -or $y -lt 0 -or $x -ge $w -or $y -ge $h) { continue }
        if ($mockup[$x, $y]) { continue }
        if (-not (Test-MockupBackground $src.GetPixel($x, $y) $sample)) { continue }
        $mockup[$x, $y] = $true
        $queue.Enqueue([Drawing.Point]::new($x + 1, $y))
        $queue.Enqueue([Drawing.Point]::new($x - 1, $y))
        $queue.Enqueue([Drawing.Point]::new($x, $y + 1))
        $queue.Enqueue([Drawing.Point]::new($x, $y - 1))
    }

    $minX = $w; $minY = $h; $maxX = 0; $maxY = 0
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            if ($mockup[$x, $y]) { continue }
            if (-not (Test-IconContent $src.GetPixel($x, $y))) { continue }
            if ($x -lt $minX) { $minX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
    if ($maxX -lt $minX) { throw 'Icon content not found in approved source' }

    # Keep a couple of AA pixels around the large corner radius; drop mockup padding.
    $pad = 2
    $minX = [Math]::Max(0, $minX - $pad)
    $minY = [Math]::Max(0, $minY - $pad)
    $maxX = [Math]::Min($w - 1, $maxX + $pad)
    $maxY = [Math]::Min($h - 1, $maxY + $pad)
    $cw = $maxX - $minX + 1
    $ch = $maxY - $minY + 1
    $side = [Math]::Max($cw, $ch)

    $cut = [Drawing.Bitmap]::new($side, $side, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $ox = [int](($side - $cw) / 2)
    $oy = [int](($side - $ch) / 2)
    for ($y = 0; $y -lt $side; $y++) {
        for ($x = 0; $x -lt $side; $x++) {
            $sx = $minX + $x - $ox
            $sy = $minY + $y - $oy
            if ($sx -lt $minX -or $sy -lt $minY -or $sx -gt $maxX -or $sy -gt $maxY -or $mockup[$sx, $sy]) {
                $cut.SetPixel($x, $y, [Drawing.Color]::Transparent)
                continue
            }
            $p = $src.GetPixel($sx, $sy)
            if (Test-IconContent $p) {
                $cut.SetPixel($x, $y, [Drawing.Color]::FromArgb(255, $p.R, $p.G, $p.B))
            } else {
                # Soft blue fringe near the squircle edge stays; gray drop-shadow does not.
                $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
                $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
                $chroma = $maxc - $minc
                if ($p.B -gt $p.R -and $chroma -gt 6) {
                    $alpha = [Math]::Max(0, [Math]::Min(255, [int](255 * (($chroma - 4) / 28.0))))
                    $cut.SetPixel($x, $y, [Drawing.Color]::FromArgb($alpha, $p.R, $p.G, $p.B))
                } else {
                    $cut.SetPixel($x, $y, [Drawing.Color]::Transparent)
                }
            }
        }
    }

    # Full-bleed: scale cropped squircle to ~FillPercent of the ICO canvas.
    $canvas = 1024
    $target = [Math]::Max(16, [int][Math]::Round($canvas * $FillPercent / 100.0))
    $master = [Drawing.Bitmap]::new($canvas, $canvas, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($master)
    try {
        $g.Clear([Drawing.Color]::Transparent)
        $g.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
        $left = [int](($canvas - $target) / 2)
        $g.DrawImage($cut, [Drawing.Rectangle]::new($left, $left, $target, $target))
    } finally { $g.Dispose() }
    $cut.Dispose()

    $appPath = Join-Path $out 'app-master.png'
    $trayPath = Join-Path $out 'tray-master.png'
    $master.Save($appPath, [Drawing.Imaging.ImageFormat]::Png)
    $master.Save($trayPath, [Drawing.Imaging.ImageFormat]::Png)
    $master.Dispose()
    Write-Output "Wrote $appPath and $trayPath (cropped $($cw)x$($ch), scaled to ${target}px / ${FillPercent}% of $canvas)"
} finally { $src.Dispose() }
