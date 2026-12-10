param(
    [string]$AppSource = 'C:\Users\dbaev\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-67d6a559-99ee-4241-b42c-1b12266d2882\files\media\vnc-app-icon.jpg',
    [string]$OutDir = (Join-Path $PSScriptRoot '..\design\icons')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = [IO.Path]::GetFullPath($OutDir)
[void][IO.Directory]::CreateDirectory($out)

function Test-MockupBackground([Drawing.Color]$p, [Drawing.Color]$sample) {
    $dr = [Math]::Abs([int]$p.R - [int]$sample.R)
    $dg = [Math]::Abs([int]$p.G - [int]$sample.G)
    $db = [Math]::Abs([int]$p.B - [int]$sample.B)
    $maxc = [Math]::Max($p.R, [Math]::Max($p.G, $p.B))
    $minc = [Math]::Min($p.R, [Math]::Min($p.G, $p.B))
    $chroma = $maxc - $minc
    return ($dr -le 22 -and $dg -le 22 -and $db -le 22 -and $chroma -lt 18 -and $p.R -gt 190 -and $p.G -gt 190 -and $p.B -gt 190)
}

# Exact approved asset: same pixels/composition, only mockup corners → transparent.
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

    $master = [Drawing.Bitmap]::new($w, $h, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            if ($mockup[$x, $y]) {
                $master.SetPixel($x, $y, [Drawing.Color]::Transparent)
            } else {
                $p = $src.GetPixel($x, $y)
                $master.SetPixel($x, $y, [Drawing.Color]::FromArgb(255, $p.R, $p.G, $p.B))
            }
        }
    }

    $appPath = Join-Path $out 'app-master.png'
    $trayPath = Join-Path $out 'tray-master.png'
    $master.Save($appPath, [Drawing.Imaging.ImageFormat]::Png)
    $master.Save($trayPath, [Drawing.Imaging.ImageFormat]::Png)
    $master.Dispose()
    Write-Output "Wrote $appPath and $trayPath from exact approved source (transparent mockup only)"
} finally { $src.Dispose() }
