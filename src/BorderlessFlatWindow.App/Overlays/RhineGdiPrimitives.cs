using System.Drawing.Drawing2D;
using System.Drawing.Text;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

/// <summary>Shared GDI+ vector geometry and typography helpers matching the Rhine Lab WPF design system.</summary>
internal static class RhineGdiPrimitives
{
    private static readonly Lazy<FontFamily> monoFamily = new(RhineTheme.ResolveMonoGdiFamily);

    internal static Font CreatePrimaryFont(float points, FontStyle style = FontStyle.Regular)
        => new(RhineTheme.PrimaryFontName, points, style, GraphicsUnit.Point);

    internal static Font CreateDisplayFont(float points, FontStyle style = FontStyle.Bold)
    {
        try { return new(RhineTheme.DisplayFontName, points, style, GraphicsUnit.Point); }
        catch (ArgumentException) { return CreatePrimaryFont(points, style); }
    }

    internal static Font CreateMonoFont(float points, FontStyle style = FontStyle.Regular, GraphicsUnit unit = GraphicsUnit.Point)
        => new(monoFamily.Value, points, style, unit);

    internal static GraphicsPath Chamfer(RectangleF rect, float chamfer)
        => Chamfer(rect, chamfer, chamfer, chamfer, chamfer);

    internal static GraphicsPath Chamfer(RectangleF rect, float topLeft, float topRight, float bottomRight, float bottomLeft)
    {
        var path = new GraphicsPath();
        if (rect.Width <= 0 || rect.Height <= 0) return path;
        var limit = Math.Min(rect.Width, rect.Height) * 0.48f;
        var tl = Math.Clamp(topLeft, 0, limit);
        var tr = Math.Clamp(topRight, 0, limit);
        var br = Math.Clamp(bottomRight, 0, limit);
        var bl = Math.Clamp(bottomLeft, 0, limit);

        path.AddPolygon([
            new PointF(rect.Left + tl, rect.Top),
            new PointF(rect.Right - tr, rect.Top),
            new PointF(rect.Right, rect.Top + tr),
            new PointF(rect.Right, rect.Bottom - br),
            new PointF(rect.Right - br, rect.Bottom),
            new PointF(rect.Left + bl, rect.Bottom),
            new PointF(rect.Left, rect.Bottom - bl),
            new PointF(rect.Left, rect.Top + tl)
        ]);
        path.CloseFigure();
        return path;
    }

    internal static void DrawChamferedSurface(Graphics g, RectangleF rect, Color fill, Color border, float chamfer,
        float borderWidth = 1f, Color? leftStripe = null)
    {
        if (rect.Width < 2 || rect.Height < 2) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = Chamfer(rect, chamfer);
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, shape);
        if (leftStripe is { } stripe && rect.Height > chamfer * 2 + 4)
        {
            using var accent = new SolidBrush(stripe);
            g.FillRectangle(accent, rect.Left + 1.5f, rect.Top + chamfer + 1.5f, Math.Max(2f, borderWidth * 2f), rect.Height - chamfer * 2 - 3f);
        }
        using var pen = new Pen(border, borderWidth);
        g.DrawPath(pen, shape);
    }

    internal static void DrawCornerBrackets(Graphics g, RectangleF rect, Color color, float length, float thickness = 1.5f)
    {
        using var pen = new Pen(color, thickness);
        // Top-left
        g.DrawLine(pen, rect.Left, rect.Top + length, rect.Left, rect.Top);
        g.DrawLine(pen, rect.Left, rect.Top, rect.Left + length, rect.Top);
        // Top-right
        g.DrawLine(pen, rect.Right - length, rect.Top, rect.Right, rect.Top);
        g.DrawLine(pen, rect.Right, rect.Top, rect.Right, rect.Top + length);
        // Bottom-left
        g.DrawLine(pen, rect.Left, rect.Bottom - length, rect.Left, rect.Bottom);
        g.DrawLine(pen, rect.Left, rect.Bottom, rect.Left + length, rect.Bottom);
        // Bottom-right
        g.DrawLine(pen, rect.Right - length, rect.Bottom, rect.Right, rect.Bottom);
        g.DrawLine(pen, rect.Right, rect.Bottom - length, rect.Right, rect.Bottom);
    }

    internal static void DrawFibonacciMark(Graphics g, RectangleF bounds, RhinePalette palette)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var frame = Chamfer(bounds, Math.Min(bounds.Width, bounds.Height) * 0.22f);
        using (var bg = new SolidBrush(palette.SurfaceElevated)) g.FillPath(bg, frame);
        using (var rim = new Pen(palette.StructureBorderStrong, 1f)) g.DrawPath(rim, frame);

        var pad = Math.Max(2f, Math.Min(bounds.Width, bounds.Height) * 0.22f);
        var inner = RectangleF.Inflate(bounds, -pad, -pad);
        if (inner.Width < 4 || inner.Height < 4) return;
        var gap = Math.Max(1f, inner.Width * 0.08f);
        var splitX = inner.Left + inner.Width * 0.618f;
        var splitY = inner.Top + inner.Height * 0.618f;
        using var primary = new SolidBrush(palette.InkPrimary);
        using var phosphor = new SolidBrush(palette.SignalPhosphor);
        using var amber = new SolidBrush(palette.SignalAmberBright);
        g.FillRectangle(primary, inner.Left, inner.Top, splitX - inner.Left - gap * 0.5f, inner.Height);
        g.FillRectangle(phosphor, splitX + gap * 0.5f, inner.Top, inner.Right - splitX - gap * 0.5f, splitY - inner.Top - gap * 0.5f);
        g.FillRectangle(amber, splitX + gap * 0.5f, splitY + gap * 0.5f, inner.Right - splitX - gap * 0.5f, inner.Bottom - splitY - gap * 0.5f);
    }

    internal static void ConfigureCrispText(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    internal static void DrawCrispText(Graphics g, string text, Font font, RectangleF bounds, Color color,
        StringAlignment alignment = StringAlignment.Near, bool ellipsis = true)
    {
        ConfigureCrispText(g);
        using var format = new StringFormat
        {
            Alignment = alignment,
            LineAlignment = StringAlignment.Center,
            Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None,
            FormatFlags = StringFormatFlags.NoWrap
        };
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, bounds, format);
    }

    internal static void DrawMachinedPlate(Graphics g, RectangleF rect, RhinePalette theme, float chamfer, Color accent, bool elevated = true)
    {
        if (rect.Width < 4 || rect.Height < 4) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = Chamfer(rect, chamfer);
        var topColor = elevated
            ? Color.FromArgb(theme.SurfaceElevated.A, Math.Min(255, theme.SurfaceElevated.R + 6), Math.Min(255, theme.SurfaceElevated.G + 6), Math.Min(255, theme.SurfaceElevated.B + 5))
            : theme.SurfaceGlass;
        var botColor = theme.SurfaceGlass;
        using (var grad = new LinearGradientBrush(rect, topColor, botColor, LinearGradientMode.Vertical))
            g.FillPath(grad, shape);

        // Top bevel glint & lower shadow edge
        using (var hi = new Pen(theme.BevelHighlight, 1.1f))
            g.DrawLine(hi, rect.Left + chamfer, rect.Top + 1f, rect.Right - chamfer, rect.Top + 1f);
        using (var sh = new Pen(theme.BevelShadow, 1.2f))
            g.DrawLine(sh, rect.Left + chamfer, rect.Bottom - 1f, rect.Right - chamfer, rect.Bottom - 1f);

        if (rect.Height > chamfer * 2 + 4)
        {
            using var bar = new SolidBrush(accent);
            g.FillRectangle(bar, rect.Left + 2f, rect.Top + chamfer + 1f, 3f, rect.Height - chamfer * 2 - 2f);
        }
        using var rim = new Pen(theme.StructureBorderStrong, 1.15f);
        g.DrawPath(rim, shape);
    }

    internal static void DrawFiberTrace(Graphics g, PointF start, PointF end, Color fiberColor, float coreWidth = 1.5f, bool drawNodes = true)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var midX = (float)Math.Round((start.X + end.X) * 0.5f);
        var pts = new[] { start, new PointF(midX, start.Y), new PointF(midX, end.Y), end };
        using (var glow = new Pen(fiberColor.WithAlpha((byte)Math.Clamp(fiberColor.A * 0.34, 18, 120)), coreWidth * 2.8f) { LineJoin = LineJoin.Miter })
            g.DrawLines(glow, pts);
        using (var core = new Pen(fiberColor, coreWidth) { LineJoin = LineJoin.Miter })
            g.DrawLines(core, pts);

        if (drawNodes)
        {
            var r = Math.Max(2.2f, coreWidth * 1.6f);
            using var nodeFill = new SolidBrush(Color.FromArgb(fiberColor.A, 245, 162, 72));
            using var nodeRim = new Pen(fiberColor, 1f);
            g.FillEllipse(nodeFill, start.X - r, start.Y - r, r * 2, r * 2);
            g.DrawEllipse(nodeRim, start.X - r, start.Y - r, r * 2, r * 2);
            g.FillEllipse(nodeFill, end.X - r * 0.8f, end.Y - r * 0.8f, r * 1.6f, r * 1.6f);
        }
    }
}
