using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using Size = System.Windows.Size;

namespace BorderlessFlatWindow.Presentation.DesignSystem;

/// <summary>
/// Renders dynamic, irregular CRT-scanned rectangular cutouts that reveal the real aligned desktop wallpaper
/// underneath the translucent frosted Rhine Lab spatial overview field.
/// </summary>
public sealed class WallpaperPortalLayer : Canvas, IDisposable
{
    private sealed class PortalSlot
    {
        public double LeftFrac;
        public double TopFrac;
        public double WidthFrac;
        public double HeightFrac;
        public bool Pixelated;
        public double AgeSeconds;
        public double OpenDuration;
        public double HoldDuration;
        public double CloseDuration;
        public double GapDuration;
        public double ScanOffset;
        public double ScanSpeed;
    }

    private readonly Random rng = new(0x5248494E);
    private readonly List<PortalSlot> slots = new();
    private readonly DispatcherTimer ambientTimer;
    private RhinePalette activePalette = RhinePalette.ClinicalLight;
    private Size currentSize;
    private bool currentPortalsEnabled = true;
    private bool ambientRunning;
    private BitmapSource? lastRawSource;
    private BitmapSource? cachedFallback;
    private BitmapSource? cachedMosaic;
    private DrawingBrush? cachedScanlineBrush;
    private bool? cachedFallbackDark;
    private bool? cachedScanDark;
    private long lastTickTimestamp;

    public WallpaperPortalLayer()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        ambientTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(42)
        };
        ambientTimer.Tick += (_, _) => OnAmbientTick();
        Unloaded += (_, _) => SetAmbientMotion(false);
    }

    public void SetAmbientMotion(bool active)
    {
        if (ambientRunning == active) return;
        ambientRunning = active;
        if (active)
        {
            if (slots.Count == 0) SeedInitialSlots();
            lastTickTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            ambientTimer.Start();
        }
        else
        {
            ambientTimer.Stop();
        }
    }

    public static BitmapSource CreateOpticalFallbackTexture(RhinePalette p, int width = 320, int height = 180)
    {
        // Clean warm dusk/horizon scenic gradient fallback used strictly when host wallpaper is unavailable or synthetic.
        var stride = width * 4;
        var pixels = new byte[height * stride];
        var dark = p.IsDark;

        for (var y = 0; y < height; y++)
        {
            var v = y / (double)Math.Max(1, height - 1);
            for (var x = 0; x < width; x++)
            {
                var u = x / (double)Math.Max(1, width - 1);
                var ridge = 0.56 + 0.09 * Math.Sin(u * 5.2 + 0.4) + 0.05 * Math.Cos(u * 11.7);
                var ridge2 = 0.68 + 0.07 * Math.Cos(u * 4.1 - 0.9);
                var sunGlow = Math.Exp(-((u - 0.68) * (u - 0.68) * 7.0 + (v - 0.42) * (v - 0.42) * 10.0));
                double r, g, b;

                if (dark)
                {
                    if (v > ridge2) { r = 24; g = 28; b = 32; }
                    else if (v > ridge) { r = 42; g = 50; b = 58; }
                    else
                    {
                        r = 28 + 115 * sunGlow + 26 * v;
                        g = 46 + 82 * sunGlow + 32 * (1 - v);
                        b = 68 + 44 * sunGlow + 42 * (1 - v);
                    }
                }
                else
                {
                    if (v > ridge2) { r = 92; g = 98; b = 96; }
                    else if (v > ridge) { r = 138; g = 148; b = 144; }
                    else
                    {
                        r = 178 + 72 * sunGlow + 34 * v;
                        g = 204 + 34 * sunGlow - 8 * v;
                        b = 222 + 12 * sunGlow - 22 * v;
                    }
                }

                var i = y * stride + x * 4;
                pixels[i] = (byte)Math.Clamp((int)b, 0, 255);
                pixels[i + 1] = (byte)Math.Clamp((int)g, 0, 255);
                pixels[i + 2] = (byte)Math.Clamp((int)r, 0, 255);
                pixels[i + 3] = 255;
            }
        }

        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    public static BitmapSource BuildPixelatedSource(BitmapSource source, int cols = 52, int rows = 30)
    {
        var w = Math.Max(8, cols);
        var h = Math.Max(6, rows);
        var bgra = source.Format == PixelFormats.Pbgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        if (bgra.CanFreeze && !bgra.IsFrozen) bgra.Freeze();

        var srcW = Math.Max(1, bgra.PixelWidth);
        var srcH = Math.Max(1, bgra.PixelHeight);
        var srcStride = srcW * 4;
        var srcPixels = new byte[srcH * srcStride];
        bgra.CopyPixels(srcPixels, srcStride, 0);

        var dstStride = w * 4;
        var dstPixels = new byte[h * dstStride];

        for (var y = 0; y < h; y++)
        {
            var sy0 = y * srcH / h;
            var sy1 = Math.Max(sy0 + 1, (y + 1) * srcH / h);
            for (var x = 0; x < w; x++)
            {
                var sx0 = x * srcW / w;
                var sx1 = Math.Max(sx0 + 1, (x + 1) * srcW / w);
                long sumB = 0, sumG = 0, sumR = 0, count = 0;
                var stepY = Math.Max(1, (sy1 - sy0) / 4);
                var stepX = Math.Max(1, (sx1 - sx0) / 4);
                for (var sy = sy0; sy < sy1; sy += stepY)
                {
                    var rowOff = sy * srcStride;
                    for (var sx = sx0; sx < sx1; sx += stepX)
                    {
                        var off = rowOff + sx * 4;
                        sumB += srcPixels[off];
                        sumG += srcPixels[off + 1];
                        sumR += srcPixels[off + 2];
                        count++;
                    }
                }
                count = Math.Max(1, count);
                var di = y * dstStride + x * 4;
                dstPixels[di] = (byte)(sumB / count);
                dstPixels[di + 1] = (byte)(sumG / count);
                dstPixels[di + 2] = (byte)(sumR / count);
                dstPixels[di + 3] = 255;
            }
        }

        var mosaic = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, dstPixels, dstStride);
        mosaic.Freeze();
        return mosaic;
    }

    public void Update(Size viewportDip, RhinePalette p, bool portalsEnabled, BitmapSource? wallpaper, Rect? focusRectDip = null)
    {
        _ = focusRectDip;
        activePalette = p;
        currentSize = viewportDip;
        currentPortalsEnabled = portalsEnabled;
        EnsureBaseSource(p, wallpaper);
        if (slots.Count == 0) SeedInitialSlots();
        RenderSlots();
    }

    private void SeedInitialSlots()
    {
        slots.Clear();
        (double L, double T, double W, double H, bool Pix, double Phase)[] presets =
        [
            (0.030, 0.055, 0.340, 0.072, false, 0.35), // Wide slender top strip
            (0.215, 0.145, 0.058, 0.330, true,  0.62), // Tall slender vertical slit
            (0.700, 0.045, 0.255, 0.235, false, 0.28), // Large asymmetric window
            (0.875, 0.295, 0.064, 0.345, true,  0.54), // Right slender vertical bar
            (0.025, 0.610, 0.195, 0.265, false, 0.48), // Bold left-lower aperture
            (0.240, 0.785, 0.365, 0.068, true,  0.74), // Wide slender bottom ribbon
            (0.655, 0.655, 0.295, 0.220, false, 0.22), // Large lower-right portal
        ];

        foreach (var seed in presets)
        {
            var hold = 2.0 + rng.NextDouble() * 2.2;
            var total = 0.20 + hold + 0.18 + 0.45;
            slots.Add(new PortalSlot
            {
                LeftFrac = seed.L,
                TopFrac = seed.T,
                WidthFrac = seed.W,
                HeightFrac = seed.H,
                Pixelated = seed.Pix,
                OpenDuration = 0.18,
                HoldDuration = hold,
                CloseDuration = 0.18,
                GapDuration = 0.35 + rng.NextDouble() * 0.55,
                AgeSeconds = seed.Phase * total,
                ScanOffset = rng.NextDouble(),
                ScanSpeed = 0.28 + rng.NextDouble() * 0.25
            });
        }
    }

    private void OnAmbientTick()
    {
        if (!ambientRunning || !currentPortalsEnabled || currentSize.Width < 120 || currentSize.Height < 120)
            return;

        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var dt = lastTickTimestamp > 0 ? Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(lastTickTimestamp, now).TotalSeconds, 0.01, 0.12) : 0.042;
        lastTickTimestamp = now;

        foreach (var slot in slots)
        {
            slot.AgeSeconds += dt;
            slot.ScanOffset = (slot.ScanOffset + dt * slot.ScanSpeed) % 1.0;
            var cycle = slot.OpenDuration + slot.HoldDuration + slot.CloseDuration + slot.GapDuration;
            if (slot.AgeSeconds >= cycle)
            {
                RespawnSlot(slot);
            }
        }

        RenderSlots();
    }

    private void RespawnSlot(PortalSlot slot)
    {
        // Mix wide slender ribbons, tall narrow slits, and bold irregular windows with broad size range
        switch (rng.Next(4))
        {
            case 0: // Slender horizontal strip
                slot.WidthFrac = 0.22 + rng.NextDouble() * 0.26;
                slot.HeightFrac = 0.042 + rng.NextDouble() * 0.055;
                break;
            case 1: // Slender vertical slit
                slot.WidthFrac = 0.038 + rng.NextDouble() * 0.052;
                slot.HeightFrac = 0.22 + rng.NextDouble() * 0.25;
                break;
            case 2: // Large broad architectural aperture
                slot.WidthFrac = 0.19 + rng.NextDouble() * 0.20;
                slot.HeightFrac = 0.17 + rng.NextDouble() * 0.18;
                break;
            default: // Compact irregular rectangle
                slot.WidthFrac = 0.08 + rng.NextDouble() * 0.13;
                slot.HeightFrac = 0.07 + rng.NextDouble() * 0.12;
                break;
        }
        slot.LeftFrac = Math.Clamp(0.02 + rng.NextDouble() * Math.Max(0.02, 0.96 - slot.WidthFrac), 0.02, 0.92);
        slot.TopFrac = Math.Clamp(0.03 + rng.NextDouble() * Math.Max(0.02, 0.92 - slot.HeightFrac), 0.03, 0.89);
        slot.Pixelated = rng.NextDouble() < 0.45;
        slot.OpenDuration = 0.16 + rng.NextDouble() * 0.10;
        slot.HoldDuration = 1.5 + rng.NextDouble() * 2.5;
        slot.CloseDuration = 0.15 + rng.NextDouble() * 0.09;
        slot.GapDuration = 0.20 + rng.NextDouble() * 0.55;
        slot.AgeSeconds = 0;
        slot.ScanOffset = 0;
        slot.ScanSpeed = 0.26 + rng.NextDouble() * 0.30;
    }

    private void RenderSlots()
    {
        var p = activePalette;
        var highContrast = p.IsHighContrast || SystemParameters.HighContrast;
        Children.Clear();
        Width = Math.Max(1, currentSize.Width);
        Height = Math.Max(1, currentSize.Height);

        if (highContrast || !currentPortalsEnabled || currentSize.Width < 120 || currentSize.Height < 120)
            return;

        var activeSource = EnsureBaseSource(p, lastRawSource);
        var mosaicSource = cachedMosaic!;
        var scanBrush = EnsureScanlineBrush(p);

        foreach (var slot in slots)
        {
            var (scaleX, scaleY, alpha) = EvaluateEnvelope(slot);
            if (alpha <= 0.02 || scaleY <= 0.02 || scaleX <= 0.02)
                continue;

            var fullW = Math.Round(Math.Clamp(currentSize.Width * slot.WidthFrac, 42, 620));
            var fullH = Math.Round(Math.Clamp(currentSize.Height * slot.HeightFrac, 24, 420));
            var cx = Math.Round(currentSize.Width * (slot.LeftFrac + slot.WidthFrac * 0.5));
            var cy = Math.Round(currentSize.Height * (slot.TopFrac + slot.HeightFrac * 0.5));
            var w = Math.Max(8, Math.Round(fullW * scaleX));
            var h = Math.Max(3, Math.Round(fullH * scaleY));
            var rect = new Rect(cx - w * 0.5, cy - h * 0.5, w, h);

            RenderCutoutWindow(rect, slot, alpha, activeSource, mosaicSource, scanBrush, p);
        }
    }

    private static (double ScaleX, double ScaleY, double Alpha) EvaluateEnvelope(PortalSlot s)
    {
        var t = s.AgeSeconds;
        if (t < s.OpenDuration)
        {
            // Old-school CRT power-on: stretches horizontally first, then expands vertically
            var p = t / Math.Max(0.01, s.OpenDuration);
            var sx = p < 0.45 ? p / 0.45 : 1.0;
            var sy = p < 0.30 ? 0.06 : Math.Clamp((p - 0.30) / 0.70, 0.06, 1.0);
            return (sx, sy, Math.Min(1.0, p * 1.4));
        }
        t -= s.OpenDuration;
        if (t < s.HoldDuration)
            return (1.0, 1.0, 1.0);

        t -= s.HoldDuration;
        if (t < s.CloseDuration)
        {
            // Classic CRT collapse: vertical squishes into a bright scanline then snaps off
            var p = t / Math.Max(0.01, s.CloseDuration);
            var sy = p < 0.72 ? Math.Max(0.04, 1.0 - p / 0.72) : 0.04;
            var sx = p < 0.72 ? 1.0 : Math.Max(0.0, 1.0 - (p - 0.72) / 0.28);
            return (sx, sy, Math.Clamp(1.0 - p * 0.65, 0.0, 1.0));
        }
        return (0, 0, 0);
    }

    private void RenderCutoutWindow(
        Rect rect,
        PortalSlot slot,
        double alpha,
        BitmapSource fullTex,
        BitmapSource mosaicTex,
        DrawingBrush scanBrush,
        RhinePalette p)
    {
        var tex = slot.Pixelated ? mosaicTex : fullTex;
        if (tex.PixelWidth < 4 || tex.PixelHeight < 4)
            tex = cachedFallback ?? EnsureBaseSource(p, null);

        // Align crop fraction cleanly to exact screen/overview coordinates
        var u = Math.Clamp(rect.Left / Math.Max(1, currentSize.Width), 0, 0.96);
        var v = Math.Clamp(rect.Top / Math.Max(1, currentSize.Height), 0, 0.96);
        var cwFrac = Math.Clamp(rect.Width / Math.Max(1, currentSize.Width), 0.02, 1.0 - u);
        var chFrac = Math.Clamp(rect.Height / Math.Max(1, currentSize.Height), 0.02, 1.0 - v);

        var cropX = Math.Clamp((int)Math.Round(u * tex.PixelWidth), 0, tex.PixelWidth - 2);
        var cropY = Math.Clamp((int)Math.Round(v * tex.PixelHeight), 0, tex.PixelHeight - 2);
        var cropW = Math.Clamp((int)Math.Round(cwFrac * tex.PixelWidth), 2, tex.PixelWidth - cropX);
        var cropH = Math.Clamp((int)Math.Round(chFrac * tex.PixelHeight), 2, tex.PixelHeight - cropY);

        var crop = new CroppedBitmap(tex, new Int32Rect(cropX, cropY, cropW, cropH));
        crop.Freeze();

        var container = new Grid
        {
            Width = rect.Width,
            Height = rect.Height,
            Opacity = alpha,
            Clip = RhineGeometries.ChamferedRect(rect.Width, rect.Height, 2, 6, 2, 2),
            ClipToBounds = true
        };

        // 1. Live aligned desktop wallpaper cutout (sharp or nearest-neighbor mosaic)
        var image = new Image
        {
            Source = crop,
            Stretch = Stretch.Fill,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(image, slot.Pixelated ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        container.Children.Add(image);

        // 2. Old-school CRT horizontal raster scanline mask
        container.Children.Add(new Rectangle { Fill = scanBrush });

        // 3. Sweeping horizontal CRT electron-beam phosphor bar + thin trailing highlight
        if (rect.Height >= 18)
        {
            var beamY = slot.ScanOffset * rect.Height;
            var beamBand = new Rectangle
            {
                Height = Math.Min(18, rect.Height * 0.25),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, Math.Max(0, beamY - 4), 0, 0),
                Fill = new LinearGradientBrush(
                    Color.FromArgb(0, 255, 255, 255),
                    Color.FromArgb(p.IsDark ? (byte)56 : (byte)76, 255, 252, 240),
                    new Point(0, 0), new Point(0, 1))
            };
            container.Children.Add(beamBand);

            container.Children.Add(new Rectangle
            {
                Height = 1.2,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, beamY, 0, 0),
                Fill = p.SignalAmberBright.WithAlpha(p.IsDark ? (byte)135 : (byte)155).ToBrush()
            });
        }

        // 4. Crisp minimal punched-frame aperture bezel
        container.Children.Add(new System.Windows.Shapes.Path
        {
            Data = RhineGeometries.ChamferedRect(rect.Width, rect.Height, 2, 6, 2, 2),
            Stroke = p.StructureBorderStrong.WithAlpha(p.IsDark ? (byte)150 : (byte)165).ToBrush(),
            StrokeThickness = 1.0,
            Fill = Brushes.Transparent
        });

        SetLeft(container, rect.Left);
        SetTop(container, rect.Top);
        Children.Add(container);
    }

    private BitmapSource EnsureBaseSource(RhinePalette p, BitmapSource? wallpaper)
    {
        if (wallpaper is not null)
        {
            if (!ReferenceEquals(lastRawSource, wallpaper) || cachedMosaic is null)
            {
                lastRawSource = wallpaper;
                cachedMosaic = BuildPixelatedSource(wallpaper, 64, 36);
            }
            return wallpaper;
        }

        if (cachedFallback is null || cachedFallbackDark != p.IsDark || lastRawSource is not null)
        {
            lastRawSource = null;
            cachedFallbackDark = p.IsDark;
            cachedFallback = CreateOpticalFallbackTexture(p, 320, 180);
            cachedMosaic = BuildPixelatedSource(cachedFallback, 64, 36);
        }
        return cachedFallback;
    }

    private DrawingBrush EnsureScanlineBrush(RhinePalette p)
    {
        if (cachedScanlineBrush is not null && cachedScanDark == p.IsDark)
            return cachedScanlineBrush;

        cachedScanDark = p.IsDark;
        var darkLine = Color.FromArgb(p.IsDark ? (byte)64 : (byte)44, 18, 20, 22);
        var group = new DrawingGroup();
        var stripe = new SolidColorBrush(darkLine);
        stripe.Freeze();
        group.Children.Add(new GeometryDrawing(stripe, null, new RectangleGeometry(new Rect(0, 1.5, 4, 1.5))));
        group.Freeze();

        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.None,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 4, 3)
        };
        brush.Freeze();
        return cachedScanlineBrush = brush;
    }

    public void Dispose() => SetAmbientMotion(false);
}
