param(
    [string]$AppSource = 'C:\Users\dbaev\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-67d6a559-99ee-4241-b42c-1b12266d2882\files\media\vnc-app-icon.jpg',
    [string]$TraySource = 'C:\Users\dbaev\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-67d6a559-99ee-4241-b42c-1b12266d2882\files\media\vnc-tray-icon.jpg',
    [string]$OutDir = (Join-Path $PSScriptRoot '..\design\icons')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = [IO.Path]::GetFullPath($OutDir)
[void][IO.Directory]::CreateDirectory($out)

function Test-Paper([Drawing.Color]$p) {
    return ($p.R -gt 228 -and $p.G -gt 228 -and $p.B -gt 228)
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

# --- App master: flood-fill paper from edges so the white monitor stays ---
$appSrc = [Drawing.Bitmap]::FromFile([IO.Path]::GetFullPath($AppSource))
try {
    $w = $appSrc.Width; $h = $appSrc.Height
    $bg = New-Object 'bool[,]' $w, $h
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
        if ($bg[$x, $y]) { continue }
        if (-not (Test-Paper $appSrc.GetPixel($x, $y))) { continue }
        $bg[$x, $y] = $true
        $queue.Enqueue([Drawing.Point]::new($x + 1, $y))
        $queue.Enqueue([Drawing.Point]::new($x - 1, $y))
        $queue.Enqueue([Drawing.Point]::new($x, $y + 1))
        $queue.Enqueue([Drawing.Point]::new($x, $y - 1))
    }
    $minX = $w; $minY = $h; $maxX = 0; $maxY = 0
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            if (-not $bg[$x, $y]) {
                if ($x -lt $minX) { $minX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    if ($maxX -lt $minX) { throw 'App icon content not found' }
    # Tight pad: squircle should nearly fill the canvas so the app icon reads large.
    $box = New-SquareFromBounds $minX $minY $maxX $maxY $w $h 2
    $cropped = [Drawing.Bitmap]::new($box.Side, $box.Side, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    for ($y = 0; $y -lt $box.Side; $y++) {
        for ($x = 0; $x -lt $box.Side; $x++) {
            $sx = $box.Left + $x; $sy = $box.Top + $y
            if ($sx -ge 0 -and $sy -ge 0 -and $sx -lt $w -and $sy -lt $h -and -not $bg[$sx, $sy]) {
                $cropped.SetPixel($x, $y, $appSrc.GetPixel($sx, $sy))
            } else {
                $cropped.SetPixel($x, $y, [Drawing.Color]::Transparent)
            }
        }
    }
    $appPath = Join-Path $out 'app-master.png'
    Save-ScaledPng $cropped $appPath
    $cropped.Dispose()
    Write-Output "Wrote $appPath"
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
