using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

internal sealed class NavigationHud : LayeredOverlayForm
{
    private string caption = "";
    private Font? uiFont;
    private Font? codeFont;

    internal NavigationHud() : base(mouseTransparent: true)
    {
        Text = ProductBrand.Name + " · 视窗位置";
        AccessibleRole = AccessibleRole.StatusBar;
        Size = new(248, 40);
    }

    internal void Present(NavigationInputOptions? options = null, NavigationKeyBindings? bindings = null,
        string? caption = null, Rectangle? workArea = null, uint? effectiveDpi = null)
    {
        var area = workArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
        var next = string.IsNullOrWhiteSpace(caption) ? "移动视窗" : caption;
        uiFont ??= RhineGdiPrimitives.CreatePrimaryFont(9.5f, FontStyle.Bold);
        codeFont ??= RhineGdiPrimitives.CreateMonoFont(7.5f, FontStyle.Bold);
        var s = effectiveDpi is > 0 ? effectiveDpi.Value / 96f : DeviceDpi / 96f;
        int Pixels(int value) => Math.Max(1, (int)Math.Round(value * s));
        var measured = (int)Math.Ceiling(TextRenderer.MeasureText(next, uiFont).Width * 1.12);
        var width = Math.Clamp(measured + Pixels(252), Pixels(260), Pixels(680));
        width = Math.Min(width, Math.Max(1, area.Width - Pixels(16)));
        var proposed = new Rectangle(area.Left + (area.Width - width) / 2, area.Top + Pixels(12), width, Pixels(44));
        var resized = Bounds != proposed;
        if (resized) Bounds = proposed;
        if (this.caption != next)
        {
            this.caption = next;
            AccessibleName = next;
            InvalidateLayer();
        }
        else if (resized && Visible)
        {
            InvalidateLayer();
        }
        if (!Visible) Show();
    }

    protected override void PaintOverlay(Graphics graphics, Size size)
    {
        RhineGdiPrimitives.ConfigureCrispText(graphics);
        var theme = Palette;
        var s = DeviceDpi / 96f;
        var fiber = theme.SignalFiber;
        var wingW = size.Width > 220f * s ? 26f * s : 8f * s;
        var body = new RectangleF(wingW, 2f * s, Math.Max(16f, size.Width - wingW * 2f), size.Height - 4f * s);

        // Extending cyan optical fiber wings + caliper emitters
        if (wingW > 14f * s && !theme.IsHighContrast)
        {
            var midY = body.Top + body.Height / 2f;
            RhineGdiPrimitives.DrawFiberTrace(graphics, new PointF(3f * s, midY), new PointF(body.Left + 1f, midY), fiber.WithAlpha(220), 1.5f * s, drawNodes: true);
            RhineGdiPrimitives.DrawFiberTrace(graphics, new PointF(size.Width - 3f * s, midY), new PointF(body.Right - 1f, midY), fiber.WithAlpha(220), 1.5f * s, drawNodes: true);
        }

        // Machined Z2 instrument body + corner lock calipers
        RhineGdiPrimitives.DrawMachinedPlate(graphics, body, theme, 6.5f * s, fiber, elevated: true);
        RhineGdiPrimitives.DrawCornerBrackets(graphics, body, theme.SignalAmberBright, Math.Min(8f * s, body.Height * 0.35f), Math.Max(1.3f, 1.5f * s));

        var markSize = Math.Max(14f, 18f * s);
        var markBounds = new RectangleF(body.Left + 12f * s, (size.Height - markSize) / 2f, markSize, markSize);
        RhineGdiPrimitives.DrawFibonacciMark(graphics, markBounds, theme);

        using var divider = new Pen(theme.StructureBorderStrong, Math.Max(1f, s));
        var sepX = markBounds.Right + 8f * s;
        graphics.DrawLine(divider, sepX, body.Top + body.Height * 0.22f, sepX, body.Bottom - body.Height * 0.22f);

        var showChip = body.Width > 210f * s;
        var chipW = showChip ? 74f * s : 0f;
        if (showChip)
        {
            var chipRect = new RectangleF(body.Right - chipW - 10f * s, body.Top + (body.Height - 19f * s) / 2f, chipW, 19f * s);
            RhineGdiPrimitives.DrawChamferedSurface(graphics, chipRect, theme.HeaderBarFill, fiber.WithAlpha(180), 3.5f * s, 1f * s);
            RhineGdiPrimitives.DrawCrispText(graphics, "NAV // HUD", codeFont ?? Font, chipRect, theme.HeaderBarInk, StringAlignment.Center, ellipsis: false);
        }

        var textLeft = sepX + 9f * s;
        var rightEdge = showChip ? body.Right - chipW - 16f * s : body.Right - 10f * s;
        var textBounds = new RectangleF(textLeft, body.Top, Math.Max(4f, rightEdge - textLeft), body.Height);
        RhineGdiPrimitives.DrawCrispText(graphics, caption, uiFont ?? Font, textBounds, theme.InkPrimary, StringAlignment.Near);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { uiFont?.Dispose(); codeFont?.Dispose(); }
        base.Dispose(disposing);
    }
}
