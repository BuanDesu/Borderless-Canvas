using System.Drawing.Imaging;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Core;
using BorderlessFlatWindow.Core.Appearance;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class SpatialOverviewForm : Form
{
    private readonly SpatialOverviewSession model;
    private readonly bool showWithoutActivation, wallpaperPortals;
    private readonly TransitionEffectKind transitionStyle;
    private bool wallpaperLoaded;
    private bool canConfirm = true;
    private bool showWindowPreviews = true;
    private string? managementNotice;
    private IReadOnlyDictionary<Guid, OverviewPreviewSource> previewSources = new Dictionary<Guid, OverviewPreviewSource>();
    private OverviewPreviewSession? previews;
    private PreviewCard[] displayCards = [];
    private Control? previewHost;
    private nint previewDestination;
    private bool closing, refreshingPreviews;
    internal bool IsTransitioning => entering || exiting;
    internal bool WantsPresentation => desiredOpen && !closing && !IsDisposed && !Disposing;
    private readonly bool simple = true;
    internal bool RequiresDesktopSnapshot => !showWithoutActivation && !simple;
    internal int LivePreviewCount => previews?.ResourceCount ?? 0;
    internal double IdlePreparationMilliseconds;

    internal void SetInitialSelection(Guid? selected)
    {
        if (overviewShown) throw new InvalidOperationException("Selection must be set before presentation.");
        if (selected is { } id && model.Select(id)) RefreshSelection();
    }

    internal double PrepareHiddenHost()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (Visible || overviewShown || scene is null) throw new InvalidOperationException("Only an unused retained overview can be prepared.");
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        _ = Handle; _ = scene.Handle; PerformLayout(); scene.EnsureLayout();
        return System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    internal CanvasWindow? ConfirmedTarget { get; private set; }
    internal PointD? ConfirmedCameraPosition { get; private set; }
    internal Guid? ConfirmedWorkspaceId { get; private set; }
    private WorkspaceActions? workspaceActions;
    internal void SetWorkspaceActions(WorkspaceActions actions) => workspaceActions = actions;
    private readonly IReadOnlyList<string>? displayIdentities;
    internal string? SelectedDisplayIdentity => displayIdentities?[scene?.SelectedViewport ?? 0];
    private readonly Rectangle backdropBounds;
    private readonly ContextMenuStrip options = new();
    private Bitmap? focusFrame;
    private readonly Icon brandIcon;

    internal SpatialOverviewForm(IEnumerable<CanvasWindow> windows, Camera2D camera, Rectangle bounds, Guid? selected = null, bool showWithoutActivation = false,
        BookmarkLibrary? bookmarks = null, IEnumerable<RectD>? viewports = null, bool animate = true, bool sceneFixture = false,
        IReadOnlyList<string>? displayIdentities = null, IReadOnlyList<PointD>? canvasOffsets = null,
        IReadOnlyList<MonetPalette>? palettes = null, int primaryViewport = 0,
        TransitionEffectKind transitionStyle = TransitionEffectKind.Scan, bool wallpaperPortals = true)
    {
        _ = sceneFixture;
        var monitorViewports = viewports?.ToArray() is { Length: > 0 } regions ? regions : [new RectD(PointD.Zero, camera.ViewportSize)];
        model = new(windows, camera, new(bounds.Width, bounds.Height), selected);
        this.showWithoutActivation = showWithoutActivation; animateEntrance = animate;
        this.wallpaperPortals = wallpaperPortals; this.transitionStyle = transitionStyle;
        this.displayIdentities = displayIdentities is null ? null : displayIdentities.ToArray();
        backdropBounds = bounds;
        brandIcon = BrandIcon.Load(32);
        Text = ProductBrand.OverviewTitle; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Bounds = bounds;
        ShowInTaskbar = !showWithoutActivation; KeyPreview = true; Icon = brandIcon; DoubleBuffered = true;
        BackColor = RhineTheme.Current.CanvasBackdropSolid;
        ForeColor = RhineTheme.Current.InkPrimary;
        ConfigureOptions();
        ConfigureScene(bookmarks, camera, monitorViewports, canvasOffsets, palettes, primaryViewport, transitionStyle, wallpaperPortals);
        RefreshSelection();
    }

    private void ConfigureOptions()
    {
        options.Items.Add("适配全部    F5", null, (_, _) => { previews?.RetryFailed(); scene?.EnsureLayout(); RefreshSelection(); });
        var previewsToggle = new ToolStripMenuItem("窗口预览") { Checked = true, CheckOnClick = true };
        previewsToggle.CheckedChanged += (_, _) => { showWindowPreviews = previewsToggle.Checked; RefreshSelection(); };
        options.Items.Add(previewsToggle);
        var viewportToggle = new ToolStripMenuItem("显示当前视野") { Checked = simple, CheckOnClick = true };
        viewportToggle.CheckedChanged += (_, _) => scene?.ShowViewports(viewportToggle.Checked);
        options.Items.Add(viewportToggle);
        options.Items.Add("操作提示", null, (_, _) => MessageBox.Show(this, "Tab / Shift+Tab 返回，方向键 / Ctrl+Tab 选择窗口，Enter 定位。\n输入标题筛选，下方工作区卡片切换视角。", "空间总览"));
        RhineMenuRenderer.Style(options);
    }

    protected override bool ShowWithoutActivation => showWithoutActivation;
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            // Form.TopMost reapplies SetWindowPos without SWP_NOACTIVATE during
            // handle creation, even while hidden. Establish native z-order in the
            // creation style instead, so speculative handles cannot take focus.
            parameters.ExStyle |= 0x00000008; // WS_EX_TOPMOST
            if (showWithoutActivation) parameters.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            return parameters;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
        => e.Graphics.Clear(RhineTheme.Current.CanvasBackdropSolid);

    internal void CaptureBackdrop()
    {
        if (!showWithoutActivation && wallpaperPortals && !wallpaperLoaded && scene is not null)
        {
            wallpaperLoaded = true;
            using var wp = WallpaperTextureLoader.TryCaptureMonitorThumbnail(
                new(backdropBounds.Left, backdropBounds.Top, backdropBounds.Right, backdropBounds.Bottom));
            if (wp is not null) scene.SetWallpaper(wp, includeBackdrop: false);
        }
        if (showWithoutActivation || simple) return;
        CaptureSceneBackdrop();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        overviewShown = true;
        if (!desiredOpen) { closing = true; Close(); return; }
        if (!showWithoutActivation)
        {
            RhineAudioEngine.Play(RhineAudioCue.Confirm);
            scene?.SetAmbientPortals(wallpaperPortals);
        }
        if (entering)
        {
            entranceStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            var ms = showWithoutActivation ? 220 : transitionStyle switch { TransitionEffectKind.Iris => 560, TransitionEffectKind.Decode => 640, _ => 220 };
            scene?.Retarget(true, ms);
        }
        else if (!showWithoutActivation) scene?.FocusSearch();
    }

    internal void SetPreviewSources(IEnumerable<OverviewPreviewSource> sources)
    {
        var next = sources.ToDictionary(source => source.Id);
        if (next.Count == previewSources.Count && next.All(pair => previewSources.TryGetValue(pair.Key, out var old) && old == pair.Value)) return;
        previewSources = next; RefreshPreviews();
    }

    internal void UpdateWindows(IEnumerable<CanvasWindow> windows, bool running, string message)
    {
        if (IsDisposed || model.Status != OverviewStatus.Open) return;
        var next = windows.ToArray(); var changed = canConfirm != running || managementNotice != (running ? null : "管理已暂停，暂不可跳转。" + message);
        if (!model.Windows.SequenceEqual(next))
        {
            model.Synchronize(next);
            changed = true;
            if (entering && entranceSource is { } source && !next.Any(w => w.Id == source.Id)) CompleteEntrance();
        }
        canConfirm = running; managementNotice = running ? null : "管理已暂停，暂不可跳转。" + message;
        if (changed) RefreshSelection();
    }

    private void RefreshSelection()
    {
        if (entranceSource is { } old && !model.Windows.Any(window => window.Id == old.Id)) scene?.ShowFocusImage(false);
        scene?.RefreshWindows();
        scene?.SetStatus(managementNotice);
        RefreshPreviews();
    }

    private void RefreshPreviews()
    {
        if (closing || refreshingPreviews || IsDisposed || !IsHandleCreated || !sceneReady || scene is null || !scene.IsHandleCreated) return;
        if (IsTransitioning && animationCards is not null) return;
        refreshingPreviews = true;
        try { RefreshPreviewsCore(); }
        finally { refreshingPreviews = false; }
    }

    private void RefreshPreviewsCore()
    {
        var host = TopLevelControl;
        if (host is null || !host.IsHandleCreated || scene is null) return;
        if (!ReferenceEquals(previewHost, host) || previewDestination != host.Handle)
        {
            ReleasePreviews(); previewHost = host; previewDestination = host.Handle;
            host.HandleDestroyed += PreviewHostDestroyed;
            previews = new(new DwmOverviewPreviewPort(previewDestination));
        }
        var current = previews!;
        var layoutStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        var cards = scene.PreviewLayout().Select(card => new PreviewCard(card.Id, previewSources.GetValueOrDefault(card.Window)?.Identity, card.Bounds, card.Fallback, card.Fraction)).ToArray();
        previewLayoutMilliseconds += System.Diagnostics.Stopwatch.GetElapsedTime(layoutStarted).TotalMilliseconds;
        var syncStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        current.Synchronize(cards, null, showWindowPreviews && canConfirm, entering ? (byte)0 : (byte)255);
        previewSyncMilliseconds += System.Diagnostics.Stopwatch.GetElapsedTime(syncStarted).TotalMilliseconds; previewSyncCalls++;
        if (closing || !ReferenceEquals(previews, current)) return;
        displayCards = cards.Select(card => card.SourceFraction is null && card.ContentBounds is { } bounds && current.SourceSize(card.Id) is { } size
            ? card with { ContentBounds = OverviewPreviewSession.Fit(size, bounds) } : card).ToArray();
        if (entering) { animationCards = displayCards; AnimateScenePreviews(); }
    }

    private void PreviewHostDestroyed(object? sender, EventArgs e) => ReleasePreviews();

    private void ReleasePreviews()
    {
        previews?.Dispose(); previews = null;
        if (previewHost is not null) previewHost.HandleDestroyed -= PreviewHostDestroyed;
        previewHost = null; previewDestination = 0;
    }

    private void ConfirmSelection()
    {
        if (!canConfirm || model.Confirm() is not { } target) return;
        if (!showWithoutActivation) RhineAudioEngine.Play(RhineAudioCue.Lock);
        ConfirmedTarget = target; DialogResult = DialogResult.OK; Close();
    }

    internal void CancelOverview()
    {
        desiredOpen = false; reversibleClose = false;
        scene?.SetAmbientPortals(false);
        if (!showWithoutActivation) RhineAudioEngine.Play(RhineAudioCue.Back);
        if (overviewShown || showWithoutActivation) Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!closing && !showWithoutActivation && animateEntrance && e.CloseReason == CloseReason.UserClosing && BeginSceneExit()) { e.Cancel = true; return; }
        if (ConfirmedTarget is null && ConfirmedCameraPosition is null && ConfirmedWorkspaceId is null)
        { model.Cancel(); DialogResult = DialogResult.Cancel; }
        closing = true; ReleasePreviews();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closing = true;
            focusFrame?.Dispose(); focusFrame = null;
            ReleasePreviews();
            scene?.Dispose();
            options.Dispose();
            brandIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
        => !OwnedForms.Any(form => form.Visible && form.Modal) && HandleCommand(keys) || base.ProcessCmdKey(ref message, keys);

    internal bool HandleCommand(Keys keys)
    {
        if (keys is Keys.Tab or (Keys.Shift | Keys.Tab)) { ToggleOverview(); return true; }
        if (exiting) return true;
        if (entering && keys is not (Keys.Escape or Keys.Tab or (Keys.Shift | Keys.Tab))) CompleteEntrance();
        switch (keys)
        {
            case Keys.Escape:
                CancelOverview(); return true;
            case Keys.Enter: ConfirmSelection(); return true;
            case Keys.Left: model.MoveSelection(OverviewDirection.Left); break;
            case Keys.Right: model.MoveSelection(OverviewDirection.Right); break;
            case Keys.Up: model.MoveSelection(OverviewDirection.Up); break;
            case Keys.Down: model.MoveSelection(OverviewDirection.Down); break;
            case Keys.Control | Keys.Tab: model.Cycle(1); break;
            case Keys.Control | Keys.Shift | Keys.Tab: model.Cycle(-1); break;
            case Keys.Control | Keys.F: scene?.FocusSearch(true); return true;
            case Keys.PageUp when scene is not null: scene.StepViewport(-1); return true;
            case Keys.PageDown when scene is not null: scene.StepViewport(1); return true;
            case Keys.F5: previews?.RetryFailed(); scene?.EnsureLayout(); break;
            default: return false;
        }
        if (!showWithoutActivation) RhineAudioEngine.Play(RhineAudioCue.Tick);
        RefreshSelection(); return true;
    }
}
