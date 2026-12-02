using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

internal enum OperationWheelAction { None = -1, Swap, SwapMain, SendToDisplay, ToggleTiling, ToggleStrategy, Undo }

internal sealed class OperationWheelOverlay : LayeredOverlayForm
{
    private const int WheelSize = 312;
    private const int CenterRadius = 40;
    private const float InnerRadius = 48f;
    private const float OuterRadius = 136f;
    private const float TickRadius = 146f;
    private const double SectorAngle = 60;

    private readonly Font labelFont = RhineGdiPrimitives.CreatePrimaryFont(9f, FontStyle.Bold);
    private readonly Font subFont = RhineGdiPrimitives.CreateMonoFont(6.5f, FontStyle.Bold);
    private (string Label, bool Available)[] options = [];
    private PointD origin;
    private OperationWheelAction selected = OperationWheelAction.None;

    internal OperationWheelOverlay() : base(mouseTransparent: true)
    {
        Text = AccessibleName = "窗口操作轮盘";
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
        InvalidateLayer();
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
            if (next != OperationWheelAction.None)
                RhineAudioEngine.Play(RhineAudioCue.Tick);
            InvalidateLayer();
        }
        return selected;
    }

    private static double Squared(PointD value) => value.X * value.X + value.Y * value.Y;

    protected override void PaintOverlay(Graphics graphics, Size size)
    {
        RhineGdiPrimitives.ConfigureCrispText(graphics);
        var theme = Palette;
        graphics.ScaleTransform(size.Width / (float)WheelSize, size.Height / (float)WheelSize);
        var center = WheelSize / 2f;

        // Z1 machined astrolabe outer chassis + fiber aura ring
        var haloRect = Disk(center, TickRadius + 5f);
        using (var drop = new SolidBrush(theme.DropShadowColor))
            graphics.FillEllipse(drop, Disk(center + 2f, TickRadius + 6f));
        using (var haloFill = new SolidBrush(theme.IsHighContrast ? theme.CanvasBackdropSolid : theme.CanvasBackdrop.WithAlpha(224)))
            graphics.FillEllipse(haloFill, haloRect);
        using (var fiberRing = new Pen(theme.SignalFiber.WithAlpha(92), 2.5f))
            graphics.DrawEllipse(fiberRing, Disk(center, TickRadius + 1.5f));
        using (var haloRim = new Pen(theme.StructureBorderStrong, 1.15f))
            graphics.DrawEllipse(haloRim, haloRect);

        // Degree ticks on outer dial
        for (var deg = 0; deg < 360; deg += 15)
        {
            var rad = deg * Math.PI / 180.0;
            var major = deg % 60 == 30;
            var r0 = major ? OuterRadius + 3f : OuterRadius + 5.5f;
            var r1 = major ? TickRadius + 2f : TickRadius - 1f;
            using var tickPen = new Pen(major ? theme.SignalFiber.WithAlpha(185) : theme.GridHairline, major ? 1.5f : 1f);
            graphics.DrawLine(tickPen,
                center + (float)(Math.Cos(rad) * r0), center + (float)(Math.Sin(rad) * r0),
                center + (float)(Math.Cos(rad) * r1), center + (float)(Math.Sin(rad) * r1));
        }

        var innerDisk = Disk(center, InnerRadius);
        var outerDisk = Disk(center, OuterRadius);

        for (var index = 0; index < options.Length; index++)
        {
            var angle = index * 60f - 90f;
            var isSelected = (int)selected == index;
            var available = options[index].Available;
            var fillColor = isSelected ? (theme.IsHighContrast ? theme.SignalAmber : theme.SignalAmberSurface.WithAlpha(92))
                : available ? theme.SurfaceElevated : theme.SurfaceSubtle;
            var borderColor = isSelected ? theme.SignalAmberBright : theme.StructureBorder;
            var inkColor = isSelected ? (theme.IsHighContrast ? theme.OnSignalAmber : theme.InkPrimary)
                : available ? theme.InkPrimary : theme.InkMuted;

            using var slice = new GraphicsPath();
            slice.AddArc(outerDisk, angle - 27.2f, 54.4f);
            slice.AddArc(innerDisk, angle + 27.2f, -54.4f);
            slice.CloseFigure();

            using (var fill = new SolidBrush(fillColor)) graphics.FillPath(fill, slice);
            if (!available && !theme.IsHighContrast)
            {
                using var hatch = new HatchBrush(HatchStyle.BackwardDiagonal, theme.HatchInk, Color.Transparent);
                graphics.FillPath(hatch, slice);
            }
            using (var rim = new Pen(borderColor, isSelected ? 2.1f : 1f)) graphics.DrawPath(rim, slice);

            var rad = angle * Math.PI / 180.0;
            if (isSelected)
            {
                // Split radial optical beam across glyph channel + Z2 concentric arc highlight
                var p1 = new PointF(center + (float)(Math.Cos(rad) * (CenterRadius + 2f)), center + (float)(Math.Sin(rad) * (CenterRadius + 2f)));
                var p2 = new PointF(center + (float)(Math.Cos(rad) * 70f), center + (float)(Math.Sin(rad) * 70f));
                var p3 = new PointF(center + (float)(Math.Cos(rad) * 112f), center + (float)(Math.Sin(rad) * 112f));
                var p4 = new PointF(center + (float)(Math.Cos(rad) * (OuterRadius - 4f)), center + (float)(Math.Sin(rad) * (OuterRadius - 4f)));
                using (var glow = new Pen(theme.SignalFiber.WithAlpha(102), 5f)) { graphics.DrawLine(glow, p1, p2); graphics.DrawLine(glow, p3, p4); }
                using (var beam = new Pen(theme.SignalFiber, 1.6f)) { graphics.DrawLine(beam, p1, p2); graphics.DrawLine(beam, p3, p4); }
                using var outerArc = new Pen(theme.SignalAmberBright, 3.2f);
                graphics.DrawArc(outerArc, Disk(center, OuterRadius + 4f), angle - 26f, 52f);
            }

            var gx = center + (float)(Math.Cos(rad) * 92f);
            var gy = center + (float)(Math.Sin(rad) * 92f);
            DrawActionGlyph(graphics, (OperationWheelAction)index, new PointF(gx, gy), inkColor);
        }

        // YoRHa Octagonal Core Hub with Machined Rim
        var hubRect = Disk(center, CenterRadius);
        using var hubPath = RhineGdiPrimitives.Chamfer(hubRect, CenterRadius * 0.42f);
        var hubSelected = selected != OperationWheelAction.None;
        var hubBorder = hubSelected ? theme.SignalAmberBright : theme.SignalFiber;
        using (var hubFill = new SolidBrush(hubSelected ? theme.HeaderBarFill : theme.SurfaceElevated))
            graphics.FillPath(hubFill, hubPath);
        using (var hubPen = new Pen(hubBorder, hubSelected ? 2f : 1.3f))
            graphics.DrawPath(hubPen, hubPath);

        using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        var title = !hubSelected ? "取消" : options[(int)selected].Label;
        var hint = !hubSelected ? "ESC" : "LOCK // OK";
        using var ink = new SolidBrush(hubSelected ? theme.HeaderBarInk : theme.InkPrimary);
        using var subInk = new SolidBrush(!hubSelected ? theme.InkMuted : theme.SignalAmberBright);
        graphics.DrawString(title, labelFont, ink, new PointF(center, center - 7f), centered);
        graphics.DrawString(hint, subFont, subInk, new PointF(center, center + 11f), centered);
    }

    private static void DrawActionGlyph(Graphics g, OperationWheelAction action, PointF at, Color color)
    {
        using var pen = new Pen(color, 1.8f) { LineJoin = LineJoin.Miter };
        using var brush = new SolidBrush(color);
        var state = g.Save();
        g.TranslateTransform(at.X, at.Y);
        switch (action)
        {
            case OperationWheelAction.Swap:
                g.DrawRectangle(pen, -10, -8, 9, 9);
                g.DrawRectangle(pen, 1, -1, 9, 9);
                g.DrawLine(pen, 2, -6, 9, -6);
                g.DrawLine(pen, 6, -9, 9, -6);
                g.DrawLine(pen, -9, 6, -2, 6);
                g.DrawLine(pen, -6, 3, -9, 6);
                break;
            case OperationWheelAction.SwapMain:
                g.FillRectangle(brush, -11, -9, 10, 18);
                g.DrawRectangle(pen, 2, -9, 9, 8);
                g.DrawRectangle(pen, 2, 1, 9, 8);
                break;
            case OperationWheelAction.SendToDisplay:
                g.DrawRectangle(pen, -11, -7, 10, 12);
                g.DrawRectangle(pen, 2, -7, 10, 12);
                g.DrawLine(pen, -3, -1, 7, -1);
                g.DrawLine(pen, 4, -4, 7, -1);
                g.DrawLine(pen, 4, 2, 7, -1);
                break;
            case OperationWheelAction.ToggleTiling:
                g.DrawRectangle(pen, -10, -9, 11, 18);
                g.DrawRectangle(pen, 3, -9, 7, 10);
                g.DrawRectangle(pen, 3, 3, 7, 6);
                break;
            case OperationWheelAction.ToggleStrategy:
                g.DrawRectangle(pen, -10, -9, 20, 4);
                g.DrawRectangle(pen, -10, -2, 10, 11);
                g.DrawRectangle(pen, 2, -2, 8, 11);
                break;
            case OperationWheelAction.Undo:
                g.DrawArc(pen, -8, -6, 16, 14, 210, 220);
                g.DrawLine(pen, -8, -3, -3, -8);
                g.DrawLine(pen, -8, -3, -2, -1);
                break;
        }
        g.Restore(state);
    }

    private static RectangleF Disk(float center, float radius) => new(center - radius, center - radius, radius * 2, radius * 2);

    protected override void Dispose(bool disposing)
    {
        if (disposing) { labelFont.Dispose(); subFont.Dispose(); }
        base.Dispose(disposing);
    }
}
