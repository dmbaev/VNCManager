param(
    [string]$Master = (Join-Path $PSScriptRoot '..\design\icons\app-master.png'),
    [string]$TrayMaster = (Join-Path $PSScriptRoot '..\design\icons\tray-master.png')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assetDir = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\VncTray\Assets'))
$previewDir = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\design\icons\export'))
[void][IO.Directory]::CreateDirectory($assetDir)
[void][IO.Directory]::CreateDirectory($previewDir)

function Resize-Bitmap([Drawing.Image]$source, [int]$size) {
    $bitmap = [Drawing.Bitmap]::new($size, $size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $g.CompositingMode = [Drawing.Drawing2D.CompositingMode]::SourceCopy
        $g.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.Clear([Drawing.Color]::Transparent)
        $g.DrawImage($source, [Drawing.Rectangle]::new(0, 0, $size, $size))
    } finally { $g.Dispose() }
    return ,$bitmap
}

function New-RecoloredTray([Drawing.Bitmap]$source, [Drawing.Color]$color) {
    $result = [Drawing.Bitmap]::new($source.Width, $source.Height, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    for ($y = 0; $y -lt $source.Height; $y++) {
        for ($x = 0; $x -lt $source.Width; $x++) {
            $p = $source.GetPixel($x, $y)
            if ($p.A -eq 0) {
                $result.SetPixel($x, $y, [Drawing.Color]::Transparent)
                continue
            }
            # Preserve source luminance so the filled monitor keeps depth after recolor.
            $lum = (0.2126 * $p.R + 0.7152 * $p.G + 0.0722 * $p.B) / 255.0
            $shade = [Math]::Max(0.55, [Math]::Min(1.15, 0.55 + $lum * 0.7))
            $r = [Math]::Min(255, [int]($color.R * $shade))
            $g = [Math]::Min(255, [int]($color.G * $shade))
            $b = [Math]::Min(255, [int]($color.B * $shade))
            $result.SetPixel($x, $y, [Drawing.Color]::FromArgb($p.A, $r, $g, $b))
        }
    }
    return ,$result
}

function Write-Ico([string]$path, [Drawing.Bitmap[]]$frames) {
    $chunks = [Collections.Generic.List[byte[]]]::new()
    foreach ($frame in $frames) {
        $buffer = [IO.MemoryStream]::new()
        try { $frame.Save($buffer, [Drawing.Imaging.ImageFormat]::Png); $chunks.Add($buffer.ToArray()) }
        finally { $buffer.Dispose() }
    }
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($path))
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
        $offset = 6 + 16 * $frames.Count
        for ($i = 0; $i -lt $frames.Count; $i++) {
            $s = $frames[$i].Width
            $encodedSize = if ($s -eq 256) { 0 } else { $s }
            $writer.Write([byte]$encodedSize); $writer.Write([byte]$encodedSize)
            $writer.Write([byte]0); $writer.Write([byte]0)
            $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([uint32]$chunks[$i].Length); $writer.Write([uint32]$offset)
            $offset += $chunks[$i].Length
        }
        foreach ($chunk in $chunks) { $writer.Write($chunk) }
    } finally { $writer.Dispose() }
}

$masterImage = [Drawing.Image]::FromFile([IO.Path]::GetFullPath($Master))
try {
    $frames = @(foreach ($size in @(16, 20, 24, 32, 48, 64, 128, 256)) { Resize-Bitmap $masterImage $size })
    Write-Ico (Join-Path $assetDir 'app.ico') $frames
    foreach ($frame in $frames) { $frame.Dispose() }
} finally { $masterImage.Dispose() }

$traySource = [Drawing.Bitmap]::FromFile([IO.Path]::GetFullPath($TrayMaster))
try {
    # Concept blue for dark taskbar; darker blue for light taskbar; status colors keep the same silhouette.
    $variants = @(
        @('tray-light', [Drawing.ColorTranslator]::FromHtml('#3B9EFF')),
        @('tray-dark',  [Drawing.ColorTranslator]::FromHtml('#1B6FD6')),
        @('tray-error', [Drawing.ColorTranslator]::FromHtml('#E53935')),
        @('tray-update',[Drawing.ColorTranslator]::FromHtml('#18A957'))
    )
    foreach ($variant in $variants) {
        $colored = New-RecoloredTray $traySource $variant[1]
        try {
            $frames = @(foreach ($size in @(16, 20, 24, 32, 40, 48, 64)) {
                $frame = Resize-Bitmap $colored $size
                $frame.Save((Join-Path $previewDir "$($variant[0])-$size.png"), [Drawing.Imaging.ImageFormat]::Png)
                $frame
            })
            Write-Ico (Join-Path $assetDir "$($variant[0]).ico") $frames
            foreach ($frame in $frames) { $frame.Dispose() }
        } finally { $colored.Dispose() }
    }
} finally { $traySource.Dispose() }

Write-Output "Created application and tray ICOs in $assetDir"
