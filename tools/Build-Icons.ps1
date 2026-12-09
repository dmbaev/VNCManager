param([string]$Master = (Join-Path $PSScriptRoot '..\design\icons\app-master.png'))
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
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.DrawImage($source, [Drawing.Rectangle]::new(0,0,$size,$size))
    } finally { $g.Dispose() }
    return ,$bitmap
}

function New-TrayBitmap([int]$size, [string]$color) {
    $large = [Drawing.Bitmap]::new($size * 4, $size * 4, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($large)
    $brush = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($color))
    $pen = [Drawing.Pen]::new($brush, 1.8)
    $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    try {
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.ScaleTransform($size * 4 / 16.0, $size * 4 / 16.0)
        # One open monitor outline leaves a clear gap around the pointer at small sizes.
        $path.AddLine(8.2,10.5,2.5,10.5)
        $path.AddBezier(2.5,10.5,1.5,10.5,1.5,10.5,1.5,9.5)
        $path.AddLine(1.5,9.5,1.5,3.5)
        $path.AddBezier(1.5,3.5,1.5,2.5,1.5,2.5,2.5,2.5)
        $path.AddLine(2.5,2.5,12.5,2.5)
        $path.AddBezier(12.5,2.5,13.5,2.5,13.5,2.5,13.5,3.5)
        $path.AddLine(13.5,3.5,13.5,7.1)
        $g.DrawPath($pen,$path)
        $g.FillRectangle($brush,6,11,2,2)
        $g.DrawLine($pen,4.6,13,8.5,13)
        $arrow = [Drawing.PointF[]]@(
            [Drawing.PointF]::new(9.1,7.6), [Drawing.PointF]::new(14.8,10.4),
            [Drawing.PointF]::new(12.5,11.2), [Drawing.PointF]::new(15.0,13.7),
            [Drawing.PointF]::new(13.7,15.0), [Drawing.PointF]::new(11.2,12.5),
            [Drawing.PointF]::new(10.3,14.6))
        $g.FillPolygon($brush,$arrow)
        $small = Resize-Bitmap $large $size
        return ,$small
    } finally { $path.Dispose(); $pen.Dispose(); $brush.Dispose(); $g.Dispose(); $large.Dispose() }
}

function Write-Ico([string]$path, [Drawing.Bitmap[]]$frames) {
    $chunks = [Collections.Generic.List[byte[]]]::new()
    foreach($frame in $frames) {
        $buffer = [IO.MemoryStream]::new()
        try { $frame.Save($buffer,[Drawing.Imaging.ImageFormat]::Png); $chunks.Add($buffer.ToArray()) }
        finally { $buffer.Dispose() }
    }
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($path))
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
        $offset = 6 + 16 * $frames.Count
        for($i=0;$i -lt $frames.Count;$i++) {
            $s = $frames[$i].Width
            $encodedSize = if($s -eq 256){0}else{$s}
            $writer.Write([byte]$encodedSize); $writer.Write([byte]$encodedSize)
            $writer.Write([byte]0); $writer.Write([byte]0)
            $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([uint32]$chunks[$i].Length); $writer.Write([uint32]$offset)
            $offset += $chunks[$i].Length
        }
        foreach($chunk in $chunks){$writer.Write($chunk)}
    } finally { $writer.Dispose() }
}

$masterImage = [Drawing.Image]::FromFile([IO.Path]::GetFullPath($Master))
try {
    $frames = @(foreach($size in @(16,20,24,32,48,64,128,256)){Resize-Bitmap $masterImage $size})
    Write-Ico (Join-Path $assetDir 'app.ico') $frames
    foreach($frame in $frames){$frame.Dispose()}
} finally { $masterImage.Dispose() }

foreach($variant in @(@('tray-dark','#252A32'),@('tray-light','#F5F7FA'),@('tray-error','#E53935'),@('tray-update','#18A957'))) {
    $frames = @(foreach($size in @(16,20,24,32,40,48,64)) {
        $frame = New-TrayBitmap $size $variant[1]
        $frame.Save((Join-Path $previewDir "$($variant[0])-$size.png"),[Drawing.Imaging.ImageFormat]::Png)
        $frame
    })
    Write-Ico (Join-Path $assetDir "$($variant[0]).ico") $frames
    foreach($frame in $frames){$frame.Dispose()}
}
Write-Output "Created application and tray ICOs in $assetDir"
