using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

/// <summary>Per-pixel alpha non-activating overlay form backed by UpdateLayeredWindow and DrawToBitmap support.</summary>
internal abstract class LayeredOverlayForm : Form
{
    private readonly bool mouseTransparent;
    private double surfaceOpacity = 1.0;
    private bool layerDirty = true;

    protected RhinePalette Palette => RhineTheme.Current;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal new double Opacity
    {
        get => surfaceOpacity;
        set
        {
            var clamped = Math.Clamp(value, 0, 1);
            if (Math.Abs(surfaceOpacity - clamped) < 0.001) return;
            surfaceOpacity = clamped;
            if (IsHandleCreated && Visible) CommitLayer();
        }
    }

    protected LayeredOverlayForm(bool mouseTransparent)
    {
        this.mouseTransparent = mouseTransparent;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        RhineTheme.Changed += OnThemeChanged;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var value = base.CreateParams;
            // WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE (+ WS_EX_TRANSPARENT)
            value.ExStyle |= 0x00080080 | 0x08000000 | (mouseTransparent ? 0x00000020 : 0);
            return value;
        }
    }

    protected void InvalidateLayer()
    {
        layerDirty = true;
        if (IsHandleCreated && Visible) CommitLayer();
        else Invalidate();
    }

    protected abstract void PaintOverlay(Graphics graphics, Size size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (Visible) CommitLayer();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) CommitLayer();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        layerDirty = true;
        if (IsHandleCreated && Visible) CommitLayer();
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (IsHandleCreated && Visible && !layerDirty) UpdatePositionOnly();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Keep transparent background for DrawToBitmap capture without filling opaque rectangles.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        RhineGdiPrimitives.ConfigureCrispText(e.Graphics);
        PaintOverlay(e.Graphics, ClientSize);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0021) { message.Result = 3; return; } // WM_MOUSEACTIVATE -> MA_NOACTIVATE
        if (mouseTransparent && message.Msg == 0x0084) { message.Result = -1; return; } // WM_NCHITTEST -> HTTRANSPARENT
        base.WndProc(ref message);
        if (Visible && message.Msg is 0x001A or 0x031A) InvalidateLayer();
    }

    private void OnThemeChanged()
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired) { try { BeginInvoke(InvalidateLayer); } catch (InvalidOperationException) { } }
        else InvalidateLayer();
    }

    private void UpdatePositionOnly()
    {
        if (!IsHandleCreated || IsDisposed) return;
        var pt = new NativePoint { X = Left, Y = Top };
        UpdateLayeredWindow(Handle, 0, in pt, 0, 0, 0, 0, 0, 0);
    }

    protected void CommitLayer()
    {
        if (!IsHandleCreated || IsDisposed || Disposing || Width <= 0 || Height <= 0) return;
        layerDirty = false;
        using var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            RhineGdiPrimitives.ConfigureCrispText(g);
            PaintOverlay(g, Size);
        }

        var screenDc = GetDC(0);
        var memoryDc = CreateCompatibleDC(screenDc);
        var hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
        var previous = SelectObject(memoryDc, hBitmap);
        try
        {
            var size = new NativeSize { Width = Width, Height = Height };
            var source = new NativePoint { X = 0, Y = 0 };
            var destination = new NativePoint { X = Left, Y = Top };
            var blend = new BlendFunction
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Clamp((int)Math.Round(surfaceOpacity * 255), 0, 255),
                AlphaFormat = 1 // AC_SRC_ALPHA
            };
            UpdateLayeredWindow(Handle, screenDc, in destination, in size, memoryDc, in source, 0, in blend, 2);
        }
        finally
        {
            SelectObject(memoryDc, previous);
            DeleteObject(hBitmap);
            DeleteDC(memoryDc);
            ReleaseDC(0, screenDc);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) RhineTheme.Changed -= OnThemeChanged;
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeSize { internal int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct BlendFunction { internal byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint obj);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(nint window, nint dstDc, in NativePoint pptDst, in NativeSize psize,
        nint srcDc, in NativePoint pptSrc, uint crKey, in BlendFunction pblend, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(nint window, nint dstDc, in NativePoint pptDst, nint psize,
        nint srcDc, nint pptSrc, uint crKey, nint pblend, uint flags);
}
