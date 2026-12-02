using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.App;

internal enum OperationWheelAction { None = -1, Swap, SwapMain, SendToDisplay, ToggleTiling, ToggleStrategy, Undo }

internal sealed class OperationWheelOverlay : NavigationOverlay
{
    private const int WheelSize = 286;
    private const int CenterRadius = 33;
    private const double SectorAngle = 60;
    private readonly Font glyphFont = new("Segoe MDL2 Assets", 24f, FontStyle.Regular, GraphicsUnit.Pixel);
    private static readonly string[] symbols = ["\uE8AB", "\uE8A9", "\uE7F8", "\uECA5", "\uE8FD", "\uE7A7"];
    private readonly Font centerFont = new("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
    private (string Label, bool Available)[] options = [];
    private PointD origin;
    private OperationWheelAction selected = OperationWheelAction.None;

    internal OperationWheelOverlay() : base(mouseTransparent: true)
    {
        Text = AccessibleName = "窗口操作轮盘";
        DoubleBuffered = true;
    }

    internal void Present(PointD point, DisplayMonitor display, (string Label, bool Available)[] choices)
    {
        origin = point;
        options = choices;
        selected = OperationWheelAction.None;
        var area = display.WorkArea;
        var size = Math.Min((int)Math.Round(WheelSize * (display.EffectiveDpi ?? 96) / 96d),
            Math.Min(area.Width, area.Height));
        var left = Math.Clamp((int)Math.Round(point.X) - size / 2, area.Left, area.Right - size);
        var top = Math.Clamp((int)Math.Round(point.Y) - size / 2, area.Top, area.Bottom - size);
        Bounds = new(left, top, size, size);
        Invalidate();
        if (!Visible) Show();
    }

    internal OperationWheelAction Track(PointD point)
    {
        var radius = CenterRadius * ClientSize.Width / (double)WheelSize;
        var center = new PointD(Left + ClientSize.Width / 2d, Top + ClientSize.Height / 2d);
        var delta = point - center;
        var fromOrigin = point - origin;
        var next = OperationWheelAction.None;
        if (Squared(delta) >= radius * radius && Squared(fromOrigin) >= radius * radius)
        {
            var degrees = Math.Atan2(delta.Y, delta.X) * 180 / Math.PI;
            var slot = (int)Math.Floor(((degrees + 480) % 360) / SectorAngle);
            if (slot < options.Length && options[slot].Available) next = (OperationWheelAction)slot;
        }
        if (selected != next)
        {
            selected = next;
            Invalidate();
        }
        return selected;
    }

    private static double Squared(PointD value) => value.X * value.X + value.Y * value.Y;

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        using var path = new GraphicsPath();
        path.AddEllipse(0, 0, ClientSize.Width, ClientSize.Height);
        var previous = Region;
        Region = new(path);
        previous?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var theme = Palette;
        g.Clear(theme.Surface);
        g.ScaleTransform(ClientSize.Width / (float)WheelSize, ClientSize.Height / (float)WheelSize);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var edge = new Pen(theme.Outline, 1);
        var highContrast = SystemInformation.HighContrast;
        var center = WheelSize / 2f;
        var inner = Disk(center, CenterRadius + 4);
        var outer = Disk(center, center - 6);
        using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        for (var index = 0; index < options.Length; index++)
        {
            var angle = index * 60f - 90;
            var isSelected = (int)selected == index;
            var available = options[index].Available;
            var fillColor = isSelected ? theme.Container : theme.Panel;
            using var fill = new SolidBrush(fillColor);
            using var ink = new SolidBrush(isSelected ? theme.OnContainer
                : available ? theme.Text : highContrast ? SystemColors.GrayText : theme.Muted);
            using var slice = new GraphicsPath();
            slice.AddArc(outer, angle - 28.5f, 57);
            slice.AddArc(inner, angle + 28.5f, -57);
            slice.CloseFigure();
            g.FillPath(fill, slice);
            if (isSelected)
            {
                using var focus = new Pen(theme.Primary, 2);
                g.DrawPath(focus, slice);
            }
            else g.DrawPath(edge, slice);
            var radians = angle * Math.PI / 180;
            var x = center + (float)(Math.Cos(radians) * 90);
            var y = center + (float)(Math.Sin(radians) * 90);
            g.DrawString(symbols[index], glyphFont, ink, new PointF(x, y), centered);
        }

        using var centerFill = new SolidBrush(theme.Panel);
        using var centerInk = new SolidBrush(theme.Text);
        var button = Disk(center, CenterRadius);
        g.FillEllipse(centerFill, button);
        g.DrawEllipse(edge, button);
        g.DrawString(selected == OperationWheelAction.None ? "取消" : options[(int)selected].Label, centerFont, centerInk, new PointF(center, center - 5), centered);
        g.DrawString(selected == OperationWheelAction.None ? "Esc" : "释放执行", centerFont, centerInk, new PointF(center, center + 9), centered);
    }

    private static RectangleF Disk(float center, float radius) => new(center - radius, center - radius, radius * 2, radius * 2);

    protected override void Dispose(bool disposing)
    {
        if (disposing) { glyphFont.Dispose(); centerFont.Dispose(); }
        base.Dispose(disposing);
    }
}
