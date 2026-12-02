using System.Drawing.Drawing2D;
using System.Drawing.Text;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.DesignSystem;
using Timer = System.Windows.Forms.Timer;

namespace BorderlessFlatWindow.App;

/// <summary>Non-activating, click-through Per-Pixel Alpha authorization sequence for cold start and initial canvas takeover.</summary>
internal sealed class AuthorizationPrologueOverlay : LayeredOverlayForm
{
    private const double DurationMs = 1220.0;
    private readonly Timer animTimer = new() { Interval = 18 };
    private readonly long startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
    private string subtitle = "DESKTOP TERMINAL ACCESS";
    private bool stage2AudioPlayed, stage3AudioPlayed;

    internal AuthorizationPrologueOverlay() : base(mouseTransparent: true)
    {
        AccessibleRole = AccessibleRole.StatusBar;
        animTimer.Tick += (_, _) => OnTick();
    }

    internal void Present(Rectangle workArea, int dpi, string modeLabel, bool playAudio)
    {
        subtitle = string.IsNullOrWhiteSpace(modeLabel) ? "DESKTOP TERMINAL ACCESS" : modeLabel;
        var scale = Math.Max(1f, dpi / 96f);
        var width = (int)Math.Round(480 * scale);
        var height = (int)Math.Round(152 * scale);
        var x = workArea.Left + (workArea.Width - width) / 2;
        var y = workArea.Top + Math.Max((int)(28 * scale), (workArea.Height - height) / 3);
        Bounds = new(x, y, width, height);
        stage2AudioPlayed = stage3AudioPlayed = false;

        if (playAudio) RhineAudioEngine.Play(RhineAudioCue.AuthSweep);
        InvalidateLayer();
        if (!Visible) Show();
        animTimer.Start();
    }

    private void OnTick()
    {
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        var t = Math.Clamp(elapsed / DurationMs, 0, 1);

        if (!stage2AudioPlayed && t >= 0.32)
        {
            stage2AudioPlayed = true;
            RhineAudioEngine.Play(RhineAudioCue.Tick);
        }
        if (!stage3AudioPlayed && t >= 0.68)
        {
            stage3AudioPlayed = true;
            RhineAudioEngine.Play(RhineAudioCue.Confirm);
        }

        InvalidateLayer();
        if (t >= 1.0)
        {
            animTimer.Stop();
            Close();
        }
    }

    protected override void PaintOverlay(Graphics g, Size size)
    {
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        var t = Math.Clamp(elapsed / DurationMs, 0, 1);
        var fadeOut = t > 0.84 ? Math.Clamp((1.0 - t) / 0.16, 0, 1) : Math.Clamp(t / 0.10, 0, 1);
        if (fadeOut <= 0.01) return;

        var p = Palette;
        var scale = Math.Max(1f, DeviceDpi / 96f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        // Lateral luminous fiber-optic wing lines
        var wingReach = (float)(fadeOut * 36f * scale);
        var midY = size.Height * 0.5f;
        var padX = 28f * scale;
        using var fiberPen = new Pen(p.SignalFiber.WithAlpha((byte)(210 * fadeOut)), 1.8f * scale);
        g.DrawLine(fiberPen, padX - wingReach, midY, padX, midY);
        g.DrawLine(fiberPen, size.Width - padX, midY, size.Width - padX + wingReach, midY);

        var card = new RectangleF(padX, 8 * scale, size.Width - padX * 2, size.Height - 16 * scale);
        if (card.Width < 40 || card.Height < 30) return;

        var shadowRect = new RectangleF(card.X + 3 * scale, card.Y + 5 * scale, card.Width, card.Height);
        using var shadowPath = RhineGdiPrimitives.Chamfer(shadowRect, 8 * scale);
        using var shadowBrush = new SolidBrush(p.DropShadowColor.WithAlpha((byte)(p.DropShadowColor.A * fadeOut)));
        g.FillPath(shadowBrush, shadowPath);

        var fill = p.SurfaceElevated.WithAlpha((byte)(244 * fadeOut));
        var border = p.SignalAmberBright.WithAlpha((byte)(230 * fadeOut));
        RhineGdiPrimitives.DrawChamferedSurface(g, card, fill, border, 8 * scale, 1.5f * scale,
            (t >= 0.68 ? p.SignalPhosphorBright : p.SignalAmberBright).WithAlpha((byte)(255 * fadeOut)));

        var sealSize = card.Height - 28 * scale;
        var sealCenter = new PointF(card.Left + 18 * scale + sealSize * 0.5f, card.Top + card.Height * 0.5f);
        var ringRadius = sealSize * 0.45f;
        using var arcPen = new Pen(p.SignalAmberBright.WithAlpha((byte)(220 * fadeOut)), 1.8f * scale);
        using var subArcPen = new Pen(p.SignalFiber.WithAlpha((byte)(180 * fadeOut)), 1.2f * scale);
        var rotDeg = (float)(t * 210.0);
        var ringBox = new RectangleF(sealCenter.X - ringRadius, sealCenter.Y - ringRadius, ringRadius * 2, ringRadius * 2);
        g.DrawArc(arcPen, ringBox, -90 + rotDeg, 130);
        g.DrawArc(arcPen, ringBox, 110 + rotDeg, 90);
        var innerBox = RectangleF.Inflate(ringBox, -5 * scale, -5 * scale);
        g.DrawArc(subArcPen, innerBox, 40 - rotDeg * 1.4f, 160);

        var coreSize = sealSize * 0.42f;
        RhineGdiPrimitives.DrawFibonacciMark(g, new RectangleF(sealCenter.X - coreSize * 0.5f, sealCenter.Y - coreSize * 0.5f, coreSize, coreSize), p);

        var textX = card.Left + 28 * scale + sealSize;
        var textW = Math.Max(40, card.Right - textX - 18 * scale);
        var phaseCode = t < 0.35 ? "REQUESTING ACCESS // 01" : t < 0.68 ? "IDENTITY CONFIRMED // 02" : "CANVAS AUTHORIZED // READY";
        var pct = (int)Math.Round(t * 100);

        using var monoFont = RhineGdiPrimitives.CreateMonoFont(9.5f, FontStyle.Bold);
        using var smallMonoFont = RhineGdiPrimitives.CreateMonoFont(8.5f, FontStyle.Regular);
        using var titleFont = RhineGdiPrimitives.CreatePrimaryFont(10.5f, FontStyle.Bold);
        using var phaseBrush = new SolidBrush((t >= 0.68 ? p.SignalPhosphorBright : p.SignalAmberBright).WithAlpha((byte)(255 * fadeOut)));
        using var inkBrush = new SolidBrush(p.InkPrimary.WithAlpha((byte)(255 * fadeOut)));
        using var mutedBrush = new SolidBrush(p.InkMuted.WithAlpha((byte)(255 * fadeOut)));
        using var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };

        g.DrawString(phaseCode, monoFont, phaseBrush, new RectangleF(textX, card.Top + 16 * scale, textW, 20 * scale), fmt);
        g.DrawString("斐波那契构图 · " + subtitle, titleFont, inkBrush, new RectangleF(textX, card.Top + 38 * scale, textW, 22 * scale), fmt);

        var barY = card.Top + 68 * scale;
        var barH = 5 * scale;
        using var trackBrush = new SolidBrush(p.WellBacking.WithAlpha((byte)(240 * fadeOut)));
        using var fillBrush = new SolidBrush((t >= 0.68 ? p.SignalPhosphorBright : p.SignalAmberBright).WithAlpha((byte)(255 * fadeOut)));
        g.FillRectangle(trackBrush, textX, barY, textW, barH);
        g.FillRectangle(fillBrush, textX, barY, (float)(textW * t), barH);

        g.DrawString($"SPATIAL OS SYNC   {pct:000}%", smallMonoFont, mutedBrush, new RectangleF(textX, barY + 9 * scale, textW, 18 * scale), fmt);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) animTimer.Dispose();
        base.Dispose(disposing);
    }
}
