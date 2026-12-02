using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core;

namespace BorderlessFlatWindow.App;

internal sealed class NavigationHud : NavigationOverlay
{
    private string caption = "";
    private Font? uiFont;
    internal NavigationHud() : base(mouseTransparent: true)
    {
        Text = ProductBrand.Name + " · 视窗位置";
        AccessibleRole = AccessibleRole.StatusBar;
        DoubleBuffered = true;
        Size = new(240, 38);
    }
    internal void Present(NavigationInputOptions? options = null, NavigationKeyBindings? bindings = null,
        string? caption = null, Rectangle? workArea = null, uint? effectiveDpi = null)
    {
        var area = workArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
        var next = string.IsNullOrWhiteSpace(caption) ? "移动视窗" : caption;
        uiFont ??= new Font("Segoe UI", 10, FontStyle.Bold);
        var font = uiFont;
        var s = effectiveDpi is > 0 ? effectiveDpi.Value / 96f : DeviceDpi / 96f;
        int Pixels(int value) => Math.Max(1, (int)Math.Round(value * s));
        var width = Math.Clamp(TextRenderer.MeasureText(next, font).Width + Pixels(58), Pixels(116), Pixels(440));
        width = Math.Min(width, Math.Max(1, area.Width - Pixels(16)));
        var proposed = new Rectangle(area.Left + (area.Width - width) / 2, area.Top + Pixels(10), width, Pixels(38));
        if (Bounds != proposed) Bounds = proposed;
        if (this.caption != next)
        {
            this.caption = next;
            AccessibleName = next;
            Invalidate();
        }
        if (!Visible) Show();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var theme = Palette;
        var fg = theme.Text;
        g.Clear(theme.Panel);
        var s = DeviceDpi / 96f;
        var band = new Rectangle((int)(14 * s), (Height - (int)(13 * s)) / 2, (int)(18 * s), (int)(13 * s));
        using var pen = new Pen(theme.Primary, Math.Max(1, s));
        g.DrawRectangle(pen, band);
        var division = band.Left + (int)(band.Width * .618);
        g.DrawLine(pen, division, band.Top, division, band.Bottom);
        g.DrawLine(pen, division, band.Top + band.Height / 2, band.Right, band.Top + band.Height / 2);
        using var divider = new Pen(theme.Outline, Math.Max(1, s));
        var separator = band.Right + (int)(6 * s);
        g.DrawLine(divider, separator, Height / 4, separator, 3 * Height / 4);
        var x = separator + (int)(6 * s);
        TextRenderer.DrawText(g, caption, uiFont ?? Font,
            new Rectangle(x, 0, Math.Max(0, Width - x - (int)(10 * s)), Height), fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        base.OnPaint(e);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) uiFont?.Dispose();
        base.Dispose(disposing);
    }
}
