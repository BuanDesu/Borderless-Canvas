using System.Diagnostics;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

/// <summary>Reveals the upper part of one native thumbnail from the top of the Rhine Lab title stack.</summary>
internal sealed class TileTitlePreview : Form
{
    private readonly System.Windows.Forms.Timer frames = new() { Interval = 15 };
    private readonly string title;
    private readonly Font headerFont = RhineGdiPrimitives.CreatePrimaryFont(9f, FontStyle.Bold);
    private readonly Font tagFont = RhineGdiPrimitives.CreateMonoFont(7.5f, FontStyle.Bold);
    private IOverviewPreview? thumbnail;
    private double scaledSourceHeight;
    private long started;
    private int x, bottom, width, height, edge, headerHeight;

    internal TileTitlePreview(string title, bool aboveActiveWindow)
    {
        this.title = string.IsNullOrWhiteSpace(title) ? "应用窗口" : title;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = aboveActiveWindow;
        BackColor = RhineTheme.Current.SurfaceElevated;
        DoubleBuffered = true;
        frames.Tick += (_, _) => Advance();
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var value = base.CreateParams;
            value.ExStyle |= 0x080000A0; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT
            return value;
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0084) { message.Result = -1; return; } // HTTRANSPARENT
        if (message.Msg == 0x0021) { message.Result = 3; return; } // MA_NOACTIVATE
        base.WndProc(ref message);
    }

    internal bool Prepare(NativeWindowIdentity source, Rectangle anchor, PixelRect area, double scale)
    {
        edge = Math.Max(1, (int)Math.Round(1.5 * scale));
        headerHeight = Math.Max(24, (int)Math.Round(28 * scale));
        var inset = Math.Min(Math.Max(edge, (int)Math.Round(10 * scale)), area.Width / 6);
        var availableHeight = anchor.Top - area.Top;
        width = Math.Min(area.Width - 2 * inset, (int)Math.Round(480 * scale));
        if (width < 64 || availableHeight < headerHeight + 2 * edge + 20) return false;

        bottom = anchor.Top;
        x = Math.Clamp(anchor.Left + anchor.Width / 2 - width / 2, area.Left + inset, area.Right - inset - width);
        thumbnail = new DwmOverviewPreviewPort(Handle).Create(source);
        if (thumbnail?.SourceSize is { } content)
        {
            scaledSourceHeight = content.Height * (width - 2 * edge) / Math.Max(1, content.Width);
            var maxThumbH = Math.Min((int)Math.Round(270 * scale), Math.Max(48, availableHeight - headerHeight - edge * 2));
            var exposedHeight = (int)Math.Round(Math.Min(maxThumbH, scaledSourceHeight * 0.72));
            height = Math.Min(availableHeight, headerHeight + Math.Max(1, exposedHeight) + edge);
        }
        else
        {
            DiscardThumbnail();
            height = Math.Min(availableHeight, headerHeight + (int)Math.Round(44 * scale));
        }
        return true;
    }

    internal void Pull(bool animate)
    {
        started = Stopwatch.GetTimestamp();
        DrawFrame(animate ? 0 : 1);
        Show();
        if (animate) frames.Start();
    }

    private void Advance()
    {
        var progress = Math.Min(1, Stopwatch.GetElapsedTime(started).TotalMilliseconds / 155);
        DrawFrame(progress);
        if (progress == 1) frames.Stop();
    }

    private void DrawFrame(double progress)
    {
        var remaining = 1 - progress;
        var eased = 1 - remaining * remaining * remaining;
        var visible = Math.Max(headerHeight + edge, (int)Math.Round(height * eased));
        Bounds = new(x, bottom - visible, width, visible);
        if (thumbnail is not null && visible > headerHeight + edge)
        {
            var cropHeight = Math.Min(1, Math.Max(0.01, (visible - headerHeight - edge) / scaledSourceHeight));
            var crop = new RectD(PointD.Zero, new(1, cropHeight));
            if (!thumbnail.Update(new(edge, headerHeight, width - edge, visible - edge), crop, 255)) DiscardThumbnail();
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 4 || Height < 4) return;
        var theme = RhineTheme.Current;
        RhineGdiPrimitives.ConfigureCrispText(e.Graphics);
        e.Graphics.Clear(theme.SurfaceElevated);

        // Soft Rhine Lab folder preview header strip
        var headerRect = new Rectangle(edge, edge, Math.Max(1, Width - 2 * edge), Math.Max(1, headerHeight - edge));
        using (var headerBg = new SolidBrush(theme.HeaderBarFill)) e.Graphics.FillRectangle(headerBg, headerRect);
        using (var stripe = new SolidBrush(theme.SignalAmberBright)) e.Graphics.FillRectangle(stripe, edge, edge, Math.Max(3, edge * 2), headerRect.Height);
        using (var sep = new Pen(theme.StructureBorder, 1f)) e.Graphics.DrawLine(sep, edge, headerHeight - 1, Width - edge, headerHeight - 1);

        var tagW = Width > 220 ? 64 : 0;
        var titleBox = new Rectangle(edge + Math.Max(8, edge * 4), edge, Math.Max(0, Width - 2 * edge - tagW - 14), headerRect.Height);
        TextRenderer.DrawText(e.Graphics, title, headerFont, titleBox, theme.HeaderBarInk,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (tagW > 0)
        {
            TextRenderer.DrawText(e.Graphics, "PREVIEW", tagFont, new Rectangle(Width - edge - tagW - 6, edge, tagW, headerRect.Height),
                theme.SignalAmber, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        if (thumbnail is null && Height > headerHeight + Font.Height)
        {
            var body = new Rectangle(edge + 10, headerHeight, Math.Max(0, Width - 2 * edge - 20), Math.Max(0, Height - headerHeight - edge));
            TextRenderer.DrawText(e.Graphics, "鼠标悬停预览 · 点击切换前置窗口", headerFont, body, theme.InkMuted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        using var rim = new Pen(theme.StructureBorderStrong, Math.Max(1, edge));
        e.Graphics.DrawRectangle(rim, 0, 0, Width - 1, Height - 1);
    }

    private void DiscardThumbnail()
    {
        thumbnail?.Dispose();
        thumbnail = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            frames.Dispose();
            headerFont.Dispose();
            tagFont.Dispose();
            DiscardThumbnail();
        }
        base.Dispose(disposing);
    }
}
