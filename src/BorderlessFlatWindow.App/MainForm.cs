using System.ComponentModel;
using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Ports;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Core;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Presentation.Hosts;
using BorderlessFlatWindow.Presentation.Views;
using BorderlessFlatWindow.Windows;
using BorderlessFlatWindow.Windows.Bookmarks;
using BorderlessFlatWindow.Windows.Preferences;
using BorderlessFlatWindow.Windows.WindowGroups;

namespace BorderlessFlatWindow.App;

internal sealed partial class MainForm : Form
{
    private readonly ITrackedDesktopWindowCatalog catalog;
    private readonly CanvasWorkspace liveWorkspace = new(new SizeD(1280, 720));
    private readonly DesktopSpatialModel spatial;
    private readonly WindowEventBuffer eventBuffer = new();
    private readonly System.Windows.Forms.Timer eventTimer = new() { Interval = 40 };
    private WindowEventListener? listener;
    private readonly bool showWithoutActivation;
    private readonly bool reviewPanel;
    internal bool AllowsOverviewPreparation => !showWithoutActivation && !IsDisposed && !Disposing && pendingManagerTarget is null && !desktopChanges.HasWork;
    internal bool OverviewShowsInTaskbar => reviewPanel;
    protected override bool ShowWithoutActivation => showWithoutActivation;
    internal bool IsTransparentFixture => showWithoutActivation;
    internal bool AllowsCanvasCommands => !nativeOwnerDisabled && !OwnedForms.Any(form => form.Visible && form.Modal);

    private WindowCatalogSnapshot? snapshot;
    private NotifyIcon? tray;
    private readonly Icon brandIcon = BrandIcon.Load(32);
    private readonly Icon trayIcon = BrandIcon.LoadTray(Math.Max(16, SystemInformation.SmallIconSize.Width));
    private ContextMenuStrip? trayMenu;
    private bool exitRequested;
    private readonly DisplayController displays;
    private readonly RecoveryController recovery;
    private readonly ManagedCanvasControl management;
    private readonly BookmarkLibrary bookmarks;
    private readonly PreferencesSession preferences;
    private readonly bool startupSettingsValid;
    private readonly TerminalSceneHost terminalHost;

    private bool showExcludedWindows;
    private string catalogSummaryText = "";
    private IReadOnlyList<TerminalWindowEntry> presentedWindowRows = [];
    private IReadOnlyList<InspectedWindow>? presentedCatalogEntries;
    private bool presentedExcluded;
    private string liveStatusText = "";
    private string bookmarkQueryText = "";
    private string bookmarkStatusText = "";
    private bool syncingTerminal;
    private bool liveMapDirty;

    internal MainForm(ITrackedDesktopWindowCatalog catalog, bool showWithoutActivation = false, string? journalPath = null, string? bookmarksPath = null,
        bool reviewPanel = false, string? settingsPath = null, string? initialFixedShortcut = null, string? windowGroupsPath = null,
        IDesktopDisplayCatalog? displayCatalog = null)
    {
        this.initialFixedShortcut = initialFixedShortcut;
        this.reviewPanel = reviewPanel;
        this.catalog = catalog;
        this.showWithoutActivation = showWithoutActivation;

        var tilingPath = showWithoutActivation && settingsPath is null ? null : JsonTilingStore.PathForSettings(settingsPath);
        if (!showWithoutActivation || settingsPath is not null || windowGroupsPath is not null)
            JsonPreferencesStore.EnsureSeparateDataFiles(settingsPath ?? JsonPreferencesStore.DefaultPath,
                journalPath ?? BorderlessFlatWindow.Windows.Recovery.JsonRecoveryJournalStore.DefaultPath, bookmarksPath ?? JsonBookmarkStore.DefaultPath,
                windowGroupsPath ?? JsonWindowGroupStore.DefaultPath, tilingPath ?? JsonTilingStore.DefaultPath);

        Text = ProductBrand.Name;
        ClientSize = showWithoutActivation ? new Size(1080, 720) : new Size(980, 680);
        MinimumSize = showWithoutActivation ? new Size(760, 520) : new Size(420, 540);
        StartPosition = FormStartPosition.CenterScreen;
        Font = RhineGdiPrimitives.CreatePrimaryFont(10);
        BackColor = RhineTheme.Current.CanvasBackdropSolid;
        ForeColor = RhineTheme.Current.InkPrimary;
        KeyPreview = true;
        Icon = brandIcon;

        spatial = new(liveWorkspace, new PixelRect(0, 0, 1280, 720));
        eventTimer.Tick += (_, _) => FlushEvents();

        preferences = new(() => showWithoutActivation && settingsPath is null
            ? new EphemeralPreferencesStore()
            : new JsonPreferencesStore(settingsPath ?? JsonPreferencesStore.DefaultPath));
        startupSettingsValid = preferences.Reload();
        followWallpaper = preferences.Current.FollowWallpaper;

        bookmarks = new(() => new JsonBookmarkStore(bookmarksPath ?? JsonBookmarkStore.DefaultPath));
        bookmarks.Reload();
        bookmarkStatusText = bookmarks.Message;

        management = new(catalog, journalPath, bookmarks, preferences, tilingPath,
            showWithoutActivation ? windowGroupsPath : windowGroupsPath ?? JsonWindowGroupStore.DefaultPath);
        management.DisplayRecheckRequested += () => QueueDesktopChange(BorderlessFlatWindow.Application.Management.DesktopLifecycleSignal.DisplayChanged);
        management.StatusChanged += UpdateCameraStatus;
        management.ShortcutMenuChanged += ApplyShortcutMenu;
        management.RecoveryRequested += () => RequestManager(ManagerTarget.Recovery);
        management.FirstCanvasStarted += () => TriggerAuthorizationPrologue("CANVAS LOCK // SPATIAL SESSION AUTHORIZED", isColdStart: false);

        displays = new(displayCatalog ?? new DesktopDisplayCatalog(), layout =>
        {
            management.SetDisplay(layout);
            monitorDpi = layout.Monitors.ToDictionary(m => m.DeviceName, m => m.EffectiveDpi ?? (uint)DeviceDpi, StringComparer.OrdinalIgnoreCase);
            liveWorkspace.SetViewportSize(layout.CanvasWorkArea.Size);
            spatial.WorkArea = layout.CanvasWorkArea;
            if (snapshot is not null) UpdateLiveMap();
            UpdateCameraStatus();
        });
        displays.ReadFailed += management.InvalidateDisplay;
        displayRefreshRetry.Tick += (_, _) => RetryDisplayRefresh();

        recovery = new(journalPath);
        recovery.StateChanged += RecoveryStateChanged;
        recovery.RecoveryCompleted += management.ExternalRecoveryCompleted;

        terminalHost = new(BuildTerminalActions(), synthetic: showWithoutActivation) { Dock = DockStyle.Fill };
        terminalHost.LiveRadar.WindowClicked += id => { liveWorkspace.FocusWindow(id); terminalHost.LiveRadar.InvalidateVisual(); };

        Controls.Add(terminalHost);
        Controls.Add(management);

        if (!showWithoutActivation) ConfigurePopup();
        VisibleChanged += (_, _) => PresentDiagnostics();
        Resize += (_, _) => { if (WindowState != FormWindowState.Minimized) PresentDiagnostics(); };
        RhineTheme.Changed += OnRhineThemeChanged;

        UpdateCameraStatus();
        displays.RefreshDisplays();
        recovery.RefreshJournal();
        if (recovery.RequiresAttention && !showWithoutActivation) terminalHost.SwitchSection(TerminalSection.Recovery);
        SyncTerminalState();
    }

    private TerminalActions BuildTerminalActions() => new()
    {
        ToggleStartPause = () => management.ToggleStartOrPause(),
        OpenOverview = () => management.ShowOverview(),
        OpenArrangement = () => management.TriggerArrangementMenu(),
        OpenLayoutEditor = () => management.TriggerToggleTiling(),
        ToggleTouchNavigation = () => management.ToggleTouchNavigation(),
        OpenNavigationSettings = () => management.ShowNavigationSettings(),
        ShowInputReport = () => management.ShowRuntimeInformation(),
        SetPagingMode = paging => { management.SetCompositionPaging(paging); SyncTerminalState(); },
        ToggleCandidate = (id, checkedVal) => management.ToggleCandidate(id, checkedVal),
        SelectCandidate = id => management.SelectCandidate(id),
        FitManagedMap = () => management.TriggerFitMap(),
        FitLiveMap = () => terminalHost.LiveRadar.InvalidateVisual(),
        SetShowExcluded = val => { showExcludedWindows = val; RenderSnapshot(); SyncTerminalState(); },
        RefreshCatalog = RefreshCatalog,
        RefreshDisplays = () => { displays.RefreshDisplays(); SyncTerminalState(); },
        BookmarkQueryChanged = q => { bookmarkQueryText = q; SyncTerminalState(); },
        AddBookmark = name =>
        {
            management.EndNavigationForEditing();
            var added = bookmarks.Add(name, management.BookmarkPosition);
            bookmarkStatusText = bookmarks.Message;
            SyncTerminalState(added?.Id);
        },
        SaveWorkspace = (name, id) =>
        {
            if (!bookmarks.CanWrite || !management.CanCaptureWorkspace) return;
            management.EndNavigationForEditing();
            management.WorkspaceCommands().Save(this, name, management.BookmarkPosition, id);
            bookmarkStatusText = bookmarks.Message;
            SyncTerminalState(id);
        },
        EditWorkspace = id =>
        {
            if (!bookmarks.Collection.Items.Any(b => b.Id == id)) return;
            management.EndNavigationForEditing();
            using var editor = management.WorkspaceCommands().MemberEditor(id);
            editor.ShowDialog(this);
            bookmarkStatusText = bookmarks.Message;
            SyncTerminalState(id);
        },
        RenameBookmark = (id, name) =>
        {
            management.EndNavigationForEditing();
            bookmarks.Rename(id, name);
            bookmarkStatusText = bookmarks.Message;
            SyncTerminalState(id);
        },
        RemoveBookmark = id =>
        {
            management.EndNavigationForEditing();
            bookmarks.Remove(id);
            bookmarkStatusText = bookmarks.Message;
            SyncTerminalState();
        },
        JumpBookmark = id =>
        {
            if (!management.CanJumpToBookmark) return;
            management.EndNavigationForEditing();
            bookmarkStatusText = management.GoToBookmark(id);
            SyncTerminalState(id);
        },
        ReloadBookmarks = () =>
        {
            management.EndNavigationForEditing();
            bookmarks.Reload();
            bookmarkStatusText = bookmarks.Message;
            SyncTerminalState();
        },
        BackupResetBookmarks = () =>
        {
            management.EndNavigationForEditing();
            bookmarks.BackupAndReset();
            bookmarkStatusText = bookmarks.Message;
            SyncTerminalState();
        },
        RefreshRecovery = () => { recovery.RefreshJournal(); SyncTerminalState(); },
        RunRecovery = () => _ = recovery.RecoverAsync(),
        SetThemePreference = pref => management.SetThemePreference(pref),
        SetTransitionStyle = style => { management.SetTransitionStyle(style); SyncTerminalState(); },
        SetShowPrologue = val => { management.SetShowPrologue(val); SyncTerminalState(); },
        SetWallpaperPortals = val => { management.SetWallpaperPortals(val); SyncTerminalState(); },
        SetSoundEnabled = val => { management.SetSoundEnabled(val); SyncTerminalState(); },
        SetSoundVolume = vol => { management.SetSoundVolume(vol); SyncTerminalState(); },
        ReplayPrologue = () => TriggerAuthorizationPrologue("MANUAL REPLAY // SPATIAL TERMINAL ACCESS", isColdStart: false, force: true),
        SetAnimateOverview = val => management.SetAnimateOverview(val),
        SetAutomaticAdmission = val => management.SetAutomaticAdmission(val),
        SetShortcutMenu = val => management.SetShortcutMenu(val),
        ReloadPreferences = () => management.ReloadPreferencesCommand(),
        SavePreferences = () => management.SavePreferencesCommand(),
        CollapseToTray = Hide,
        NavigationChanged = (section, subView) =>
        {
            if (section == TerminalSection.Diagnostics && subView == DiagnosticsSubView.Bookmarks)
                management.EndNavigationForEditing();
            PresentDiagnostics();
            SyncTerminalState();
        }
    };

    private void OnRhineThemeChanged()
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired) { try { BeginInvoke(OnRhineThemeChanged); } catch (InvalidOperationException) { } return; }
        var p = RhineTheme.Current;
        BackColor = p.CanvasBackdropSolid;
        ForeColor = p.InkPrimary;
        management.RefreshMenus();
        if (trayMenu is not null) RhineMenuRenderer.Style(trayMenu);
        SyncTerminalState();
    }

    private bool IsTerminalSurfaceVisible => Visible && WindowState != FormWindowState.Minimized;

    private bool IsWindowsCatalogVisible =>
        IsTerminalSurfaceVisible && terminalHost.CurrentSection == TerminalSection.Diagnostics
        && terminalHost.CurrentDiagnosticsSubView == DiagnosticsSubView.Windows;

    private bool IsLiveMapVisible =>
        IsTerminalSurfaceVisible && terminalHost.CurrentSection == TerminalSection.Diagnostics
        && terminalHost.CurrentDiagnosticsSubView == DiagnosticsSubView.LiveMap;

    private void SyncTerminalState(Guid? selectBookmarkId = null)
    {
        if (IsDisposed || Disposing || syncingTerminal) return;
        syncingTerminal = true;
        try
        {
            var matchedBookmarks = bookmarks.Collection.Search(bookmarkQueryText)
                .Select(b => new TerminalBookmarkEntry(b.Id, b.Name, $"({b.CameraPosition.X:G12}, {b.CameraPosition.Y:G12})", b.Id.ToString("N")[..8], b.Layout?.Windows.Count))
                .ToArray();
            var pos = management.BookmarkPosition;
            var diag = management.Diagnostics();

            var next = new TerminalState
            {
                IsRunning = diag.Running,
                CanStart = management.CanStartCanvas,
                CanPause = management.CanPauseCanvas,
                CanOverview = management.CanOverviewAction,
                CanUsePanelCommands = management.CanUsePanelCommands,
                PrimaryButtonText = management.PrimaryActionText,
                PrimaryButtonAccessibleName = management.PrimaryActionAccessibleName,
                IsRecoveryAttention = recovery.RequiresAttention,
                IsRecoveryRunning = recovery.IsRunning,
                CanRecover = recovery.CanRecover,
                CanRefreshRecovery = !recovery.IsRunning,
                CameraStatusText = $"{TrayState.Caption}  ·  CAM ({diag.Camera.X:0}, {diag.Camera.Y:0})",
                NoticeText = management.NoticeText,
                OverviewShortcutText = management.OverviewShortcutStatusText,
                NavigationStatusText = management.NavigationStatusText,
                InputTelemetryText = IsTerminalSurfaceVisible && terminalHost.CurrentSection == TerminalSection.Settings
                    ? management.CaptureRuntimeInformation() : "",
                ManagedWorkspace = management.ManagedWorkspace,
                ManagedActiveWindowId = management.ManagedActiveWindowId,
                ManagedViewports = management.ManagedViewports,
                Candidates = management.CandidateEntries,
                LiveWorkspace = liveWorkspace,
                LiveViewports = displays.Rows.Count > 0 ? [] : [],
                LiveStatusText = liveStatusText,
                ShowExcluded = showExcludedWindows,
                CatalogSummary = catalogSummaryText,
                Windows = presentedWindowRows,
                DisplaySummary = displays.Summary,
                DisplayFailure = displays.Failure,
                Displays = displays.Rows,
                RecoveryJournalPath = recovery.JournalPath,
                RecoverySummary = recovery.Summary,
                BookmarkPositionText = $"({pos.X:G12}, {pos.Y:G12})",
                BookmarkStatusText = string.IsNullOrEmpty(bookmarkStatusText) ? bookmarks.Message : bookmarkStatusText,
                BookmarkCanWrite = bookmarks.CanWrite,
                BookmarkCanJump = management.CanJumpToBookmark,
                WorkspaceCanCapture = management.CanCaptureWorkspace,
                BookmarkCanBackupReset = bookmarks.CanBackupAndReset,
                Bookmarks = matchedBookmarks,
                ThemePreference = management.CurrentThemePreference,
                TransitionStyle = management.TransitionStyle,
                ShowPrologue = management.ShowPrologueChecked,
                WallpaperPortals = management.WallpaperPortalsChecked,
                SoundEnabled = management.SoundEnabledChecked,
                SoundVolume = management.SoundVolumeValue,
                AnimateOverview = management.OverviewAnimationChecked,
                AutomaticAdmission = management.AutomaticAdmissionChecked,
                ShortcutMenu = management.ShortcutContextChecked,
                IsPagingMode = management.IsPagingMode,
                PreferencesWarning = management.PreferencesWarningText,
                ShowCollapseButton = !showWithoutActivation
            };

            terminalHost.UpdateState(next);
            if (selectBookmarkId is { } bmId) terminalHost.BookmarksGrid.SelectByTag(bmId, notify: false);
        }
        finally { syncingTerminal = false; }
    }

    private void UpdateCameraStatus()
    {
        if (IsDisposed || Disposing) return;
        if (tray is not null && management.CanUsePanelCommands && lastRecoveryStatus != management.SessionStatus)
        {
            lastRecoveryStatus = management.SessionStatus;
            if (management.SessionStatus != CanvasSessionStatus.Running) recovery.RefreshJournal();
        }
        UpdateTrayState();
        ScheduleDesktopChange();
        TryScheduleManagerAction();
        ScheduleFixedShortcut();
        SyncTerminalState();
    }

    private void RefreshCatalog()
    {
        try
        {
            snapshot = catalog.Inspect();
            UpdateLiveMap();
            RenderSnapshot();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            catalogSummaryText = $"读取失败；保留上次结果：{exception.Message}";
            liveStatusText = catalogSummaryText;
            SyncTerminalState();
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!showWithoutActivation)
        {
            InitializeTray(); StartPopupServices();
            try
            {
                if (OverviewRuntimeOptions.UseNative) BorderlessFlatWindow.Presentation.SpatialOverviewView.WarmUp();
                else BorderlessFlatWindow.Presentation.SpatialOverviewScene.WarmUp();
            }
            catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException) { }
            management.InitializeGlobalInput();
        }
        try
        {
            listener = new();
            listener.EventReceived += change =>
            {
                if (desktopLifecycleStopped || IsDisposed || Disposing) return;
                eventBuffer.Add(change);
                management.RecordWindowChange(change);
                if (!eventTimer.Enabled) eventTimer.Start();
            };
            RefreshCatalog();
        }
        catch (Win32Exception exception) { liveStatusText = $"事件监听未启动：{exception.Message}；可手动检查。"; SyncTerminalState(); }
        if (!showWithoutActivation)
        {
            StartShortcutCommands();
            TriggerAuthorizationPrologue("STARTUP // DESKTOP TERMINAL ACCESS", isColdStart: true);
            if (startupSettingsValid && listener is not null) management.StartOnLaunch();
        }
    }

    private AuthorizationPrologueOverlay? activePrologue;
    private long lastPrologueAt;

    private void TriggerAuthorizationPrologue(string modeLabel, bool isColdStart, bool force = false)
    {
        if (IsDisposed || Disposing || showWithoutActivation) return;
        if (!force && (!management.ShowPrologueChecked || !management.OverviewAnimationChecked)) return;
        if (!force && !isColdStart && lastPrologueAt != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(lastPrologueAt).TotalMilliseconds < 1800) return;

        lastPrologueAt = System.Diagnostics.Stopwatch.GetTimestamp();
        if (activePrologue is { IsDisposed: false } old)
        {
            old.Close();
            old.Dispose();
        }
        var screen = Screen.FromControl(this);
        var overlay = new AuthorizationPrologueOverlay();
        overlay.FormClosed += (_, _) => { if (ReferenceEquals(activePrologue, overlay)) activePrologue = null; };
        activePrologue = overlay;
        overlay.Present(screen.WorkingArea, DeviceDpi, modeLabel, management.SoundEnabledChecked);
    }

    private void FlushEvents()
    {
        if (management.DesktopTransitionPending || management.IsOverviewTransitioning) return;
        eventTimer.Stop();
        try
        {
            snapshot = eventBuffer.Drain(catalog);
            if (IsDisposed) return;
            UpdateLiveMap();
            RenderSnapshot();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        { liveStatusText = $"事件更新失败：{exception.Message}；保留地图，可重新检查桌面。"; SyncTerminalState(); }
    }

    private void UpdateLiveMap()
    {
        if (snapshot is null) return;
        management.Observe(snapshot, WindowEventListener.ForegroundWindow);
        liveMapDirty = true;
        PresentLiveMap();
    }

    private void PresentDiagnostics() { PresentLiveMap(); RenderSnapshot(); }

    private void PresentLiveMap()
    {
        if (!liveMapDirty || snapshot is null || !IsLiveMapVisible) return;
        spatial.Synchronize(snapshot, WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow);
        terminalHost.LiveRadar.ActiveWindowId = spatial.ActiveWindowId;
        terminalHost.LiveRadar.InvalidateVisual();
        liveStatusText = $"真实窗口 {liveWorkspace.Windows.Count} · {(listener?.IsRunning == true ? "WinEvent 实时监听" : "手动快照")} · {snapshot.CapturedAt.ToLocalTime():HH:mm:ss} · 金框标记前台窗口";
        liveMapDirty = false;
        SyncTerminalState();
    }

    private void RenderSnapshot()
    {
        if (snapshot is null || !IsWindowsCatalogVisible) return;
        catalogSummaryText = $"可纳入 {snapshot.Entries.Count(entry => entry.Admission.IsAdmitted)} / 扫描 {snapshot.Entries.Count} · {snapshot.CapturedAt.ToLocalTime():HH:mm:ss}";
        if (presentedCatalogEntries is not null && presentedExcluded == showExcludedWindows && presentedCatalogEntries.SequenceEqual(snapshot.Entries))
            return;

        presentedWindowRows = snapshot.Entries.Where(entry => showExcludedWindows || entry.Admission.IsAdmitted)
            .OrderByDescending(entry => entry.Admission.IsAdmitted)
            .ThenByDescending(entry => entry.Observation.IsVisible)
            .Select(entry =>
            {
                var window = entry.Observation;
                var title = string.IsNullOrEmpty(window.Title) ? "（无标题）" : window.Title;
                var statusText = entry.Admission.Description;
                var boundsText = window.Bounds is { } b
                    ? $"PID {window.ProcessId} · ({b.Position.X:0},{b.Position.Y:0}) {b.Size.Width:0}×{b.Size.Height:0}"
                    : $"PID {window.ProcessId}";
                return new TerminalWindowEntry(entry.Id ?? Guid.Empty, title, statusText, boundsText, !entry.Admission.IsAdmitted, entry.Admission.IsAdmitted ? 1 : 0);
            }).ToArray();

        presentedCatalogEntries = snapshot.Entries;
        presentedExcluded = showExcludedWindows;
        SyncTerminalState();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            RhineTheme.Changed -= OnRhineThemeChanged;
            if (activePrologue is { IsDisposed: false } p) { p.Close(); p.Dispose(); activePrologue = null; }
            BorderlessFlatWindow.Presentation.Audio.RhineAudioEngine.DisposeAll();
            StopDesktopLifecycle();
            StopShortcutCommands();
            eventTimer.Dispose();
            StopPopupServices();
            listener?.Dispose();
            listener = null;
            if (recovery is not null)
            {
                recovery.MarkDisposed();
                recovery.StateChanged -= RecoveryStateChanged;
                recovery.RecoveryCompleted -= management.ExternalRecoveryCompleted;
            }
            pendingManagerTarget = null;
            if (tray is not null) { tray.Visible = false; tray.Dispose(); tray = null; }
            trayMenu?.Dispose(); trayMenu = null;
            trayIcon.Dispose(); brandIcon.Dispose();
            bookmarks?.Dispose();
            preferences?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (management is not null && IsHandleCreated && !IsDisposed) HandleDesktopMessage(ref message);
        if (message.Msg == 0x031E && popupServices && !IsDisposed && !Disposing)
            RefreshPopupBackdrop();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (OwnedForms.Any(form => form.Modal && !form.IsDisposed)) return base.ProcessCmdKey(ref msg, keyData);
        if (management.HasOverview) return management.ProcessOverviewKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
        if (terminalHost.CurrentSection == TerminalSection.Home && management.ProcessNavigationKey(keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    internal void PresentOverview(SpatialOverviewForm overview, Action completed) => PresentOverview(new FormOverviewPresenter(overview), completed);

    internal void PresentOverview(IOverviewPresenter overview, Action completed)
    {
        overview.ShowInTaskbar = reviewPanel;
        var wasVisible = Visible;
        var restored = false;
        void Restore()
        {
            if (restored) return; restored = true;
            try
            {
                if (!IsDisposed && !Disposing && (showWithoutActivation || reviewPanel))
                {
                    if (wasVisible) Show(); else Hide();
                }
            }
            finally { completed(); }
        }
        overview.Closed += (_, _) => Restore();
        try
        {
            if (!overview.WantsPresentation) { Restore(); return; }
            var hiding = System.Diagnostics.Stopwatch.GetTimestamp();
            double? flushMs = null;
            if (!showWithoutActivation)
            {
                Hide();
                if (wasVisible && overview.RequiresDesktopSnapshot)
                {
                    var flushing = System.Diagnostics.Stopwatch.GetTimestamp(); FrostedBackdrop.FlushPresentation();
                    flushMs = System.Diagnostics.Stopwatch.GetElapsedTime(flushing).TotalMilliseconds;
                }
            }
            var hideMs = System.Diagnostics.Stopwatch.GetElapsedTime(hiding).TotalMilliseconds;
            overview.PreparePresentation();
            if (!overview.WantsPresentation) { Restore(); return; }
            var showing = System.Diagnostics.Stopwatch.GetTimestamp();
            overview.Show(!showWithoutActivation);
            overview.SetHostTimings(hideMs, System.Diagnostics.Stopwatch.GetElapsedTime(showing).TotalMilliseconds, flushMs);
        }
        catch { Restore(); throw; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && (recovery.IsRunning || OwnedForms.Any(form => form.Visible && form.Modal)))
        { e.Cancel = true; return; }
        if (e.CloseReason == CloseReason.UserClosing && management.HasOverview)
        { e.Cancel = true; management.CancelOverview(); return; }
        if (!showWithoutActivation && !exitRequested && e.CloseReason == CloseReason.UserClosing && tray is not null)
        { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!showWithoutActivation && WindowState == FormWindowState.Minimized && tray is not null && management?.HasOverview != true) Hide();
    }
}
