# Draw the original application and tray marks at their native shell sizes.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assetPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/BorderlessFlatWindow.App/Assets'

function New-BrandFrame([int]$Size, [switch]$Compact) {
    $bitmap = [Drawing.Bitmap]::new($Size, $Size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $shape = [Drawing.Drawing2D.GraphicsPath]::new()
    $ink = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(23, 54, 53))
    $ivory = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(246, 245, 228))
    $mint = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(137, 209, 187))
    $gold = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(236, 190, 114))
    $buffer = [IO.MemoryStream]::new()
    try {
        $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.ScaleTransform($Size / 64.0, $Size / 64.0)
        $shape.AddArc(2, 2, 24, 24, 180, 90)
        $shape.AddArc(38, 2, 24, 24, 270, 90)
        $shape.AddArc(38, 38, 24, 24, 0, 90)
        $shape.AddArc(2, 38, 24, 24, 90, 90)
        $shape.CloseFigure()
        $graphics.FillPath($ink, $shape)
        if ($Compact) {
            # Keep the recognizable large tile and the two stacked tiles on the right.
            $graphics.FillRectangle($ivory, 7, 17, 29, 30)
            $graphics.FillRectangle($mint, 40, 17, 17, 16)
            $graphics.FillRectangle($gold, 40, 37, 17, 10)
        } else {
            # A 13×8 rectangle split into squares of side 8, 5, 3, 2, 1 and 1.
            $gap = 1.5
            $tiles = @(
                @{ X = 0; Y = 0; Side = 8; Brush = $ivory }
                @{ X = 8; Y = 0; Side = 5; Brush = $mint }
                @{ X = 10; Y = 5; Side = 3; Brush = $gold }
                @{ X = 8; Y = 6; Side = 2; Brush = $mint }
                @{ X = 8; Y = 5; Side = 1; Brush = $gold }
                @{ X = 9; Y = 5; Side = 1; Brush = $ivory }
            )
            foreach ($tile in $tiles) {
                $side = 4 * $tile.Side - $gap
                $graphics.FillRectangle($tile.Brush, [single](6 + 4 * $tile.X + $gap / 2), [single](16 + 4 * $tile.Y + $gap / 2),
                    [single]$side, [single]$side)
            }
        }
        $bitmap.Save($buffer, [Drawing.Imaging.ImageFormat]::Png)
        return ,$buffer.ToArray()
    } finally {
        $buffer.Dispose()
        $gold.Dispose()
        $mint.Dispose()
        $ivory.Dispose()
        $ink.Dispose()
        $shape.Dispose()
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Write-BrandIcon([string]$FileName, [int[]]$Sizes, [switch]$Compact) {
    $images = foreach ($size in $Sizes) { New-BrandFrame $size -Compact:($Compact -or $size -lt 32) }
    $stream = [IO.File]::Create((Join-Path $assetPath $FileName))
    $writer = [IO.BinaryWriter]::new($stream)
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$images.Count)
        $offset = 6 + 16 * $images.Count
        for ($i = 0; $i -lt $images.Count; $i++) {
            $dimension = if ($Sizes[$i] -eq 256) { 0 } else { $Sizes[$i] }
            $writer.Write([byte]$dimension)
            $writer.Write([byte]$dimension)
            $writer.Write([byte]0)
            $writer.Write([byte]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([uint32]$images[$i].Length)
            $writer.Write([uint32]$offset)
            $offset += $images[$i].Length
        }
        foreach ($bytes in $images) { $writer.Write([byte[]]$bytes) }
    } finally {
        $writer.Dispose()
    }
}

Write-BrandIcon 'Borderless.ico' @(16, 20, 24, 32, 48, 64, 128, 256)
Write-BrandIcon 'Tray.ico' @(16, 20, 24, 32, 40, 48, 64) -Compact
