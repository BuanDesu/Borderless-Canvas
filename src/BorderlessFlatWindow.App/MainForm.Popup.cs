using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Windows;
using Microsoft.Win32;

namespace BorderlessFlatWindow.App;

internal sealed partial class MainForm
{
    private readonly System.Windows.Forms.Timer dismissPopup = new() { Interval = 160 };
    private bool followWallpaper = true;
    private bool popupServices;
    private bool nativePopupBackdrop, observedHighContrast;
    private Dictionary<string, uint> monitorDpi = new(StringComparer.OrdinalIgnoreCase);

    private void ConfigurePopup()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = reviewPanel; TopMost = true;
        StartPosition = FormStartPosition.Manual; DoubleBuffered = true;
        observedHighContrast = SystemInformation.HighContrast;

        Deactivate += (_, _) => { if (!IsDisposed) dismissPopup.Start(); };
        dismissPopup.Tick += (_, _) =>
        {
            dismissPopup.Stop();
            TryDismissPopup();
        };
        Resize += (_, _) => UpdatePopupRegion();
        VisibleChanged += (_, _) =>
        {
            if (Visible)
            {
                RefreshPopupAppearance();
                terminalHost?.PlayRevealAnimation(management.OverviewAnimationChecked);
            }
        };
        DockPopup(Screen.PrimaryScreen ?? Screen.FromControl(this));
        UpdatePopupRegion();
    }

    private void TryDismissPopup()
    { if (!reviewPanel && Visible && !management.HasOverview && !OwnedForms.Any(f => f.Visible) && !ForegroundWindowBookmark.IsApplicationForeground) Hide(); }

    private void UpdatePopupRegion()
    {
        if (showWithoutActivation || Width < 1 || Height < 1) return;
        if (nativePopupBackdrop)
        {
            if (Region is not null) { var previous = Region; Region = null; previous.Dispose(); }
            return;
        }
        using var path = RhineGdiPrimitives.Chamfer(ClientRectangle, 10 * DeviceDpi / 96f);
        var old = Region; Region = new Region(path); old?.Dispose();
    }

    private void DockPopup(Screen monitor)
    {
        if (showWithoutActivation) return;
        var scale = monitorDpi.GetValueOrDefault(monitor.DeviceName, (uint)DeviceDpi) / 96f;
        var area = monitor.WorkingArea;
        var gap = Math.Max(8, (int)(12 * scale));
        var width = Math.Min((int)(980 * scale), area.Width - gap * 2);
        var height = Math.Min((int)(680 * scale), area.Height - gap * 2);
        Padding = Padding.Empty;
        MinimumSize = new(Math.Min((int)(420 * scale), width), Math.Min((int)(540 * scale), height));
        Bounds = new(area.Right - width - gap, area.Bottom - height - gap, width, height);
    }

    private void StartPopupServices()
    {
        if (popupServices) return; popupServices = true;
        SystemEvents.UserPreferenceChanged += SystemAppearanceChanged;
        DockPopup(Screen.FromControl(this));
        RefreshPopupAppearance();
    }

    private void StopPopupServices()
    {
        if (popupServices) SystemEvents.UserPreferenceChanged -= SystemAppearanceChanged;
        popupServices = false;
        dismissPopup.Dispose();
    }

    private void SystemAppearanceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (!IsHandleCreated || IsDisposed || Disposing) return;
        if (e.Category is UserPreferenceCategory.Color or UserPreferenceCategory.General
            or UserPreferenceCategory.Accessibility or UserPreferenceCategory.VisualStyle)
        {
            try { BeginInvoke(RefreshPopupAppearance); }
            catch (InvalidOperationException) { }
        }
    }

    private void RefreshPopupAppearance()
    {
        if (IsDisposed || Disposing) return;
        RhineTheme.NotifySystemChanged();
        var highContrast = SystemInformation.HighContrast;
        var paletteChanged = observedHighContrast != highContrast;
        observedHighContrast = highContrast;
        var p = RhineTheme.Current;
        BackColor = p.CanvasBackdropSolid;
        ForeColor = p.InkPrimary;

        if (paletteChanged)
        {
            management?.RefreshMenus();
            if (trayMenu is not null) RhineMenuRenderer.Style(trayMenu);
        }
        RefreshPopupBackdrop();
        terminalHost?.ConfigureBackdrop(nativePopupBackdrop, highContrast);
        SyncTerminalState();
    }

    private void RefreshPopupBackdrop()
    {
        if (showWithoutActivation || !IsHandleCreated || IsDisposed || Disposing) return;
        var request = !SystemInformation.HighContrast && !OverviewRuntimeOptions.ForceSolid
            && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && NativeOverviewBackdrop.TransparencyAllowed();
        if (request && Region is not null)
        {
            var previous = Region;
            Region = null;
            previous.Dispose();
        }
        var accepted = request && NativeOverviewBackdrop.TryApply(Handle, roundPopup: false).Accepted;
        if (!accepted && (request || nativePopupBackdrop)) NativeOverviewBackdrop.Clear(Handle);
        if (accepted == nativePopupBackdrop && (accepted || Region is not null)) return;
        nativePopupBackdrop = accepted;
        DoubleBuffered = !accepted;
        UpdatePopupRegion();
        Invalidate(true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (nativePopupBackdrop)
        {
            var rect = e.ClipRectangle;
            var dc = e.Graphics.GetHdc();
            try { if (NativeOverviewBackdrop.PaintTransparentClient(dc, rect.Left, rect.Top, rect.Right, rect.Bottom)) return; }
            finally { e.Graphics.ReleaseHdc(dc); }
        }
        e.Graphics.Clear(RhineTheme.Current.CanvasBackdropSolid);
    }
}
