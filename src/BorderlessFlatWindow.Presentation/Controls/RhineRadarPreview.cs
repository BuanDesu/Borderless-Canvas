using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Controls;

/// <summary>WPF vector blueprint & live spatial radar preview.</summary>
public sealed class RhineRadarPreview : FrameworkElement
{
    private readonly List<(Guid Id, Rect Bounds)> hitRegions = new();
    private CanvasWorkspace? workspace;
    private RectD[] viewports = [];
    private RhinePalette palette = RhineTheme.Current;
    private Guid? activeWindowId;
    private OverviewProjection? projection;
    private int scale = 1;
    private RectD? customWorldFocus;

    public event Action<Guid>? WindowClicked;
    public event Action? FitCompleted;

    public RhineRadarPreview()
    {
        Focusable = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        ClipToBounds = true;
        AutomationProperties.SetName(this, "空间雷达预览");
        MouseLeftButtonDown += OnMouseDown;
    }

    public OverviewProjection? CurrentProjection => projection;
    public Guid? ActiveWindowId { get => activeWindowId; set { activeWindowId = value; InvalidateVisual(); } }

    public void BindWorkspace(CanvasWorkspace? nextWorkspace, RectD[]? monitorViewports = null)
    {
        workspace = nextWorkspace;
        viewports = monitorViewports ?? [];
        InvalidateVisual();
    }

    public void SetCustomFocus(RectD? region)
    {
        customWorldFocus = region;
        InvalidateVisual();
    }

    public void ApplyPalette(RhinePalette next)
    {
        palette = next;
        InvalidateVisual();
    }

    public void FitToContent()
    {
        customWorldFocus = null;
        InvalidateVisual();
        FitCompleted?.Invoke();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(this);
        for (var i = hitRegions.Count - 1; i >= 0; i--)
        {
            if (hitRegions[i].Bounds.Contains(pt))
            {
                WindowClicked?.Invoke(hitRegions[i].Id);
                e.Handled = true;
                return;
            }
        }
    }

    public void EnsureProjectionForCheck(Size size)
    {
        var minSide = Math.Min(size.Width, size.Height);
        if (minSide <= 2) { projection = null; return; }
        var pad = Math.Min(minSide * 0.42, Math.Clamp(minSide / 6d, 0d, 36d));
        var bounds = ComputeWorldBounds();
        projection = OverviewProjection.Fit(bounds, new SizeD(size.Width, size.Height), pad);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 4 || height < 4) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        scale = Math.Max(1, (int)Math.Round(dpi));

        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;

        // Z1 Recessed OLED cavity + blueprint grid
        var frameRect = new Rect(0.5, 0.5, Math.Max(0, width - 1), Math.Max(0, height - 1));
        var outerGeom = RhineGeometries.ChamferedRect(frameRect, 4, 12, 4, 12);
        if (highContrast)
        {
            var borderPen = new Pen(SystemColors.WindowTextBrush, 1);
            borderPen.Freeze();
            dc.DrawGeometry(SystemColors.WindowBrush, borderPen, outerGeom);
        }
        else
        {
            var fillPen = new Pen(p.StructureBorder.ToBrush(), 1);
            fillPen.Freeze();
            dc.DrawGeometry(p.WellBacking.ToBrush(), fillPen, outerGeom);
        }

        dc.PushClip(outerGeom);
        if (!highContrast)
        {
            dc.DrawRectangle(RhineGeometries.DotGridBrush(p.GridHairline.ToMedia(), spacing: 18, radius: 0.75), null, new Rect(0, 0, width, height));
            RhineGeometries.DrawRecessedWell(dc, new Rect(1, 1, Math.Max(0, width - 2), Math.Max(0, height - 2)), 4, p);
        }

        var minSide = Math.Min(width, height);
        if (minSide > 10)
        {
            var pad = Math.Min(minSide * 0.42, Math.Clamp(minSide / 6.0, 0.0, 36.0));
            var worldBounds = ComputeWorldBounds();
            projection = OverviewProjection.Fit(worldBounds, new SizeD(width, height), pad);

            hitRegions.Clear();
            DrawAxesAndOrigin(dc, p, highContrast, width, height, dpi);
            DrawViewports(dc, p, highContrast);

            var windows = workspace?.Windows;
            if (windows is null || windows.Count == 0)
            {
                DrawCalibrationEmptyState(dc, p, highContrast, width, height, dpi);
            }
            else
            {
                DrawFiberLinks(dc, windows, p, highContrast);
                var ordered = windows.OrderBy(w => w.Id == activeWindowId).ToList();
                for (var i = 0; i < ordered.Count; i++)
                    DrawWindowBlock(dc, ordered[i], p, highContrast, dpi);
            }
        }
        else
        {
            projection = null;
            hitRegions.Clear();
        }

        // Corner calibration ticks
        if (width > 32 && height > 32)
        {
            var tickPen = new Pen(p.StructureBorderStrong.ToBrush(), 1.2);
            tickPen.Freeze();
            dc.DrawLine(tickPen, new Point(6, 12), new Point(6, 6));
            dc.DrawLine(tickPen, new Point(6, 6), new Point(12, 6));
            dc.DrawLine(tickPen, new Point(width - 12, height - 6), new Point(width - 6, height - 6));
            dc.DrawLine(tickPen, new Point(width - 6, height - 6), new Point(width - 6, height - 12));
        }

        dc.Pop();
    }

    private IReadOnlyList<RectD> ComputeWorldBounds()
    {
        var regions = new List<RectD>();
        if (workspace is not null)
        {
            regions.Add(workspace.Camera.Bounds);
            regions.AddRange(workspace.Windows.Select(w => w.Bounds));
        }
        if (customWorldFocus is { } custom) regions.Add(custom);
        foreach (var v in viewports) regions.Add(v);
        if (regions.Count == 0) regions.Add(new RectD(new(-640, -360), new(1280, 720)));
        return regions;
    }

    private void DrawAxesAndOrigin(DrawingContext dc, RhinePalette p, bool highContrast, double width, double height, double dpi)
    {
        if (projection is null) return;
        var origin = projection.ToMap(PointD.Zero);
        var axisPen = new Pen(highContrast ? SystemColors.GrayTextBrush : p.GridHairline.ToBrush(170), 1);
        axisPen.Freeze();

        if (origin.X >= 0 && origin.X <= width)
            dc.DrawLine(axisPen, new Point(origin.X, 0), new Point(origin.X, height));
        if (origin.Y >= 0 && origin.Y <= height)
            dc.DrawLine(axisPen, new Point(0, origin.Y), new Point(width, origin.Y));

        if (!highContrast && width >= 120 && height >= 90)
        {
            var r = Math.Min(width, height) * 0.34;
            var angle = workspace is null ? 15.0 : (workspace.Camera.Position.X + workspace.Camera.Position.Y) * 0.04;
            RhineGeometries.DrawRhineHexSeal(dc, new Point(width * 0.5, height * 0.5), r, angle, p);
        }

        if (width >= 140 && height >= 90 && origin.X >= 6 && origin.X <= width - 78 && origin.Y >= 12 && origin.Y <= height - 18)
        {
            var label = FormatText("(0, 0)", RhineTheme.MonoMediaFont, 9, highContrast ? SystemColors.GrayTextBrush : p.InkMuted.ToBrush(190), dpi);
            dc.DrawText(label, new Point(origin.X + 4, origin.Y + 2));
        }
    }

    private void DrawFiberLinks(DrawingContext dc, IReadOnlyList<CanvasWindow> windows, RhinePalette p, bool highContrast)
    {
        if (projection is null || windows.Count == 0 || workspace is null || highContrast) return;
        var camMap = projection.ToMap(workspace.Camera.Bounds);
        var hub = new Point(camMap.Position.X + camMap.Size.Width * 0.5, camMap.Position.Y + camMap.Size.Height * 0.5);
        var linkPen = new Pen(p.SignalFiber.ToBrush(110), 1.1) { DashStyle = new DashStyle([8, 4], 0) };
        linkPen.Freeze();

        foreach (var w in windows)
        {
            var m = projection.ToMap(w.Bounds);
            if (m.Size.Width < 3 || m.Size.Height < 3) continue;
            var target = new Point(m.Position.X + m.Size.Width * 0.5, m.Position.Y + m.Size.Height * 0.5);
            var midX = (hub.X + target.X) * 0.5;
            dc.DrawLine(linkPen, hub, new Point(midX, hub.Y));
            dc.DrawLine(linkPen, new Point(midX, hub.Y), new Point(midX, target.Y));
            dc.DrawLine(linkPen, new Point(midX, target.Y), target);
        }
    }

    private void DrawViewports(DrawingContext dc, RhinePalette p, bool highContrast)
    {
        if (projection is null) return;
        if (viewports.Length > 0)
        {
            var vpPen = new Pen(highContrast ? SystemColors.WindowTextBrush : p.StructureBorderStrong.ToBrush(180), 1)
            {
                DashStyle = DashStyles.Dash
            };
            vpPen.Freeze();
            foreach (var vp in viewports)
            {
                var r = projection.ToMap(vp);
                if (r.Size.Width >= 4 && r.Size.Height >= 4)
                    dc.DrawRectangle(null, vpPen, new Rect(r.Position.X, r.Position.Y, r.Size.Width, r.Size.Height));
            }
        }

        if (workspace is not null)
        {
            var cam = projection.ToMap(workspace.Camera.Bounds);
            if (cam.Size.Width >= 4 && cam.Size.Height >= 4)
            {
                var camPen = new Pen(highContrast ? SystemColors.HighlightBrush : p.SignalAmber.ToBrush(), 1.5);
                camPen.Freeze();
                dc.DrawRectangle(p.SignalAmberSurface.ToBrush(14), camPen, new Rect(cam.Position.X, cam.Position.Y, cam.Size.Width, cam.Size.Height));
            }
        }
    }

    private void DrawWindowBlock(DrawingContext dc, CanvasWindow window, RhinePalette p, bool highContrast, double dpi)
    {
        if (projection is null) return;
        var mapped = projection.ToMap(window.Bounds);
        if (mapped.Size.Width < 3 || mapped.Size.Height < 3) return;

        var rect = new Rect(mapped.Position.X, mapped.Position.Y, mapped.Size.Width, mapped.Size.Height);
        hitRegions.Add((window.Id, rect));

        var selected = window.Id == activeWindowId;
        var chamfer = Math.Clamp(Math.Min(rect.Width, rect.Height) * 0.14, 2, 7);
        var geom = RhineGeometries.ChamferedRect(rect, 2, chamfer, 2, 2);

        if (!highContrast && rect.Width >= 8 && rect.Height >= 8)
        {
            var shadowRect = new Rect(rect.X + (selected ? 3 : 2), rect.Y + (selected ? 3.5 : 2), rect.Width, rect.Height);
            dc.DrawGeometry(p.DropShadowColor.ToBrush(), null, RhineGeometries.ChamferedRect(shadowRect, 2, chamfer, 2, 2));
        }

        var fill = highContrast
            ? (selected ? SystemColors.HighlightBrush : SystemColors.WindowBrush)
            : (selected ? p.SurfaceElevated : p.SurfaceGlass).ToBrush();
        var border = highContrast
            ? (selected ? SystemColors.HighlightBrush : SystemColors.WindowTextBrush)
            : (selected ? p.SignalAmberBright : p.StructureBorderStrong).ToBrush();
        var pen = new Pen(border, selected ? 1.8 : 1.0);
        pen.Freeze();
        dc.DrawGeometry(fill, pen, geom);

        if (!highContrast && rect.Width >= 46 && rect.Height >= 28)
        {
            dc.PushClip(geom);
            dc.DrawRectangle(p.HeaderBarFill.ToBrush(), null, new Rect(rect.Left, rect.Top, rect.Width, 12));
            dc.Pop();
        }

        if (!highContrast)
            RhineGeometries.DrawMachinedBevel(dc, rect, 2, chamfer, 2, 2, p, elevation: 0);

        // Left vertical telemetry stripe
        if (rect.Width > 12 && rect.Height > 12)
        {
            var stripeBrush = highContrast
                ? SystemColors.HighlightBrush
                : (selected ? p.SignalAmberBright : p.SignalPhosphor).ToBrush();
            dc.DrawRectangle(stripeBrush, null, new Rect(rect.Left + 1.5, rect.Top + (rect.Height >= 28 ? 14 : 3), 2.5, Math.Max(2, rect.Height - (rect.Height >= 28 ? 17 : 6))));
        }

        if (rect.Width >= 44 && rect.Height >= 22 && !string.IsNullOrWhiteSpace(window.Title))
        {
            var hasHeader = !highContrast && rect.Width >= 46 && rect.Height >= 28;
            var textBrush = highContrast
                ? (selected ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush)
                : (hasHeader ? p.HeaderBarInk : p.InkPrimary).ToBrush();
            var label = FormatText(window.Title, RhineTheme.PrimaryMediaFont, hasHeader ? 9.2 : 10.5, textBrush, dpi);
            label.MaxTextWidth = Math.Max(8, rect.Width - 14);
            label.MaxTextHeight = hasHeader ? 11 : Math.Max(12, rect.Height - 4);
            label.Trimming = TextTrimming.CharacterEllipsis;
            var textY = hasHeader ? rect.Top + 0.5 : rect.Top + (rect.Height - Math.Min(label.Height, rect.Height - 4)) * 0.5;
            dc.DrawText(label, new Point(rect.Left + 6, textY));
        }
    }

    private void DrawCalibrationEmptyState(DrawingContext dc, RhinePalette p, bool highContrast, double width, double height, double dpi)
    {
        var cx = width * 0.5;
        var cy = height * 0.5 - (height >= 140 ? 12 : 0);
        var radius = Math.Clamp(Math.Min(width, height) * 0.14, 8, 28);

        var ringPen = new Pen(highContrast ? SystemColors.GrayTextBrush : p.StructureBorderStrong.ToBrush(190), 1.2);
        ringPen.Freeze();
        var oct = new StreamGeometry();
        using (var ctx = oct.Open())
        {
            var c = radius * 0.42;
            ctx.BeginFigure(new Point(cx - radius + c, cy - radius), true, true);
            ctx.LineTo(new Point(cx + radius - c, cy - radius), true, false);
            ctx.LineTo(new Point(cx + radius, cy - radius + c), true, false);
            ctx.LineTo(new Point(cx + radius, cy + radius - c), true, false);
            ctx.LineTo(new Point(cx + radius - c, cy + radius), true, false);
            ctx.LineTo(new Point(cx - radius + c, cy + radius), true, false);
            ctx.LineTo(new Point(cx - radius, cy + radius - c), true, false);
            ctx.LineTo(new Point(cx - radius, cy - radius + c), true, false);
        }
        oct.Freeze();
        dc.DrawGeometry(null, ringPen, oct);

        var innerPen = new Pen(highContrast ? SystemColors.HighlightBrush : p.SignalPhosphor.ToBrush(190), 1.4);
        innerPen.Freeze();
        dc.DrawLine(innerPen, new Point(cx - radius * 0.48, cy), new Point(cx + radius * 0.48, cy));
        dc.DrawLine(innerPen, new Point(cx, cy - radius * 0.48), new Point(cx, cy + radius * 0.48));

        if (height >= 130 && width >= 180)
        {
            var msg = FormatText("STANDBY // 为窗口留一点自由", RhineTheme.MonoMediaFont, 11, highContrast ? SystemColors.GrayTextBrush : p.InkMuted.ToBrush(), dpi);
            dc.DrawText(msg, new Point(cx - msg.Width * 0.5, cy + radius + 14));
        }
    }

    private FormattedText FormatText(string text, FontFamily font, double size, Brush brush, double dpi) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush, dpi);
}
