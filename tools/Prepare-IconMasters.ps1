param(
    [string]$AppSource = 'C:\Users\dbaev\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-67d6a559-99ee-4241-b42c-1b12266d2882\files\media\vnc-app-icon.jpg',
    [string]$TraySource = 'C:\Users\dbaev\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-67d6a559-99ee-4241-b42c-1b12266d2882\files\media\vnc-tray-icon.jpg',
    [string]$OutDir = (Join-Path $PSScriptRoot '..\design\icons')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = [IO.Path]::GetFullPath($OutDir)
[void][IO.Directory]::CreateDirectory($out)

function Test-MockupBackground([Drawing.Color]$p, [Drawing.Color]$sample) {
    # Paper or light-gray mockup behind the squircle (not the blue tile / white glyph).
    $dr = [Math]::Abs([int]$p.R - [int]$sample.R)
    $dg = [Math]::Abs([int]$p.G - [int]$sample.G)
    $db = [Math]::Abs([int]$p.B - [int]$sample.B)
    $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
    $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
    $chroma = $maxc - $minc
    return ($dr -le 22 -and $dg -le 22 -and $db -le 22 -and $chroma -lt 18 -and $p.R -gt 190 -and $p.G -gt 190 -and $p.B -gt 190)
}

function Test-AppIconPixel([Drawing.Color]$p) {
    # Keep blue squircle (+ soft blue AA) and bright white monitor; drop gray drop-shadow.
    $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
    $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
    $chroma = $maxc - $minc
    if ($p.B -gt $p.R + 8 -and $chroma -gt 12) { return $true }
    if ($p.R -gt 235 -and $p.G -gt 235 -and $p.B -gt 235) { return $true }
    return $false
}

function Test-TrayContent([Drawing.Color]$p) {
    $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
    $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
    $chroma = $maxc - $minc
    $lum = 0.2126 * $p.R + 0.7152 * $p.G + 0.0722 * $p.B
    return ($chroma -gt 25 -and $lum -gt 40 -and $p.B -gt $p.R + 15)
}

function New-SquareFromBounds([int]$minX, [int]$minY, [int]$maxX, [int]$maxY, [int]$imgW, [int]$imgH, [double]$padPercent) {
    $pad = [Math]::Max(4, [int]([Math]::Max($maxX - $minX + 1, $maxY - $minY + 1) * $padPercent / 100.0))
    $side = [Math]::Max($maxX - $minX + 1, $maxY - $minY + 1) + 2 * $pad
    $cx = ($minX + $maxX) / 2.0
    $cy = ($minY + $maxY) / 2.0
    $left = [Math]::Max(0, [int][Math]::Floor($cx - $side / 2.0))
    $top = [Math]::Max(0, [int][Math]::Floor($cy - $side / 2.0))
    if ($left + $side -gt $imgW) { $left = $imgW - $side }
    if ($top + $side -gt $imgH) { $top = $imgH - $side }
    if ($left -lt 0 -or $top -lt 0 -or $side -gt $imgW -or $side -gt $imgH) {
        $side = [Math]::Min($imgW, $imgH)
        $left = [int](($imgW - $side) / 2)
        $top = [int](($imgH - $side) / 2)
    }
    return @{ Left = $left; Top = $top; Side = $side }
}

function Save-ScaledPng([Drawing.Bitmap]$source, [string]$path) {
    $master = [Drawing.Bitmap]::new(1024, 1024, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($master)
    try {
        $g.Clear([Drawing.Color]::Transparent)
        $g.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.DrawImage($source, [Drawing.Rectangle]::new(0, 0, 1024, 1024))
    } finally { $g.Dispose() }
    $master.Save($path, [Drawing.Imaging.ImageFormat]::Png)
    $master.Dispose()
}

# --- App master: keep large-radius squircle; do not crop into rounded corners ---
$appSrc = [Drawing.Bitmap]::FromFile([IO.Path]::GetFullPath($AppSource))
try {
    $w = $appSrc.Width; $h = $appSrc.Height
    $sample = $appSrc.GetPixel(0, 0)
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
        if (-not (Test-MockupBackground $appSrc.GetPixel($x, $y) $sample)) { continue }
        $mockup[$x, $y] = $true
        $queue.Enqueue([Drawing.Point]::new($x + 1, $y))
        $queue.Enqueue([Drawing.Point]::new($x - 1, $y))
        $queue.Enqueue([Drawing.Point]::new($x, $y + 1))
        $queue.Enqueue([Drawing.Point]::new($x, $y - 1))
    }

    $keep = New-Object 'bool[,]' $w, $h
    $minX = $w; $minY = $h; $maxX = 0; $maxY = 0
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            if ($mockup[$x, $y]) { continue }
            $p = $appSrc.GetPixel($x, $y)
            if (-not (Test-AppIconPixel $p)) { continue }
            $keep[$x, $y] = $true
            if ($x -lt $minX) { $minX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
    if ($maxX -lt $minX) { throw 'App icon content not found' }

    # Expand 1px so soft AA on the large corner radius is not clipped.
    $minX = [Math]::Max(0, $minX - 1)
    $minY = [Math]::Max(0, $minY - 1)
    $maxX = [Math]::Min($w - 1, $maxX + 1)
    $maxY = [Math]::Min($h - 1, $maxY + 1)
    $cw = $maxX - $minX + 1
    $ch = $maxY - $minY + 1
    # Square canvas around the full rounded silhouette — never squeeze/crop corners.
    $side = [Math]::Max($cw, $ch)
    $cropped = [Drawing.Bitmap]::new($side, $side, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $ox = [int](($side - $cw) / 2)
    $oy = [int](($side - $ch) / 2)
    for ($y = 0; $y -lt $side; $y++) {
        for ($x = 0; $x -lt $side; $x++) {
            $sx = $minX + $x - $ox
            $sy = $minY + $y - $oy
            if ($sx -lt $minX -or $sy -lt $minY -or $sx -gt $maxX -or $sy -gt $maxY) {
                $cropped.SetPixel($x, $y, [Drawing.Color]::Transparent)
                continue
            }
            $p = $appSrc.GetPixel($sx, $sy)
            if ($keep[$sx, $sy] -or ((-not $mockup[$sx, $sy]) -and (Test-AppIconPixel $p))) {
                # Soft fringe only for pale blue AA — never fade the white monitor glyph.
                $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
                $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
                $chroma = $maxc - $minc
                $alpha = 255
                $isWhiteGlyph = ($p.R -gt 230 -and $p.G -gt 230 -and $p.B -gt 230)
                if (-not $isWhiteGlyph -and $chroma -lt 40 -and $p.B -gt ($p.R + 5)) {
                    $alpha = [Math]::Max(0, [Math]::Min(255, [int](255 * (($chroma - 8) / 32.0))))
                }
                $cropped.SetPixel($x, $y, [Drawing.Color]::FromArgb($alpha, $p.R, $p.G, $p.B))
            } else {
                $cropped.SetPixel($x, $y, [Drawing.Color]::Transparent)
            }
        }
    }
    $appPath = Join-Path $out 'app-master.png'
    Save-ScaledPng $cropped $appPath
    $cropped.Dispose()
    Write-Output "Wrote $appPath (squircle $($cw)x$($ch) on $($side) canvas)"
} finally { $appSrc.Dispose() }

# --- Tray master: extract blue monitor, transparent background ---
$traySrc = [Drawing.Bitmap]::FromFile([IO.Path]::GetFullPath($TraySource))
try {
    $w = $traySrc.Width; $h = $traySrc.Height
    $minX = $w; $minY = $h; $maxX = 0; $maxY = 0
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            if (Test-TrayContent $traySrc.GetPixel($x, $y)) {
                if ($x -lt $minX) { $minX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    if ($maxX -lt $minX) { throw 'Tray icon content not found' }
    $box = New-SquareFromBounds $minX $minY $maxX $maxY $w $h 18
    $cropped = [Drawing.Bitmap]::new($box.Side, $box.Side, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    for ($y = 0; $y -lt $box.Side; $y++) {
        for ($x = 0; $x -lt $box.Side; $x++) {
            $sx = $box.Left + $x; $sy = $box.Top + $y
            if ($sx -lt 0 -or $sy -lt 0 -or $sx -ge $w -or $sy -ge $h) {
                $cropped.SetPixel($x, $y, [Drawing.Color]::Transparent)
                continue
            }
            $p = $traySrc.GetPixel($sx, $sy)
            $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
            $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
            $chroma = $maxc - $minc
            $lum = 0.2126 * $p.R + 0.7152 * $p.G + 0.0722 * $p.B
            if ($chroma -gt 20 -and $lum -gt 35 -and $p.B -gt $p.R + 10) {
                $alpha = [Math]::Min(255, [int](255 * [Math]::Min(1.0, ($chroma - 15) / 60.0)))
                $cropped.SetPixel($x, $y, [Drawing.Color]::FromArgb($alpha, $p.R, $p.G, $p.B))
            } else {
                $cropped.SetPixel($x, $y, [Drawing.Color]::Transparent)
            }
        }
    }
    $trayPath = Join-Path $out 'tray-master.png'
    Save-ScaledPng $cropped $trayPath
    $cropped.Dispose()
    Write-Output "Wrote $trayPath"
} finally { $traySrc.Dispose() }
