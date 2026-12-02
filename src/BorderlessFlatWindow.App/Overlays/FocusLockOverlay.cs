using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

/// <summary>
/// Transient (~280ms) non-activating, click-through Rhine focus-lock reticle with incoming optical fiber lead.
/// Renders bounded animation frames only during active lock bursts and stops completely when idle.
/// </summary>
internal sealed class FocusLockOverlay : LayeredOverlayForm
{
    private const double DurationMilliseconds = 280.0;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    private Font? tagFont;
    private long startedAt;
    private Rectangle innerTarget;
    private float progress;
    private float dpiScale = 1f;
    private bool usePhosphor;
    private string labelText = "LOCK // FOCUS";

    internal FocusLockOverlay() : base(mouseTransparent: true)
    {
        Text = AccessibleName = "窗口焦点锁定指示器";
        timer.Tick += (_, _) => Advance();
    }

    internal void FlashLock(PixelRect targetBounds, PixelRect workArea, uint effectiveDpi = 96, bool phosphor = false, string label = "LOCK // FOCUS")
    {
        if (IsDisposed || Disposing || targetBounds.Width <= 4 || targetBounds.Height <= 4 || workArea.Width <= 16 || workArea.Height <= 16)
            return;

        dpiScale = effectiveDpi > 0 ? effectiveDpi / 96f : DeviceDpi / 96f;
        var pad = Math.Max(14, (int)Math.Round(24 * dpiScale));

        var outerLeft = Math.Max(workArea.Left, targetBounds.Left - pad);
        var outerTop = Math.Max(workArea.Top, targetBounds.Top - pad);
        var outerRight = Math.Min(workArea.Right, targetBounds.Right + pad);
        var outerBottom = Math.Min(workArea.Bottom, targetBounds.Bottom + pad);
        if (outerRight - outerLeft < 32 || outerBottom - outerTop < 32) return;

        var clampedTargetLeft = Math.Clamp(targetBounds.Left - outerLeft, 4, outerRight - outerLeft - 12);
        var clampedTargetTop = Math.Clamp(targetBounds.Top - outerTop, 4, outerBottom - outerTop - 12);
        var clampedTargetRight = Math.Clamp(targetBounds.Right - outerLeft, clampedTargetLeft + 8, outerRight - outerLeft - 4);
        var clampedTargetBottom = Math.Clamp(targetBounds.Bottom - outerTop, clampedTargetTop + 8, outerBottom - outerTop - 4);

        innerTarget = Rectangle.FromLTRB(clampedTargetLeft, clampedTargetTop, clampedTargetRight, clampedTargetBottom);
        usePhosphor = phosphor;
        labelText = string.IsNullOrWhiteSpace(label) ? "LOCK // FOCUS" : label;
        progress = 0f;
        startedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        Bounds = new Rectangle(outerLeft, outerTop, outerRight - outerLeft, outerBottom - outerTop);
        InvalidateLayer();
        if (!Visible) Show();
        if (!timer.Enabled) timer.Start();
    }

    internal new void Hide()
    {
        timer.Stop();
        base.Hide();
    }

    private void Advance()
    {
        if (IsDisposed || Disposing || !Visible) { timer.Stop(); return; }
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        var next = (float)Math.Clamp(elapsed / DurationMilliseconds, 0.0, 1.0);
        if (next >= 1f)
        {
            Hide();
            return;
        }
        progress = next;
        InvalidateLayer();
    }

    internal Bitmap RenderPreviewBitmap(Size size, bool phosphor = false, string label = "LOCK // FOCUS", float previewProgress = 0.28f)
    {
        var bmp = new Bitmap(Math.Max(32, size.Width), Math.Max(32, size.Height), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        var pad = Math.Max(14, Math.Min(size.Width, size.Height) / 6);
        var box = new RectangleF(pad, pad, Math.Max(16, size.Width - pad * 2), Math.Max(16, size.Height - pad * 2));
        PaintLock(g, size, box, Palette, phosphor, label, Math.Clamp(previewProgress, 0f, 0.99f), 1f);
        return bmp;
    }

    protected override void PaintOverlay(Graphics graphics, Size size)
    {
        if (size.Width < 12 || size.Height < 12) return;
        var box = new RectangleF(innerTarget.Left, innerTarget.Top, Math.Max(8, innerTarget.Width), Math.Max(8, innerTarget.Height));
        PaintLock(graphics, size, box, Palette, usePhosphor, labelText, progress, dpiScale);
    }

    private void PaintLock(Graphics g, Size surface, RectangleF targetBox, RhinePalette theme, bool phosphor, string label, float t, float scale)
    {
        RhineGdiPrimitives.ConfigureCrispText(g);

        var ease = 1f - (float)Math.Pow(1f - t, 3.0);
        var fade = t < 0.62f ? 1f : Math.Clamp((1f - t) / 0.38f, 0f, 1f);
        if (fade <= 0.01f) return;

        var accent = phosphor ? theme.SignalPhosphorBright : theme.SignalAmberBright;
        var fiber = theme.SignalFiber;
        var convergeOffset = (1f - ease) * 14f * scale;
        var lockRect = RectangleF.Inflate(targetBox, convergeOffset, convergeOffset);
        lockRect.Intersect(new RectangleF(2f, 2f, surface.Width - 4f, surface.Height - 4f));
        if (lockRect.Width < 8f || lockRect.Height < 8f) return;

        // 1. Incoming optical fiber lead trace to top-left lock shoulder
        var fiberStart = new PointF(Math.Max(2f, lockRect.Left - 18f * scale), Math.Min(surface.Height - 6f, lockRect.Top + Math.Min(28f * scale, lockRect.Height * 0.35f)));
        var fiberEnd = new PointF(lockRect.Left, lockRect.Top + 6f * scale);
        RhineGdiPrimitives.DrawFiberTrace(g, fiberStart, fiberEnd, fiber.WithAlpha((byte)Math.Round(225 * fade)), 1.6f * scale, drawNodes: true);

        // 2. Outer translucent cyan optical glow perimeter + pulsing fill
        using (var shape = RhineGdiPrimitives.Chamfer(lockRect, Math.Min(8f * scale, Math.Min(lockRect.Width, lockRect.Height) * 0.16f)))
        {
            using (var aura = new Pen(fiber.WithAlpha((byte)Math.Round(72 * fade)), 4.5f * scale))
                g.DrawPath(aura, shape);
            using (var core = new Pen(fiber.WithAlpha((byte)Math.Round(175 * fade)), 1.1f * scale) { DashStyle = DashStyle.Dash })
                g.DrawPath(core, shape);
        }

        // 3. Sharp high-visibility converging corner lock caliper brackets
        var arm = Math.Min(22f * scale, Math.Min(lockRect.Width, lockRect.Height) * 0.28f);
        RhineGdiPrimitives.DrawCornerBrackets(g, lockRect, accent.WithAlpha((byte)Math.Round(250 * fade)), arm, 2.6f * scale);
        var innerBracket = RectangleF.Inflate(lockRect, -3.5f * scale, -3.5f * scale);
        if (innerBracket.Width > 12f && innerBracket.Height > 12f)
            RhineGdiPrimitives.DrawCornerBrackets(g, innerBracket, fiber.WithAlpha((byte)Math.Round(185 * fade)), arm * 0.65f, 1.1f * scale);

        // 4. YoRHa telemetry lock badge near top-left shoulder
        if (lockRect.Width >= 92f * scale && lockRect.Height >= 36f * scale)
        {
            tagFont ??= RhineGdiPrimitives.CreateMonoFont(8f, FontStyle.Bold);
            var textSize = g.MeasureString(label, tagFont);
            var pillW = Math.Min(lockRect.Width - 16f, textSize.Width + 22f * scale);
            var pillH = Math.Max(18f * scale, textSize.Height + 5f * scale);
            var pillX = lockRect.Left + 8f * scale;
            var pillY = Math.Max(3f, lockRect.Top - pillH * 0.45f);
            var pill = new RectangleF(pillX, pillY, pillW, pillH);

            RhineGdiPrimitives.DrawChamferedSurface(
                g, pill,
                theme.HeaderBarFill.WithAlpha((byte)Math.Round(236 * fade)),
                accent.WithAlpha((byte)Math.Round(240 * fade)),
                4f * scale, 1.2f * scale,
                accent.WithAlpha((byte)Math.Round(255 * fade)));

            var indicator = new RectangleF(pill.Left + 6f * scale, pill.Top + (pill.Height - 5f * scale) / 2f, 5f * scale, 5f * scale);
            using (var dotBrush = new SolidBrush(accent.WithAlpha((byte)Math.Round(255 * fade))))
                g.FillRectangle(dotBrush, indicator);

            var textRect = new RectangleF(indicator.Right + 4f * scale, pill.Top + 1f, Math.Max(4f, pill.Right - indicator.Right - 6f * scale), pill.Height - 2f);
            RhineGdiPrimitives.DrawCrispText(g, label, tagFont, textRect, theme.HeaderBarInk.WithAlpha((byte)Math.Round(250 * fade)), StringAlignment.Near);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Stop();
            timer.Dispose();
            tagFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
