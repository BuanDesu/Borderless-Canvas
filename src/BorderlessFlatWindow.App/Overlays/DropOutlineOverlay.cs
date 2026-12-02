using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

/// <summary>Translucent Rhine Lab target reticle frame used during explicit window throw, drag, and swap selection.</summary>
internal sealed class DropOutlineOverlay : LayeredOverlayForm
{
    private string badgeText = "TARGET // ZONE";
    private bool usePhosphor;
    private Font? badgeFont;

    internal DropOutlineOverlay() : base(mouseTransparent: true)
    {
        Text = AccessibleName = "目标投放选区";
    }

    internal void Present(PixelRect target, string badge = "TARGET // ZONE", bool phosphor = false)
    {
        badgeText = badge;
        usePhosphor = phosphor;
        var rectangle = new Rectangle(target.Left, target.Top, Math.Max(4, target.Width), Math.Max(4, target.Height));
        var resized = Bounds != rectangle;
        if (resized) Bounds = rectangle;
        InvalidateLayer();
        if (!Visible) Show();
    }

    protected override void PaintOverlay(Graphics graphics, Size size)
    {
        if (size.Width < 8 || size.Height < 8) return;
        RhineGdiPrimitives.ConfigureCrispText(graphics);
        var theme = Palette;
        var accent = usePhosphor ? theme.SignalPhosphorBright : theme.SignalAmberBright;
        var fiber = theme.SignalFiber;
        var fill = theme.IsHighContrast ? Color.FromArgb(42, accent) : Color.FromArgb(24, accent);
        var rect = new RectangleF(2.5f, 2.5f, size.Width - 5f, size.Height - 5f);
        using var shape = RhineGdiPrimitives.Chamfer(rect, 9f);
        using (var wash = new SolidBrush(fill)) graphics.FillPath(wash, shape);

        // Glowing optical fiber outer aura + crisp dashed perimeter
        if (!theme.IsHighContrast)
        {
            using var fiberAura = new Pen(fiber.WithAlpha(78), 4.2f);
            graphics.DrawPath(fiberAura, shape);
        }
        using (var dashed = new Pen(fiber.WithAlpha(195), 1.3f) { DashStyle = DashStyle.Dash })
            graphics.DrawPath(dashed, shape);

        // Inner nested window sill hairline ("窗" nested depth cue)
        var inner = RectangleF.Inflate(rect, -5f, -5f);
        if (inner.Width > 18f && inner.Height > 18f && !theme.IsHighContrast)
        {
            using var innerShape = RhineGdiPrimitives.Chamfer(inner, 6f);
            using var innerPen = new Pen(accent.WithAlpha(92), 0.9f);
            graphics.DrawPath(innerPen, innerShape);
        }

        // High-visibility converging corner lock brackets
        var bracketLen = Math.Min(22f, Math.Min(rect.Width, rect.Height) * 0.28f);
        RhineGdiPrimitives.DrawCornerBrackets(graphics, rect, accent, bracketLen, 2.6f);

        // Center optical aim cross
        if (size.Width >= 96 && size.Height >= 72)
        {
            var cx = rect.Left + rect.Width / 2f;
            var cy = rect.Top + rect.Height / 2f;
            using var aim = new Pen(fiber.WithAlpha(155), 1.1f);
            graphics.DrawLine(aim, cx - 8f, cy, cx + 8f, cy);
            graphics.DrawLine(aim, cx, cy - 8f, cx, cy + 8f);
        }

        if (size.Width >= 140 && size.Height >= 46)
        {
            badgeFont ??= RhineGdiPrimitives.CreateMonoFont(8.5f, FontStyle.Bold);
            var labelSize = graphics.MeasureString(badgeText, badgeFont);
            var tagRect = new RectangleF(12f, 11f, Math.Min(size.Width - 26f, labelSize.Width + 24f), Math.Max(22f, labelSize.Height + 7f));

            // Glowing orthogonal fiber trace linking badge to top-right perimeter caliper
            if (size.Width > tagRect.Right + 32f)
            {
                RhineGdiPrimitives.DrawFiberTrace(
                    graphics,
                    new PointF(tagRect.Right + 2f, tagRect.Top + tagRect.Height / 2f),
                    new PointF(rect.Right - 4f, tagRect.Top + 3f),
                    fiber.WithAlpha(210),
                    1.3f,
                    drawNodes: true);
            }

            RhineGdiPrimitives.DrawChamferedSurface(graphics, tagRect, theme.HeaderBarFill, accent, 4f, 1.3f, accent);
            var dot = new RectangleF(tagRect.Left + 7f, tagRect.Top + (tagRect.Height - 5f) / 2f, 5f, 5f);
            using (var dotBrush = new SolidBrush(accent)) graphics.FillRectangle(dotBrush, dot);
            var textRect = new RectangleF(dot.Right + 5f, tagRect.Top, Math.Max(8f, tagRect.Right - dot.Right - 7f), tagRect.Height);
            RhineGdiPrimitives.DrawCrispText(graphics, badgeText, badgeFont, textRect, theme.HeaderBarInk, StringAlignment.Near);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) badgeFont?.Dispose();
        base.Dispose(disposing);
    }
}
