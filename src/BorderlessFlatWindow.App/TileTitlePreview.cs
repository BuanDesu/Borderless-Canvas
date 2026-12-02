using BorderlessFlatWindow.Core.Appearance;
using System.Diagnostics;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

/// <summary>Reveals the upper part of one native thumbnail from the top of the title stack.</summary>
internal sealed class TileTitlePreview : Form
{
    private readonly System.Windows.Forms.Timer frames = new() { Interval = 15 };
    private readonly string title;
    private IOverviewPreview? thumbnail;
    private double scaledSourceHeight;
    private long started;
    private int x, bottom, width, height, edge;

    private readonly MonetPalette palette;

    internal TileTitlePreview(string title, bool aboveActiveWindow, MonetPalette palette)
    {
        this.palette = palette;
        this.title = string.IsNullOrWhiteSpace(title) ? "应用窗口" : title;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = aboveActiveWindow;
        BackColor = palette.Panel;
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
        edge = Math.Max(1, (int)Math.Round(2 * scale));
        var inset = Math.Min(Math.Max(edge, (int)Math.Round(8 * scale)), area.Width / 6);
        var availableHeight = anchor.Top - area.Top;
        width = Math.Min(area.Width - 2 * inset, (int)Math.Round(560 * scale));
        if (width < 32 || availableHeight < 2 * edge + 24) return false;

        bottom = anchor.Top;
        x = Math.Clamp(anchor.Left + anchor.Width / 2 - width / 2, area.Left + inset, area.Right - inset - width);
        thumbnail = new DwmOverviewPreviewPort(Handle).Create(source);
        if (thumbnail?.SourceSize is { } content)
        {
            scaledSourceHeight = content.Height * (width - 2 * edge) / content.Width;
            var exposedHeight = (int)Math.Round(Math.Min(224 * scale, scaledSourceHeight * .58));
            height = Math.Min(availableHeight, Math.Max(1, exposedHeight) + 2 * edge);
        }
        else
        {
            DiscardThumbnail();
            height = Math.Min(availableHeight, (int)Math.Round(46 * scale));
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
        var visible = Math.Max(2 * edge + 1, (int)Math.Round(height * eased));
        Bounds = new(x, bottom - visible, width, visible);
        if (thumbnail is not null)
        {
            var cropHeight = Math.Min(1, (visible - 2 * edge) / scaledSourceHeight);
            var crop = new RectD(PointD.Zero, new(1, cropHeight));
            if (!thumbnail.Update(new(edge, edge, width - edge, visible - edge), crop, 255)) DiscardThumbnail();
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 2 || Height < 2) return;
        using var rim = new Pen(palette.Primary, Math.Max(1, edge));
        e.Graphics.DrawRectangle(rim, 0, 0, Width - 1, Height - 1);
        if (thumbnail is null && Height >= Font.Height + 4)
            TextRenderer.DrawText(e.Graphics, title, Font, Rectangle.Inflate(ClientRectangle, -edge - 4, 0),
                palette.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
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
            DiscardThumbnail();
        }
        base.Dispose(disposing);
    }
}
