using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

internal sealed class CrosshairOverlay : LayeredOverlayForm
{
    internal CrosshairOverlay() : base(mouseTransparent: true)
    {
        Size = new(36, 36);
        Text = "BFW 准星";
    }

    internal void Present(PointD center)
    {
        Location = new((int)center.X - Width / 2, (int)center.Y - Height / 2);
        if (!Visible) Show();
    }

    protected override void PaintOverlay(Graphics graphics, Size size)
    {
        var theme = Palette;
        var cx = size.Width / 2f;
        var cy = size.Height / 2f;
        var gap = 4.5f;
        var arm = 12f;

        using var halo = new Pen(theme.CanvasBackdropSolid.WithAlpha(220), 3.2f);
        using var hairline = new Pen(theme.InkPrimary, 1.4f);
        using var accent = new Pen(theme.SignalAmberBright, 1.6f);

        foreach (var pen in new[] { halo, hairline })
        {
            graphics.DrawLine(pen, cx - arm, cy, cx - gap, cy);
            graphics.DrawLine(pen, cx + gap, cy, cx + arm, cy);
            graphics.DrawLine(pen, cx, cy - arm, cx, cy - gap);
            graphics.DrawLine(pen, cx, cy + gap, cx, cy + arm);
        }

        // Optical corner calibration brackets
        var box = new RectangleF(cx - 9f, cy - 9f, 18f, 18f);
        RhineGdiPrimitives.DrawCornerBrackets(graphics, box, theme.SignalAmberBright, 4f, 1.4f);

        using var centerDot = new SolidBrush(theme.SignalPhosphorBright);
        graphics.FillRectangle(centerDot, cx - 1f, cy - 1f, 2f, 2f);
    }
}
