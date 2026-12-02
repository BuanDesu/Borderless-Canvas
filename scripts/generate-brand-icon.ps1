# Draw the Rhine-Lab-inspired Fibonacci Compositor application and tray marks at native shell sizes.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assetPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/BorderlessFlatWindow.App/Assets'

function New-BrandFrame([int]$Size, [switch]$Compact) {
    $bitmap = [Drawing.Bitmap]::new($Size, $Size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $shape = [Drawing.Drawing2D.GraphicsPath]::new()
    $basalt = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(19, 24, 22))
    $hairline = [Drawing.Pen]::new([Drawing.Color]::FromArgb(62, 76, 70), 1.6)
    $clinical = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(242, 243, 239))
    $phosphor = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(42, 212, 165))
    $teal = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(19, 140, 109))
    $amber = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(229, 169, 76))
    $silver = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(174, 183, 175))
    $amberPen = [Drawing.Pen]::new([Drawing.Color]::FromArgb(229, 169, 76), 2.2)
    $buffer = [IO.MemoryStream]::new()
    try {
        $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.ScaleTransform($Size / 64.0, $Size / 64.0)
        # Asymmetric chamfered specimen housing (top-right / bottom-left diagonal cuts).
        $shape.AddPolygon([Drawing.PointF[]]@(
            [Drawing.PointF]::new(7, 2),
            [Drawing.PointF]::new(48, 2),
            [Drawing.PointF]::new(62, 16),
            [Drawing.PointF]::new(62, 57),
            [Drawing.PointF]::new(57, 62),
            [Drawing.PointF]::new(16, 62),
            [Drawing.PointF]::new(2, 48),
            [Drawing.PointF]::new(2, 7)
        ))
        $graphics.FillPath($basalt, $shape)
        $graphics.DrawPath($hairline, $shape)
        $graphics.DrawLine($amberPen, [single]47, [single]4, [single]60, [single]17)

        if ($Compact) {
            $graphics.FillRectangle($clinical, 8, 17, 27, 29)
            $graphics.FillRectangle($phosphor, 38, 17, 17, 16)
            $graphics.FillRectangle($amber, 38, 36, 17, 10)
        } else {
            # Registration ticks at top-left and bottom-right.
            $graphics.FillRectangle($amber, [single]8, [single]9, [single]8, [single]2.5)
            $graphics.FillRectangle($silver, [single]48, [single]52.5, [single]8, [single]2.5)
            # 13x8 Fibonacci subdivision into squares of side 8, 5, 3, 2, 1 and 1.
            $unit = 3.6
            $gap = 1.6
            $ox = 8.6
            $oy = 17.5
            $tiles = @(
                @{ X = 0; Y = 0; Side = 8; Brush = $clinical }
                @{ X = 8; Y = 0; Side = 5; Brush = $phosphor }
                @{ X = 10; Y = 5; Side = 3; Brush = $amber }
                @{ X = 8; Y = 6; Side = 2; Brush = $teal }
                @{ X = 8; Y = 5; Side = 1; Brush = $clinical }
                @{ X = 9; Y = 5; Side = 1; Brush = $silver }
            )
            foreach ($tile in $tiles) {
                $side = $unit * $tile.Side - $gap
                $graphics.FillRectangle($tile.Brush,
                    [single]($ox + $unit * $tile.X + $gap / 2),
                    [single]($oy + $unit * $tile.Y + $gap / 2),
                    [single]$side, [single]$side)
            }
        }
        $bitmap.Save($buffer, [Drawing.Imaging.ImageFormat]::Png)
        return ,$buffer.ToArray()
    } finally {
        $buffer.Dispose()
        $amberPen.Dispose()
        $silver.Dispose()
        $amber.Dispose()
        $teal.Dispose()
        $phosphor.Dispose()
        $clinical.Dispose()
        $hairline.Dispose()
        $basalt.Dispose()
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
