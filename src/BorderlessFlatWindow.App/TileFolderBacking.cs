using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

/// <summary>
/// Non-activating, click-through dossier binder bed rendered directly behind the active stacked window
/// so the active window and bottom TileTitleRail divider tabs read as one physical folder folio.
/// </summary>
internal sealed class TileFolderBacking : LayeredOverlayForm
{
    private int tabCount = 2;
    private double dpiScale = 1.0;
    private nint anchorAfterHwnd;
    private Font? labelFont;

    internal TileFolderBacking() : base(mouseTransparent: true)
    {
        Text = AccessibleName = "平铺文件夹分页底衬";
    }

    internal void Present(PixelRect stackArea, PixelRect workArea, uint dpi, int totalTabs, nint activeWindowHwnd)
    {
        if (IsDisposed || Disposing || stackArea.Width < 32 || stackArea.Height < 32) return;
        dpiScale = dpi > 0 ? dpi / 96.0 : DeviceDpi / 96.0;
        tabCount = Math.Max(2, totalTabs);
        anchorAfterHwnd = activeWindowHwnd;

        var pad = Math.Max(4, (int)Math.Round(10 * dpiScale));
        var topExtra = Math.Max(6, (int)Math.Round(12 * dpiScale));
        var left = Math.Max(workArea.Left, stackArea.Left - pad);
        var top = Math.Max(workArea.Top, stackArea.Top - topExtra);
        var right = Math.Min(workArea.Right, stackArea.Right + pad);
        var bottom = Math.Min(workArea.Bottom, stackArea.Bottom);
        var proposed = Rectangle.FromLTRB(left, top, Math.Max(left + 8, right), Math.Max(top + 8, bottom));

        var changed = Bounds != proposed;
        if (changed) Bounds = proposed;
        InvalidateLayer();
        if (!Visible) Show();
        PlaceBehindWindow();
    }

    internal Bitmap RenderPreviewBitmap(Size size, int tabs = 4)
    {
        tabCount = Math.Max(2, tabs);
        dpiScale = 1.0;
        var bmp = new Bitmap(Math.Max(64, size.Width), Math.Max(64, size.Height), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        PaintOverlay(g, bmp.Size);
        return bmp;
    }

    private void PlaceBehindWindow()
    {
        if (!IsHandleCreated || IsDisposed) return;
        // Position strictly underneath the active window in the Z-order without stealing focus
        var after = anchorAfterHwnd != 0 && IsWindow(anchorAfterHwnd) ? anchorAfterHwnd : new nint(1); // HWND_BOTTOM
        SetWindowPos(Handle, after, 0, 0, 0, 0, 0x0010 | 0x0002 | 0x0001 | 0x0200); // NOACTIVATE | NOMOVE | NOSIZE | NOOWNERZORDER
    }

    protected override void PaintOverlay(Graphics graphics, Size size)
    {
        if (size.Width < 24 || size.Height < 24) return;
        RhineGdiPrimitives.ConfigureCrispText(graphics);
        var theme = Palette;
        var s = (float)dpiScale;

        // 1. Rear stacked dossier sheet steps peeking above & right
        var sheets = Math.Min(3, tabCount - 1);
        for (var i = sheets; i >= 1; i--)
        {
            var offset = i * 4f * s;
            var backRect = new RectangleF(offset * 0.8f, Math.Max(1f, (sheets - i) * 3f * s), size.Width - offset * 1.4f, size.Height - offset * 0.4f);
            using var backPath = RhineGdiPrimitives.Chamfer(backRect, 6f * s);
            var sheetTint = theme.IsDark
                ? Color.FromArgb(208, Math.Max(16, theme.SurfaceSubtle.R + i * 5), Math.Max(16, theme.SurfaceSubtle.G + i * 5), Math.Max(16, theme.SurfaceSubtle.B + i * 4))
                : Color.FromArgb(228, Math.Max(215, theme.SurfaceSubtle.R - i * 4), Math.Max(210, theme.SurfaceSubtle.G - i * 4), Math.Max(202, theme.SurfaceSubtle.B - i * 4));
            using (var fill = new SolidBrush(sheetTint)) graphics.FillPath(fill, backPath);
            using (var rim = new Pen(theme.StructureBorder, 1f * s)) graphics.DrawPath(rim, backPath);
        }

        // 2. Primary physical binder backing folio enveloping the active window zone
        var topStep = Math.Max(8f, (sheets + 1) * 3.5f * s);
        var mainRect = new RectangleF(2f * s, topStep, size.Width - 4f * s, Math.Max(12f, size.Height - topStep));
        RhineGdiPrimitives.DrawMachinedPlate(graphics, mainRect, theme, 8f * s, theme.SignalAmberBright, elevated: false);

        // 3. Top-left manila/Rhine folder index shoulder badge
        labelFont ??= RhineGdiPrimitives.CreateMonoFont(7.5f, FontStyle.Bold);
        var label = $"FOLIO // STACK-{tabCount:00}";
        var lblSize = graphics.MeasureString(label, labelFont);
        var earW = Math.Min(mainRect.Width * 0.65f, lblSize.Width + 18f * s);
        var earH = Math.Min(20f * s, topStep + 6f * s);
        var earRect = new RectangleF(mainRect.Left + 8f * s, Math.Max(1f, mainRect.Top - earH * 0.45f), earW, earH);
        RhineGdiPrimitives.DrawChamferedSurface(graphics, earRect, theme.HeaderBarFill, theme.StructureBorderStrong, 4f * s, 1f * s, theme.SignalAmberBright);
        RhineGdiPrimitives.DrawCrispText(graphics, label, labelFont,
            new RectangleF(earRect.Left + 8f * s, earRect.Top, earRect.Width - 10f * s, earRect.Height),
            theme.HeaderBarInk, StringAlignment.Near);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) labelFont?.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);
}
