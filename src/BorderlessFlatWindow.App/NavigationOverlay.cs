using BorderlessFlatWindow.Core.Appearance;
using System.Runtime.InteropServices;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

/// <summary>Shared dark, translucent navigation chrome for mouse and touch feedback.</summary>
internal class NavigationOverlay : Form
{
    private readonly bool mouseTransparent;
    internal NavigationOverlay(bool mouseTransparent)
    {
        this.mouseTransparent = mouseTransparent;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Font = SystemFonts.MessageBoxFont!;
        RefreshMaterial();
    }
    protected MonetPalette Palette => DesktopColors.At(Bounds);

    private void RefreshMaterial()
    {
        var contrast = SystemInformation.HighContrast;
        var colors = Palette;
        BackColor = colors.Panel;
        ForeColor = colors.Text;
        if (Opacity != 0) Opacity = !contrast && NativeOverviewBackdrop.TransparencyAllowed() ? mouseTransparent ? .94 : .88 : 1;
        if (mouseTransparent && IsHandleCreated && Opacity == 1)
            SetLayeredWindowAttributes(Handle, 0, 255, 2); // Keep cross-process hit-through even with opaque pixels.
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RefreshMaterial();
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) RefreshMaterial();
    }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e); if (Width <= 0 || Height <= 0) return;
        using var round = ChromeTheme.Round(new Rectangle(0, 0, Width, Height), 15 * DeviceDpi / 96f); var previous = Region; Region = new(round); previous?.Dispose();
    }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    { get { var value = base.CreateParams; value.ExStyle |= 0x08000080 | (mouseTransparent ? 0x00080020 : 0); return value; } }
    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x21) { message.Result = 3; return; }
        if (mouseTransparent && message.Msg == 0x84) { message.Result = -1; return; }
        base.WndProc(ref message);
        if (Visible && (message.Msg is 0x1A or 0x31A)) { RefreshMaterial(); Invalidate(true); }
    }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);
}
