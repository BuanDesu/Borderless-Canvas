using BorderlessFlatWindow.Core.Appearance;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Windows;
using Microsoft.Win32;

namespace BorderlessFlatWindow.App;

internal sealed partial class MainForm
{
    private readonly System.Windows.Forms.Timer dismissPopup = new() { Interval = 160 };
    private bool followWallpaper = true, samplingWallpaper, popupServices, sampleRequested, appearancePending;
    private bool nativePopupBackdrop, observedHighContrast;
    private int paletteGeneration;
    private string? paletteLayout;
    private Dictionary<string, uint> monitorDpi = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Windows.Forms.Timer paletteRefresh = new() { Interval = 140 };
    private Dictionary<string, uint?> monitorSeeds = new(StringComparer.OrdinalIgnoreCase);
    private readonly ToolTip headerHints = new();
    private void ConfigurePopup(Control header)
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = reviewPanel; TopMost = true;
        StartPosition = FormStartPosition.Manual; DoubleBuffered = true;
        observedHighContrast = SystemInformation.HighContrast;
        var collapse = ((CanvasHeader)header).CollapseButton;
        headerHints.SetToolTip(collapse, "收起面板 · 双击托盘图标返回");
        collapse.Click += (_, _) => Hide(); ChromeTheme.Apply(collapse);
        collapse.BackColor = Color.Transparent;
        Deactivate += (_, _) => { if (!IsDisposed) dismissPopup.Start(); };
        dismissPopup.Tick += (_, _) =>
        {
            dismissPopup.Stop();
            TryDismissPopup();
        };
        Resize += (_, _) => UpdatePopupRegion();
        LocationChanged += (_, _) => QueuePaletteRefresh(sample: false);
        DpiChanged += (_, _) => QueuePaletteRefresh(sample: false);
        paletteRefresh.Tick += (_, _) => { paletteRefresh.Stop(); _ = RefreshPaletteAsync(); };
        VisibleChanged += (_, _) => { if (Visible) RefreshPopupAppearance(); };
        DockPopup(Screen.PrimaryScreen ?? Screen.FromControl(this)); UpdatePopupRegion();
    }
    private void TryDismissPopup()
    { if (!reviewPanel && Visible && !management.HasOverview && !OwnedForms.Any(f => f.Visible) && !ForegroundWindowBookmark.IsApplicationForeground) Hide(); }
    private void UpdatePopupRegion()
    {
        if (showWithoutActivation || Width < 1 || Height < 1) return;
        var alignment = Width >= 620 * DeviceDpi / 96f ? TabAlignment.Left : TabAlignment.Top;
        if (tabs.Alignment != alignment) tabs.Alignment = alignment;
        if (nativePopupBackdrop)
        {
            if (Region is not null) { var previous = Region; Region = null; previous.Dispose(); }
            return;
        }
        using var path = ChromeTheme.Round(ClientRectangle, 12 * DeviceDpi / 96f);
        var old = Region; Region = new Region(path); old?.Dispose();
    }
    private void DockPopup(Screen monitor)
    {
        if (showWithoutActivation) return;
        var scale = monitorDpi.GetValueOrDefault(monitor.DeviceName, (uint)DeviceDpi) / 96f; var area = monitor.WorkingArea; var gap = Math.Max(8, (int)(12 * scale));
        var width = Math.Min((int)(720 * scale), area.Width - gap * 2);
        var height = Math.Min((int)(640 * scale), area.Height - gap * 2);
        Padding = new((int)Math.Round(9 * scale));
        MinimumSize = new(Math.Min((int)(360 * scale), width), Math.Min((int)(540 * scale), height));
        Bounds = new(area.Right - width - gap, area.Bottom - height - gap, width, height);
    }
    private void StartPopupServices()
    {
        if (popupServices) return; popupServices = true;
        SystemEvents.UserPreferenceChanged += WallpaperPreferenceChanged;
        DockPopup(Screen.FromControl(this));
        RefreshPopupAppearance();
        QueuePaletteRefresh(sample: true);
    }
    private void StopPopupServices()
    {
        if (popupServices) SystemEvents.UserPreferenceChanged -= WallpaperPreferenceChanged;
        popupServices = false;
        paletteGeneration++;
        paletteRefresh.Dispose();
        dismissPopup.Dispose();
        headerHints.Dispose();
    }
    private void WallpaperPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (!IsHandleCreated || IsDisposed || Disposing) return;
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.Color or UserPreferenceCategory.General
            or UserPreferenceCategory.Accessibility or UserPreferenceCategory.VisualStyle)
            try { BeginInvoke(() =>
            {
                RefreshPopupAppearance();
                QueuePaletteRefresh(sample: e.Category == UserPreferenceCategory.Desktop);
            }); }
            catch (InvalidOperationException) { }
    }
    private void RefreshPopupAppearance()
    {
        if (IsDisposed || Disposing) return;
        var highContrast = SystemInformation.HighContrast;
        if (observedHighContrast != highContrast)
        {
            observedHighContrast = highContrast;
            ChromeTheme.Apply(this); management.RefreshMenus();
            if (trayMenu is not null) ChromeTheme.StyleMenu(trayMenu);
            PerformLayout();
            Invalidate(true);
        }
        RefreshPopupBackdrop();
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
        var accepted = request && NativeOverviewBackdrop.TryApply(Handle, roundPopup: true).Accepted;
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
        base.OnPaintBackground(e);
    }
    private void QueuePaletteRefresh(bool sample)
    {
        if (!popupServices || IsDisposed || Disposing) return;
        if (sample) { sampleRequested = true; paletteGeneration++; }
        paletteRefresh.Stop();
        paletteRefresh.Start();
    }

    private async Task RefreshPaletteAsync()
    {
        if (!popupServices || IsDisposed || Disposing) return;
        if (!followWallpaper) monitorSeeds.Clear();
        if (sampleRequested && followWallpaper && !SystemInformation.HighContrast)
        {
            if (samplingWallpaper) return;
            samplingWallpaper = true;
            var generation = paletteGeneration;
            sampleRequested = false;
            try
            {
                var seeds = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase);
                foreach (var screen in Screen.AllScreens)
                {
                    seeds[screen.DeviceName] = await WallpaperPaletteReader.ReadSeedAsync(screen.Bounds);
                    if (!popupServices || generation != paletteGeneration) return;
                }
                monitorSeeds = seeds;
            }
            finally
            {
                samplingWallpaper = false;
                if (sampleRequested) QueuePaletteRefresh(sample: false);
            }
        }
        var changed = DesktopColors.Publish(monitorSeeds);
        appearancePending |= changed || ChromeTheme.MainPalette != DesktopColors.At(Bounds);
        ApplyDeferredPalette();
    }

    internal void ApplyDeferredPalette()
    {
        if (!appearancePending || IsDisposed || Disposing || management.HasOverview || pageTransitions.Any(t => t.IsActive)) return;
        appearancePending = false;
        ChromeTheme.SetPalette(DesktopColors.At(Bounds));
        ChromeTheme.Apply(this);
        management.RefreshAppearance();
        if (trayMenu is not null) ChromeTheme.StyleMenu(trayMenu);
        RefreshPopupBackdrop();
        Invalidate(true);
    }
}
