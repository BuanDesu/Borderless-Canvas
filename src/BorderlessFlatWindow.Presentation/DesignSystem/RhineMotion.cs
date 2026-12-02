using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BorderlessFlatWindow.Application.Preferences;

namespace BorderlessFlatWindow.Presentation.DesignSystem;

/// <summary>Animation helpers for 45-degree reveals, optical transitions, scramble text, and telemetry rolling numbers.</summary>
public static class RhineMotion
{
    public static Brush? CreateDiagonalRevealMask(double progress)
    {
        if (progress >= 0.999) return null;
        if (progress <= 0.001) return Brushes.Transparent;
        var span = 0.24;
        var edge = progress * (1 + span);
        var a = Math.Clamp(edge - span, 0, 1);
        var b = Math.Clamp(edge, 0, 1);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop(Colors.White, 0));
        brush.GradientStops.Add(new GradientStop(Colors.White, a));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, b));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        brush.Freeze();
        return brush;
    }

    internal static Pen ToFrozen(this Pen pen)
    {
        pen.Freeze();
        return pen;
    }

    internal static Brush ToFrozen(this Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Lightweight time-bounded GPU transition adorner supporting Scan, Iris, Matrix Decode, and Diagonal Doors.</summary>
public sealed class RhineTransitionOverlay : FrameworkElement
{
    private TransitionEffectKind kind = TransitionEffectKind.Scan;
    private RhinePalette palette = RhineTheme.Current;
    private double progress = 1;
    private long startedAt;
    private EventHandler? renderHandler;
    private double durationMs = 360;

    public RhineTransitionOverlay()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        SnapsToDevicePixels = true;
        Unloaded += (_, _) => Stop();
    }

    public bool IsPlaying => renderHandler is not null;

    public void Play(TransitionEffectKind effect, RhinePalette nextPalette, bool allowAnimation, double duration = 360)
    {
        Stop();
        palette = nextPalette;
        kind = effect;
        var scaled = effect switch
        {
            TransitionEffectKind.Iris => Math.Max(duration, 640),
            TransitionEffectKind.Decode => Math.Max(duration, 720),
            _ => duration
        };
        durationMs = Math.Clamp(scaled, 140, 1200);

        if (!allowAnimation || effect == TransitionEffectKind.Reduced || !SystemParameters.ClientAreaAnimation || RenderCapability.Tier == 0)
            return;

        progress = 0;
        startedAt = Stopwatch.GetTimestamp();
        Visibility = Visibility.Visible;
        renderHandler = OnRendering;
        CompositionTarget.Rendering += renderHandler;
        InvalidateVisual();
    }

    public void Stop()
    {
        if (renderHandler is not null)
        {
            CompositionTarget.Rendering -= renderHandler;
            renderHandler = null;
        }
        progress = 1;
        Visibility = Visibility.Collapsed;
    }

    private void OnRendering(object? sender, EventArgs args)
    {
        var t = Math.Clamp(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds / durationMs, 0, 1);
        progress = kind is TransitionEffectKind.Iris or TransitionEffectKind.Decode
            ? t * t * (3.0 - 2.0 * t)
            : 1 - Math.Pow(1 - t, 3);
        InvalidateVisual();
        if (t >= 1) Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (progress >= 0.999 || ActualWidth < 8 || ActualHeight < 8 || palette.IsHighContrast) return;

        var w = ActualWidth;
        var h = ActualHeight;
        var p = palette;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        switch (kind)
        {
            case TransitionEffectKind.Scan:
                RenderScan(dc, w, h, p, dpi);
                break;
            case TransitionEffectKind.Iris:
                RenderIris(dc, w, h, p);
                break;
            case TransitionEffectKind.Decode:
                RenderDecode(dc, w, h, p);
                break;
            case TransitionEffectKind.Doors:
                RenderDoors(dc, w, h, p);
                break;
        }
    }

    private void RenderScan(DrawingContext dc, double w, double h, RhinePalette p, double dpi)
    {
        var y = progress * h;
        var bandTop = Math.Max(0, y - h * 0.16);
        var bandRect = new Rect(0, bandTop, w, Math.Max(0, y - bandTop));
        if (bandRect.Height > 1)
        {
            var grad = new LinearGradientBrush(
                Colors.Transparent,
                p.SignalAmber.ToMedia(54),
                new Point(0, 0), new Point(0, 1));
            grad.Freeze();
            dc.DrawRectangle(grad, null, bandRect);
        }

        var glowPen = new Pen(p.SignalFiber.ToBrush(120), 4.0).ToFrozen();
        var beamPen = new Pen(p.SignalAmberBright.ToBrush(240), 1.8).ToFrozen();
        dc.DrawLine(glowPen, new Point(0, y), new Point(w, y));
        dc.DrawLine(beamPen, new Point(0, y), new Point(w, y));

        // Four inward-snapping corner calibration brackets
        var spread = (1.0 - progress) * 14.0;
        var cRect = new Rect(10 + spread, 10 + spread, Math.Max(8, w - 20 - spread * 2), Math.Max(8, h - 20 - spread * 2));
        RhineGeometries.DrawCornerBrackets(dc, cRect, p.SignalAmberBright.WithAlpha((byte)(210 * (1.0 - progress * 0.5))).ToMedia(), 16, 1.5);

        if (w >= 220)
        {
            var txt = new FormattedText($"SYNC {(int)Math.Round(progress * 100):00}%", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(RhineTheme.MonoMediaFont, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                10, p.SignalAmberBright.ToBrush(), dpi);
            dc.DrawText(txt, new Point(Math.Max(14, w - txt.Width - 22), Math.Clamp(y - 16, 8, h - 20)));
        }
    }

    private void RenderIris(DrawingContext dc, double w, double h, RhinePalette p)
    {
        var center = new Point(w * 0.5, h * 0.5);
        var maxR = Math.Sqrt(w * w + h * h) * 0.55;
        var radius = Math.Max(16, (0.14 + progress * 0.92) * maxR);
        var alpha = (byte)Math.Clamp((1.0 - progress) * 210, 0, 255);

        var outerPen = new Pen(p.SignalAmberBright.ToBrush(alpha), 2.0).ToFrozen();
        var arcPen = new Pen(p.SignalFiber.ToBrush((byte)(alpha * 0.75)), 1.3) { DashStyle = new DashStyle([18, 10], progress * 6.0) }.ToFrozen();
        dc.DrawEllipse(null, outerPen, center, radius, radius);
        dc.DrawEllipse(null, arcPen, center, radius * 0.82, radius * 0.82);

        RhineGeometries.DrawRhineHexSeal(dc, center, Math.Min(72, radius * 0.45), progress * 90.0, p);
    }

    private void RenderDecode(DrawingContext dc, double w, double h, RhinePalette p)
    {
        const int cols = 8;
        const int rows = 5;
        var cellW = w / cols;
        var cellH = h / rows;
        var veilBrush = p.CanvasBackdropSolid.ToBrush((byte)Math.Clamp((1.0 - progress) * 215, 0, 255));
        var rimPen = new Pen(p.SignalAmber.ToBrush(110), 0.8).ToFrozen();

        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
        {
            var threshold = (c * 0.065) + (r * 0.085);
            if (progress > threshold + 0.35) continue;
            var local = Math.Clamp((progress - threshold) / 0.35, 0, 1);
            var shrink = local * Math.Min(cellW, cellH) * 0.42;
            var cell = new Rect(c * cellW + shrink * 0.5, r * cellH + shrink * 0.5, Math.Max(0, cellW - shrink), Math.Max(0, cellH - shrink));
            dc.DrawRectangle(veilBrush, rimPen, cell);
        }
    }

    private void RenderDoors(DrawingContext dc, double w, double h, RhinePalette p)
    {
        var half = w * 0.56;
        var shift = progress * half;
        var skew = h * 0.12;
        var fill = p.SurfaceElevated.ToBrush((byte)Math.Clamp((1.0 - progress * 0.45) * 235, 0, 255));
        var edgePen = new Pen(p.SignalAmberBright.ToBrush(220), 2.0).ToFrozen();

        var leftDoor = new StreamGeometry();
        using (var ctx = leftDoor.Open())
        {
            var rx = Math.Max(0, half - shift);
            ctx.BeginFigure(new Point(0, 0), true, true);
            ctx.LineTo(new Point(rx, 0), true, false);
            ctx.LineTo(new Point(Math.Max(0, rx - skew), h), true, false);
            ctx.LineTo(new Point(0, h), true, false);
        }
        leftDoor.Freeze();

        var rightDoor = new StreamGeometry();
        using (var ctx = rightDoor.Open())
        {
            var lx = Math.Min(w, w - half + shift);
            ctx.BeginFigure(new Point(Math.Min(w, lx + skew), 0), true, true);
            ctx.LineTo(new Point(w, 0), true, false);
            ctx.LineTo(new Point(w, h), true, false);
            ctx.LineTo(new Point(lx, h), true, false);
        }
        rightDoor.Freeze();

        dc.DrawGeometry(fill, edgePen, leftDoor);
        dc.DrawGeometry(fill, edgePen, rightDoor);
    }
}

/// <summary>Tabular telemetry integer readout with optional rapid roll-up interpolation.</summary>
public sealed class RollingCounter : TextBlock
{
    private int currentValue;
    private int startValue;
    private int targetValue;
    private long startedAt;
    private EventHandler? renderHandler;
    private bool animate = true;

    public string Format { get; set; } = "00";
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";

    public RollingCounter()
    {
        FontFamily = RhineTheme.MonoMediaFont;
        Text = FormatValue(0);
        Unloaded += (_, _) => Stop();
    }

    public void SetValue(int value, bool allowAnimation)
    {
        animate = allowAnimation;
        if (targetValue == value && renderHandler is null)
        {
            Text = FormatValue(value);
            return;
        }
        if (!animate || !IsLoaded || value == currentValue)
        {
            Stop();
            currentValue = startValue = targetValue = value;
            Text = FormatValue(value);
            return;
        }
        startValue = currentValue;
        targetValue = value;
        startedAt = Stopwatch.GetTimestamp();
        if (renderHandler is not null) return;
        renderHandler = OnRendering;
        CompositionTarget.Rendering += renderHandler;
    }

    private void OnRendering(object? sender, EventArgs args)
    {
        var t = Math.Clamp(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds / 180.0, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        currentValue = (int)Math.Round(startValue + (targetValue - startValue) * eased);
        Text = FormatValue(currentValue);
        if (t >= 1)
        {
            currentValue = targetValue;
            Text = FormatValue(currentValue);
            Stop();
        }
    }

    private string FormatValue(int value) => $"{Prefix}{value.ToString(Format)}{Suffix}";

    private void Stop()
    {
        if (renderHandler is null) return;
        CompositionTarget.Rendering -= renderHandler;
        renderHandler = null;
    }
}
