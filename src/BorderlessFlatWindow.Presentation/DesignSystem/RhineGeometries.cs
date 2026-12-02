using System;
using System.Windows;
using System.Windows.Media;

namespace BorderlessFlatWindow.Presentation.DesignSystem;

/// <summary>Vector geometry and pattern primitives for the Rhine Lab design language.</summary>
public static class RhineGeometries
{
    public static StreamGeometry ChamferedRect(double width, double height, double topLeft, double topRight, double bottomRight, double bottomLeft)
        => ChamferedRect(new Rect(0, 0, Math.Max(0, width), Math.Max(0, height)), topLeft, topRight, bottomRight, bottomLeft);

    public static StreamGeometry ChamferedRect(Rect rect, double chamfer)
        => ChamferedRect(rect, chamfer, chamfer, chamfer, chamfer);

    public static StreamGeometry ChamferedRect(Rect rect, double topLeft, double topRight, double bottomRight, double bottomLeft)
    {
        var geometry = new StreamGeometry();
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            geometry.Freeze();
            return geometry;
        }
        var maxHalf = Math.Min(rect.Width, rect.Height) * 0.48;
        var tl = Math.Clamp(topLeft, 0, maxHalf);
        var tr = Math.Clamp(topRight, 0, maxHalf);
        var br = Math.Clamp(bottomRight, 0, maxHalf);
        var bl = Math.Clamp(bottomLeft, 0, maxHalf);

        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(rect.Left + tl, rect.Top), isFilled: true, isClosed: true);
            context.LineTo(new Point(rect.Right - tr, rect.Top), true, false);
            if (tr > 0) context.LineTo(new Point(rect.Right, rect.Top + tr), true, false);
            context.LineTo(new Point(rect.Right, rect.Bottom - br), true, false);
            if (br > 0) context.LineTo(new Point(rect.Right - br, rect.Bottom), true, false);
            context.LineTo(new Point(rect.Left + bl, rect.Bottom), true, false);
            if (bl > 0) context.LineTo(new Point(rect.Left, rect.Bottom - bl), true, false);
            context.LineTo(new Point(rect.Left, rect.Top + tl), true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    public static DrawingBrush DotGridBrush(Color dotColor, double spacing = 16, double radius = 0.75)
    {
        var dot = new GeometryDrawing(new SolidColorBrush(dotColor), null, new EllipseGeometry(new Point(spacing * 0.5, spacing * 0.5), radius, radius));
        var brush = new DrawingBrush(dot)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, spacing, spacing)
        };
        brush.Freeze();
        return brush;
    }

    public static DrawingBrush DiagonalHatchBrush(Color lineColor, double spacing = 7, double thickness = 1)
    {
        var group = new GeometryGroup();
        group.Children.Add(new LineGeometry(new Point(-spacing, spacing), new Point(spacing, -spacing)));
        group.Children.Add(new LineGeometry(new Point(0, spacing * 2), new Point(spacing * 2, 0)));
        var pen = new Pen(new SolidColorBrush(lineColor), thickness);
        var drawing = new GeometryDrawing(null, pen, group);
        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.None,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, spacing, spacing)
        };
        brush.Freeze();
        return brush;
    }

    public static System.Windows.Media.Brush CreatePrismReliefBrush(RhinePalette palette)
    {
        var brush = new System.Windows.Media.LinearGradientBrush(
            palette.PrismLight.ToMedia(),
            palette.PrismShade.ToMedia(),
            new Point(0, 0),
            new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    public static void DrawMachinedBevel(DrawingContext dc, Rect rect, double tl, double tr, double br, double bl, RhinePalette p, int elevation = 1)
    {
        if (p.IsHighContrast || rect.Width < 8 || rect.Height < 8) return;
        if (elevation > 0)
        {
            var shadowDy = elevation >= 2 ? 5.0 : 3.0;
            var shadowDx = elevation >= 2 ? 3.0 : 1.5;
            var shadowRect = new Rect(rect.X + shadowDx, rect.Y + shadowDy, rect.Width, rect.Height);
            dc.DrawGeometry(p.DropShadowColor.ToBrush(), null, ChamferedRect(shadowRect, tl, tr, br, bl));
        }

        // Specular top-left catchlight edge + bottom-right shade rim
        var hiPen = new Pen(p.BevelHighlight.ToBrush(), 1.0);
        var loPen = new Pen(p.BevelShadow.ToBrush(), 1.0);
        hiPen.Freeze();
        loPen.Freeze();

        dc.DrawLine(hiPen, new Point(rect.Left + tl + 1, rect.Top + 1), new Point(rect.Right - tr - 1, rect.Top + 1));
        dc.DrawLine(hiPen, new Point(rect.Left + 1, rect.Top + tl + 1), new Point(rect.Left + 1, rect.Bottom - bl - 1));
        dc.DrawLine(loPen, new Point(rect.Left + bl + 1, rect.Bottom - 1), new Point(rect.Right - br - 1, rect.Bottom - 1));
        dc.DrawLine(loPen, new Point(rect.Right - 1, rect.Top + tr + 1), new Point(rect.Right - 1, rect.Bottom - br - 1));
    }

    public static void DrawRecessedWell(DrawingContext dc, Rect rect, double chamfer, RhinePalette p)
    {
        var geom = ChamferedRect(rect, chamfer);
        var borderColor = p.IsHighContrast ? SystemColors.WindowTextColor : p.StructureBorder.ToMedia();
        var borderPen = new Pen(borderColor.ToFrozen(), 1.0);
        borderPen.Freeze();
        dc.DrawGeometry(p.WellBacking.ToBrush(), borderPen, geom);
        if (p.IsHighContrast || rect.Width < 12 || rect.Height < 12) return;

        var insetShadow = new Pen(p.BevelShadow.ToBrush(), 1.4);
        var bottomCatch = new Pen(p.BevelHighlight.ToBrush(), 0.9);
        insetShadow.Freeze();
        bottomCatch.Freeze();

        dc.DrawLine(insetShadow, new Point(rect.Left + chamfer, rect.Top + 1.2), new Point(rect.Right - chamfer, rect.Top + 1.2));
        dc.DrawLine(insetShadow, new Point(rect.Left + 1.2, rect.Top + chamfer), new Point(rect.Left + 1.2, rect.Bottom - chamfer));
        dc.DrawLine(bottomCatch, new Point(rect.Left + chamfer, rect.Bottom - 0.8), new Point(rect.Right - chamfer, rect.Bottom - 0.8));
    }

    public static void DrawRhineHexSeal(DrawingContext dc, Point center, double radius, double rotationDeg, RhinePalette p)
    {
        if (radius < 10) return;
        var outerPen = new Pen(p.SignalAmber.ToBrush(128), 1.1) { DashStyle = new DashStyle([14, 6, 4, 6], rotationDeg * 0.15) };
        var innerPen = new Pen(p.StructureBorderStrong.ToBrush(160), 1.0);
        outerPen.Freeze();
        innerPen.Freeze();
        dc.DrawEllipse(null, outerPen, center, radius, radius);

        var hex = new StreamGeometry();
        var innerR = radius * 0.64;
        var radOffset = rotationDeg * Math.PI / 180.0;
        using (var ctx = hex.Open())
        {
            for (var i = 0; i < 6; i++)
            {
                var a = radOffset + i * Math.PI / 3.0;
                var pt = new Point(center.X + innerR * Math.Cos(a), center.Y + innerR * Math.Sin(a));
                if (i == 0) ctx.BeginFigure(pt, false, true);
                else ctx.LineTo(pt, true, false);
            }
        }
        hex.Freeze();
        dc.DrawGeometry(null, innerPen, hex);
    }

    public static void DrawCornerBrackets(DrawingContext dc, Rect rect, Color color, double length, double thickness = 1.6)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        dc.DrawLine(pen, new Point(rect.Left, rect.Top + length), new Point(rect.Left, rect.Top));
        dc.DrawLine(pen, new Point(rect.Left, rect.Top), new Point(rect.Left + length, rect.Top));
        dc.DrawLine(pen, new Point(rect.Right - length, rect.Top), new Point(rect.Right, rect.Top));
        dc.DrawLine(pen, new Point(rect.Right, rect.Top), new Point(rect.Right, rect.Top + length));
        dc.DrawLine(pen, new Point(rect.Left, rect.Bottom - length), new Point(rect.Left, rect.Bottom));
        dc.DrawLine(pen, new Point(rect.Left, rect.Bottom), new Point(rect.Left + length, rect.Bottom));
        dc.DrawLine(pen, new Point(rect.Right - length, rect.Bottom), new Point(rect.Right, rect.Bottom));
        dc.DrawLine(pen, new Point(rect.Right, rect.Bottom - length), new Point(rect.Right, rect.Bottom));
    }

    public static DrawingImage CreateBrandMark(RhinePalette palette)
    {
        var group = new DrawingGroup();
        var frame = ChamferedRect(32, 32, 3, 7, 3, 7);
        group.Children.Add(new GeometryDrawing(
            palette.CanvasBackdropSolid.ToBrush(),
            new Pen(palette.StructureBorderStrong.ToBrush(), 1.2),
            frame));
        // Fibonacci subdivision in 13:8 proportions inside the chamfered plate.
        group.Children.Add(new GeometryDrawing(palette.InkPrimary.ToBrush(), null, new RectangleGeometry(new Rect(5, 8.5, 13, 14))));
        group.Children.Add(new GeometryDrawing(palette.SignalPhosphor.ToBrush(), null, new RectangleGeometry(new Rect(19, 8.5, 8, 8.2))));
        group.Children.Add(new GeometryDrawing(palette.SignalAmber.ToBrush(), null, new RectangleGeometry(new Rect(19, 17.7, 8, 4.8))));
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}
