using System.ComponentModel;
using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Application.Ports;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Windows;
using BorderlessFlatWindow.Windows.Recovery;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl : Control
{
    private readonly ITrackedDesktopWindowCatalog catalog;
    private readonly string journalPath;
    private readonly BookmarkLibrary bookmarks;
    private readonly ContextMenuStrip moreMenu = new();
    private readonly ToolStripMenuItem appearanceMenu = new("外观");
    private readonly ToolStripMenuItem localSettingsMenu = new("本地设置");
    private readonly ToolStripMenuItem wallpaperColors = new("跟随系统与壁纸设置") { Checked = true, CheckOnClick = true };
    private readonly ToolStripMenuItem overviewAnimation = new("界面与镜头动画") { Checked = true, CheckOnClick = true };
    private readonly ToolStripMenuItem shortcutContext = new("软件快捷方式右键入口") { Checked = true, CheckOnClick = true };
    internal event Action<bool>? ShortcutMenuChanged;
    private Guid? lastFocusedWindow;
    private readonly System.Windows.Forms.Timer verify = new() { Interval = 40 };
    private readonly System.Windows.Forms.Timer navigationTimer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer inputHealthTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer feedbackTimer = new() { Interval = 900 };
    private readonly System.Windows.Forms.Timer launchTimer = new() { Interval = 100 };
    private readonly CanvasLaunchCoordinator launch = new();
    private GlobalNavigationInput? globalInput;
    private NavigationGestureSession? gestures;
    private NavigationHud? hud;
    private CrosshairOverlay? crosshairOverlay;
    private FocusLockOverlay? focusLock;
    private PixelRect[] configuredPointerScreens = [];
    private GlobalNavigationState? navigationState;
    private bool? inputAvailable;
    private NavigationInputOptions inputOptions = new();
    private int canvasDragButtons;
    private IOverviewPresenter? overview;
    private WindowCatalogSnapshot? lastSnapshot;
    private bool overviewRequested, overviewScheduled, openingOverview, openingCloseRequested;
    private long overviewInputSession;
    private long overviewRequestTimestamp, overviewReceivedTimestamp;
    private ManagedCanvasSession? session;
    private DisplayLayout? layout;
    private bool reading;
    private string? notice;
    private string navigationStatusText = "";
    private string overviewShortcutStatusText = "Ctrl+Alt+O 打开空间总览；快捷键不可用时使用按钮。";

    private sealed record Candidate(Guid Id, string Label, bool Supported, bool Managed)
    {
        public override string ToString() => Label;
    }
    private Candidate[] candidateModels = [];

    internal bool HasOverview => overview is not null;
    internal bool IsOverviewTransitioning => overview?.IsTransitioning == true;
    internal bool HasOverviewWork => overview is not null || overviewRequested || openingOverview || preparingOverviewHost;

    private CanvasInteractionState InteractionState => new(reading, session?.IsBusy == true, editingArrangement || editingSettings,
        desktopTransitionPending, FindForm() is MainForm { AllowsCanvasCommands: false }, panelActionPending,
        externalRecoveryRunning, recoveryAttention, layout?.SupportsCanvas == true);

    internal bool CanUsePanelCommands => InteractionState.CanUsePanelCommands && !WorkspaceRestoring && !workspaceStarting && !workspaceOperation;
    private bool GlobalInputBlocked => InteractionState.GlobalInputBlocked || WorkspaceRestoring || workspaceStarting || workspaceOperation;
    private bool CanCaptureGlobalInput => InteractionState.CanCaptureInput(session?.IsRunning == true) && !WorkspaceRestoring && !workspaceStarting && !workspaceOperation;
    internal bool CanApplyDesktopTransition => InteractionState.CanApplyDesktopTransition(HasOverviewWork);
    internal bool DesktopTransitionPending => desktopTransitionPending;
    internal bool CanStartForLifecycleCheck => CanStartCanvas && !recoveryAttention;
    private bool desktopTransitionPending;
    internal event Action? DisplayRecheckRequested;
    private string? displayFailure;
    private string? environmentWarning;
    internal CanvasSessionStatus SessionStatus => session?.Status ?? CanvasSessionStatus.Idle;
    private bool panelActionPending, externalRecoveryRunning, recoveryAttention;

    internal string PrimaryActionText { get; private set; } = "开始画布";
    internal string PrimaryActionAccessibleName { get; private set; } = "开始画布";
    internal bool CanStartCanvas { get; private set; } = true;
    internal bool CanPauseCanvas { get; private set; }
    internal bool CanOverviewAction => CanUsePanelCommands && session?.IsRunning == true && !HasOverviewWork;
    internal string NoticeText { get; private set; } = "开始后接管所有可用窗口 · 便签保持独立";
    internal string OverviewShortcutStatusText => overviewShortcutStatusText;
    internal string NavigationStatusText => navigationStatusText;
    internal string PreferencesWarningText => preferences.Warning ?? "";
    internal CanvasWorkspace? ManagedWorkspace => session?.Workspace;
    internal Guid? ManagedActiveWindowId => session?.ActiveWindowId;
    internal RectD[] ManagedViewports => layout is null ? []
        : layout.Monitors.Select(m => new RectD(new(m.WorkArea.Left, m.WorkArea.Top), new(m.WorkArea.Width, m.WorkArea.Height))).ToArray();

    internal event Action? StatusChanged;
    internal event Action? RecoveryRequested;
    internal event Action? FirstCanvasStarted;
    private bool firstCanvasStartedNotified;
    internal PointD BookmarkPosition => session?.Workspace.Camera.Position ?? PointD.Zero;
    internal bool CanJumpToBookmark => session?.IsRunning == true && !reading && !session.IsBusy && overview is null && !desktopTransitionPending && layout is not null;

    internal ManagedCanvasControl(ITrackedDesktopWindowCatalog catalog, string? journalPath, BookmarkLibrary bookmarks, PreferencesSession preferences,
        string? tilingPath = null, string? savedGroupPath = null)
    {
        this.preferences = preferences;
        this.bookmarks = bookmarks;
        this.savedGroupPath = savedGroupPath;
        this.catalog = catalog;
        this.journalPath = journalPath ?? JsonRecoveryJournalStore.DefaultPath;
        SetStyle(ControlStyles.Selectable, false);
        Size = Size.Empty;
        Location = new(-16, -16);

        InitializeAdmissionControls();
        var navigation = new ToolStripMenuItem("视角");
        navigation.DropDownItems.Add(KeyMenu("返回原点", () => preferredBindings.Home, (_, _) => ActOnPointerDisplay(() => session?.Home(DateTimeOffset.UtcNow))));
        navigation.DropDownItems.Add(KeyMenu("上一视角", () => preferredBindings.Back, (_, _) => ActOnPointerDisplay(() => session?.Back(DateTimeOffset.UtcNow))));
        navigation.DropDownItems.Add(KeyMenu("触控导航 · 两指滚动", () => preferredBindings.Touch, (_, _) => ToggleTouchNavigation()));
        navigation.DropDownItems.Add(KeyMenu("准星模式", () => preferredBindings.Crosshair, (_, _) => globalInput?.ToggleCrosshair(afterMenu: true)));
        RhineMenuRenderer.Style(navigation.DropDown);
        moreMenu.Items.Add(navigation);
        InitializeArrangementMenu();
        InitializeComposition(tilingPath);
        moreMenu.Items.Add(KeyMenu("固定当前窗口", () => preferredBindings.Pin, (_, _) => ToggleFocusedPin()));
        moreMenu.Items.Add("刷新窗口", null, (_, _) => RefreshCandidates());
        moreMenu.Items.Add(new ToolStripSeparator());
        moreMenu.Items.Add("导航与键位设置…", null, (_, _) => ShowNavigationSettings());
        moreMenu.Items.Add("恢复中心", null, (_, _) => RecoveryRequested?.Invoke());

        var appearance = appearanceMenu;
        appearance.DropDownItems.Add(wallpaperColors);
        appearance.DropDownItems.Add(overviewAnimation);
        RhineMenuRenderer.Style(appearance.DropDown);
        moreMenu.Items.Add(appearance);
        InitializePreferences();
        moreMenu.Items.Add(shortcutContext);
        moreMenu.Items.Add("输入状态…", null, (_, _) => ShowRuntimeInformation());
        RhineMenuRenderer.Style(moreMenu);

        verify.Tick += (_, _) => VerifyPending();
        nativeDragTimer.Tick += (_, _) => PresentDragOutline();
        navigationTimer.Tick += (_, _) => NavigationFrame();
        inputHealthTimer.Tick += (_, _) => MaintainInputHealth();
        feedbackTimer.Tick += (_, _) => UpdateNavigationFeedback();
        launchTimer.Tick += (_, _) => ContinueLaunchStart(globalInput is not null);
        preparationTimer.Tick += (_, _) => PrepareOverviewWhileIdle();
        InitializeFixedLaunchTimer();
        InitializeWorkspaceRestore();
    }

    internal void CancelOverview()
    {
        InvalidateOverviewPreparation(); overviewRequested = false;
        if (openingOverview) openingCloseRequested = true;
        if (overview is not null) overview.CancelOverview();
        else if (!openingOverview) globalInput?.EndOverview(overviewInputSession);
    }

    internal void SetPanelActionPending(bool pending)
    { panelActionPending = pending; if (pending) { EndNavigationForEditing(); CancelOverview(); } RefreshState(); }

    internal void SetDesktopTransitionPending(bool pending)
    {
        if (desktopTransitionPending == pending) return;
        desktopTransitionPending = pending;
        if (pending) { CancelWorkspaceRestore(); EndNavigationForEditing(); gestures?.Cancel(); verify.Stop(); CancelOverview(); }
        RefreshState();
    }

    internal void InvalidateDisplay(string reason)
    {
        layout = null; displayFailure = reason; Pause(reason);
        if (session?.IsRunning == true) DisplayRecheckRequested?.Invoke();
    }

    internal void ReportEnvironmentWarning(string warning) { environmentWarning = warning; RefreshState(); }
    internal void ClearEnvironmentWarning(string warning) { if (environmentWarning == warning) environmentWarning = null; RefreshState(); }

    internal void HostInteractionChanged()
    {
        if (IsDisposed || Disposing) return;
        if (FindForm() is MainForm { AllowsCanvasCommands: false }) { EndNavigationForEditing(); session?.StopCameraTransition(); }
        RefreshState();
    }

    internal void SetExternalRecoveryRunning(bool running)
    { if (externalRecoveryRunning == running) return; if (running) CancelWorkspaceRestore(); externalRecoveryRunning = running; RefreshState(); }

    internal void SetRecoveryAttention(bool attention)
    {
        attention &= session?.IsRunning != true;
        if (recoveryAttention == attention) return;
        recoveryAttention = attention;
        RefreshState();
    }

    internal void ExternalRecoveryCompleted(RecoveryReport report)
    { session?.RecheckAfterExternalRecovery(report); RefreshState(); }

    internal bool ProcessOverviewKey(Keys keys) => overview?.HandleCommand(keys) == true;

    internal void ToggleStartOrPause()
    {
        if (session?.IsRunning == true) Pause();
        else if (recoveryAttention) RecoveryRequested?.Invoke();
        else Begin();
    }

    internal void TriggerArrangementMenu() => ActOnPointerDisplay(ShowCompositionMenu);
    internal void TriggerToggleTiling() => ActOnPointerDisplay(ToggleCurrentTiling);
    internal void TriggerFitMap() => StatusChanged?.Invoke();

    internal void InitializeGlobalInput()
    {
        if (globalInput is not null) return;
        try
        {
            globalInput = new(CreateInputWake(), inputOptions, keyBindings: preferredBindings);
            inputHealthTimer.Start();
            ConfigurePointerScreens();
            NavigationFrame();
        }
        catch (Exception exception) when (Expected(exception)) { navigationStatusText = $"导航不可用：{exception.Message}"; }
    }

    private long deliveredInputWakes;
    private long lastNavigationFeedback;
    private Action CreateInputWake()
    {
        // The manager can start without an explicit child HWND.
        // Its top-level owner already exists in OnShown and survives view changes.
        var owner = (Control?)FindForm() ?? this;
        return () => owner.BeginInvoke(() =>
        {
            if (IsDisposed || Disposing) return;
            globalInput?.AcknowledgeUiWake();
            deliveredInputWakes++; navigationTimer.Start();
        });
    }

    private void NavigationFrame()
    {
        if (IsDisposed) return;
        if (workspaceStarting || workspaceOperation || WorkspaceRestoring)
        {
            globalInput?.Heartbeat();
            var fault = globalInput?.Drain().Any(e => e.Input.Kind == NavigationInputKind.Fault) == true;
            touchInputs.Clear(); gestures?.Cancel(); navigationTimer.Stop();
            if (fault) Pause("工作区复原期间输入异常，已暂停恢复。");
            return;
        }
        if (IsOverviewTransitioning)
        {
            globalInput?.Heartbeat();
            foreach (var queued in globalInput?.Drain() ?? [])
            {
                if (queued.Input.Kind == NavigationInputKind.Overview) RequestOverview(queued.CapturedTimestamp);
                else if (queued.Input.Kind == NavigationInputKind.Fault) { Pause(InputFaultPauseReason); break; }
            }
            return;
        }
        if (reading || session is { IsBusy: true } or { AwaitingMixedDpiMove: true }) { globalInput?.Heartbeat(); return; }
        if (touchInputOverflow) { CloseTouchNavigation(discard: true, refresh: false); Pause("触控输入积压，已暂停并恢复窗口。"); return; }
        var runtimeBefore = NavigationRuntimeState();
        IReadOnlyList<TimedNavigationInput> events = globalInput?.Drain() ?? [];
        if (touchInputs.Count > 0) events = events.Concat(touchInputs).ToArray();
        touchInputs.Clear();
        if (events.Count != 0) lastCanvasInput = System.Diagnostics.Stopwatch.GetTimestamp();
        navigationState = globalInput?.State;
        if (touchNavigation is null && navigationState is { Crosshair: true, CrosshairCenter: { } center }) { crosshairOverlay ??= new(); crosshairOverlay.Present(center); }
        else crosshairOverlay?.Hide();
        overviewShortcutStatusText = globalInput?.OverviewMessage ?? "Ctrl+Alt+O 打开空间总览；快捷键不可用时使用按钮。";
        if (navigationState is not null) navigationStatusText = navigationState.Registered ? navigationState.Message
            : $"快捷键 {navigationState.Hotkey.Label} 未注册：{navigationState.Message}";
        if (events.Any(item => item.Input.Kind == NavigationInputKind.Fault))
        {
            gestures?.Cancel(); Pause(InputFaultPauseReason); return;
        }
        var previousCamera = session?.Workspace.Camera.Position;
        var previousDisplay = session?.Workspace.ActiveDisplay;
        foreach (var item in events)
        {
            var input = item.Input;
            if (input.Kind == NavigationInputKind.ToggleTouch) ToggleTouchNavigation();
            else if (input.Kind == NavigationInputKind.Overview)
            {
                if (!overviewRequested && !openingOverview && overview is null) SelectInputDisplay(input.ScreenAnchor, item.At);
                RequestOverview(item.CapturedTimestamp);
            }
            else if (overview is not null || openingOverview) continue;
            else if (HandleOperationWheelInput(input, item.At)) continue;
            else if (HandleCompositionInput(input, item.At)) continue;
            else if (input.Kind is NavigationInputKind.Home or NavigationInputKind.Back)
            {
                SelectInputDisplay(input.ScreenAnchor, item.At);
                gestures?.Accept(new(NavigationInputKind.Exit, PointD.Zero), item.At);
                if (input.Kind == NavigationInputKind.Home) session?.Home(item.At); else session?.Back(item.At);
                if (session?.IsRunning == true) RhineAudioEngine.Play(RhineAudioCue.NavStep);
            }
            else if (input.Kind == NavigationInputKind.CycleWindow)
            {
                SelectInputDisplay(input.ScreenAnchor, item.At);
                gestures?.End(item.At);
                var steps = Math.Clamp(Math.Abs(input.WheelDelta) / 120, 0, 12);
                var cycled = false;
                for (var step = 0; step < steps; step++)
                    cycled |= session?.CycleWindow(input.WheelDelta < 0 ? 1 : -1, item.At, animate: overviewAnimationChecked && System.Windows.SystemParameters.ClientAreaAnimation) == true;
                if (cycled && session is not null)
                {
                    RhineAudioEngine.Play(RhineAudioCue.Tick);
                    TryFlashWindowLock(session.ActiveWindowId, phosphor: false, label: "LOCK // CYCLE");
                }
            }
            else if (input.Kind == NavigationInputKind.TogglePin) RequestPinToggle(input.TargetWindow, input.TargetIdentity, input.TargetId);
            else
            {
                if (input.Kind == NavigationInputKind.Exit && touchNavigation is not null && navigationState?.Touch != true) CloseTouchNavigation();
                gestures?.Accept(RouteDisplayGesture(input, item.At), item.At);
            }
        }
        session?.AdvanceCameraTransition(DateTimeOffset.UtcNow);
        gestures?.Tick(DateTimeOffset.UtcNow);
        var cameraChanged = previousCamera != session?.Workspace.Camera.Position || previousDisplay != session?.Workspace.ActiveDisplay;
        if (cameraChanged) { lastNavigationFeedback = System.Diagnostics.Stopwatch.GetTimestamp(); RefreshCompositionView(); }
        UpdateNavigationFeedback();
        if (gestures?.NeedsFrame == true || session?.HasCameraTransition == true) navigationTimer.Start();
        else navigationTimer.Stop();
        if (runtimeBefore != NavigationRuntimeState()) RefreshState();
        else
        {
            if (cameraChanged) { RefreshNavigationPresentation(); RefreshMirrors(); StatusChanged?.Invoke(); }
            SchedulePinToggle(); ScheduleOverview(); ScheduleOverviewPreparation();
        }
    }

    private bool SelectInputDisplay(PointD? anchor, DateTimeOffset now)
    {
        if (anchor is not { } physical || session?.DisplayAt(physical) is not { } target
            || StringComparer.OrdinalIgnoreCase.Equals(target.Identity, session.Workspace.ActiveDisplay)) return true;
        gestures?.End(now);
        return session.SelectDisplay(target.Identity);
    }

    private NavigationInput RouteDisplayGesture(NavigationInput input, DateTimeOffset now)
    {
        var kind = input.Kind;
        if (kind is NavigationInputKind.Wheel or NavigationInputKind.HorizontalWheel or NavigationInputKind.CameraDelta)
            SelectInputDisplay(input.ScreenAnchor, now);
        if (kind is NavigationInputKind.LeftDown or NavigationInputKind.RightDown)
        {
            if (canvasDragButtons == 0) SelectInputDisplay(input.ScreenAnchor, now);
            canvasDragButtons |= kind == NavigationInputKind.LeftDown ? 1 : 2;
        }
        if (kind is NavigationInputKind.LeftUp or NavigationInputKind.RightUp)
            canvasDragButtons &= kind == NavigationInputKind.LeftUp ? ~1 : ~2;
        if (kind is NavigationInputKind.Exit or NavigationInputKind.Fault) canvasDragButtons = 0;
        if (kind is NavigationInputKind.PanStart) SelectInputDisplay(input.ScreenAnchor ?? input.Position, now);
        if (kind is NavigationInputKind.LeftDown or NavigationInputKind.RightDown or NavigationInputKind.Move
            or NavigationInputKind.PanStart or NavigationInputKind.PanMove or NavigationInputKind.PanEnd)
        {
            var scale = (session?.ActiveDisplay.EffectiveDpi ?? 96) / 96d;
            input = input with { Position = new PointD(input.Position.X / scale, input.Position.Y / scale) };
        }
        return input;
    }

    private (CanvasSessionStatus? Status, string? Message, bool Pending, int Count, Guid? Active, bool Overview, bool CameraTransition) NavigationRuntimeState()
        => (session?.Status, session?.Message, session?.HasPending == true, session?.ManagedCount ?? 0, session?.ActiveWindowId,
            HasOverviewWork, session?.HasCameraTransition == true);

    private string InputFaultPauseReason => globalInput?.FirstInputFault is { } cause ? $"导航输入异常，已暂停恢复。{cause}"
        : "导航输入异常，已暂停恢复。";

    private void MaintainInputHealth()
    {
        if (IsDisposed || Disposing) return;
        globalInput?.Heartbeat();
        if (globalInput?.HasPendingUiNotification == true && !navigationTimer.Enabled) NavigationFrame();
    }

    private void UpdateNavigationFeedback()
    {
        var feedback = session?.IsRunning == true && !HasOverviewWork && throwGesture is null
            && lastNavigationFeedback != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(lastNavigationFeedback).TotalMilliseconds < 900;
        feedbackTimer.Stop();
        if (feedback)
        {
            hud ??= new();
            var display = compositionFeedbackDisplay ?? session!.ActiveDisplay;
            var area = display.WorkArea;
            var screenName = display.IsPrimary ? "主屏" : "副屏";
            hud.Present(inputOptions, preferredBindings, $"{screenName}  ·  {compositionFeedback ?? "移动视窗"}", new(area.Left, area.Top, area.Width, area.Height), display.EffectiveDpi);
            feedbackTimer.Interval = Math.Max(1, (int)Math.Ceiling(900 - System.Diagnostics.Stopwatch.GetElapsedTime(lastNavigationFeedback).TotalMilliseconds));
            feedbackTimer.Start();
        }
        else { hud?.Hide(); compositionFeedback = null; compositionFeedbackDisplay = null; }
    }

    private IEnumerable<CanvasWindow> OverviewWindows()
    {
        if (session is not { IsRunning: true } owner) return [];
        var admitted = lastSnapshot?.Entries.Where(owner.IsOverviewTarget)
            .Select(entry => entry.Id!.Value).ToHashSet() ?? [];
        return owner.Workspace.Windows.Where(window => admitted.Contains(window.Id)).ToArray();
    }

    private void RequestOverview(long capturedTimestamp = 0)
    {
        CancelWorkspaceRestore();
        CloseTouchNavigation();
        if (editingArrangement || editingSettings || panelActionPending || externalRecoveryRunning || desktopTransitionPending || layout is null) return;
        if (preparationDisposed) return;
        preparationTimer.Stop();
        if (overview is not null) { overview.ToggleOverview(capturedTimestamp); return; }
        if (openingOverview) { openingCloseRequested = !openingCloseRequested; return; }
        if (overviewRequested) { overviewRequested = false; globalInput?.EndOverview(overviewInputSession); return; }
        if (session?.IsRunning != true) { notice = "请先开始画布管理，再打开空间总览。"; RefreshState(); return; }
        globalInput?.SetApplicationWheelAvailable(false);
        CloseTitleStacks();
        CloseMirrors();
        notice = null;
        overviewRequestTimestamp = capturedTimestamp > 0 ? capturedTimestamp : System.Diagnostics.Stopwatch.GetTimestamp();
        overviewReceivedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        gestures?.End(DateTimeOffset.UtcNow); overviewRequested = true;
        overviewInputSession = globalInput?.BeginOverview() ?? 0; ScheduleOverview();
    }

    internal void ShowOverview() => RequestOverview();

    internal void RefreshMenus()
    {
        InvalidateOverviewPreparation();
        RhineMenuRenderer.Style(moreMenu);
        foreach (ToolStripMenuItem item in moreMenu.Items.OfType<ToolStripMenuItem>()) if (item.HasDropDownItems) RhineMenuRenderer.Style(item.DropDown);
        ScheduleOverviewPreparation();
    }

    private IEnumerable<OverviewPreviewSource> OverviewPreviewSources()
    {
        if (lastSnapshot is null || layout is null) return [];
        var managedIds = OverviewWindows().Select(window => window.Id).ToHashSet();
        return lastSnapshot.Entries.Where(entry => entry.Id is { } id && managedIds.Contains(id) && entry.Observation.Identity is not null
            && !entry.Observation.IsMinimized)
            .Select(entry => new OverviewPreviewSource(entry.Id!.Value, entry.Observation.Identity!.Value,
                entry.Observation.Bounds is { } bounds && layout.Monitors.Any(m => bounds.Position.X >= m.WorkArea.Left && bounds.Position.Y >= m.WorkArea.Top
                && bounds.Right <= m.WorkArea.Right && bounds.Bottom <= m.WorkArea.Bottom), entry.Observation.Bounds)).ToArray();
    }

    private void ScheduleOverview()
    {
        if (preparationDisposed || !overviewRequested || overviewScheduled || openingOverview || preparingOverviewHost || reading
            || session is { IsBusy: true } or { HasPending: true } or { HasPageTransition: true } || IsDisposed) return;
        if (session?.IsRunning != true) { overviewRequested = false; globalInput?.EndOverview(overviewInputSession); return; }
        overviewScheduled = true;
        BeginInvoke(() => { overviewScheduled = false; OpenOverview(); });
    }

    private void OpenOverview()
    {
        if (preparationDisposed || !overviewRequested || openingOverview || preparingOverviewHost || reading || session?.IsRunning != true
            || session.IsBusy || session.HasPending || session.HasPageTransition || layout is null) return;
        overviewRequested = false; openingOverview = true; openingCloseRequested = false;
        focusLock?.Hide();
        var openStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        var inputSession = overviewInputSession;
        moreMenu.Close();
        var managed = session; managed.SuspendNavigation(true);
        ForegroundWindowBookmark? focus = null;
        var handedOff = false;
        try
        {
            var reconcileStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            focus = ForegroundWindowBookmark.Capture(WindowEventListener.ForegroundWindow);
            var observed = RefreshManagedSnapshot(managed);
            managed.Observe(observed, WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow);
            if (!managed.IsRunning) { notice = managed.Message; return; }
            if (openingCloseRequested) return;
            if (FindForm() is not MainForm host) throw new InvalidOperationException("总览主窗口不可用。");
            var reconcileMs = System.Diagnostics.Stopwatch.GetElapsedTime(reconcileStarted).TotalMilliseconds;
            var constructionStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            openOverviewAtlas = CreateCanvasOverviewAtlas(managed.Workspace,
                layout.Monitors.OrderByDescending(monitor => monitor == managed.ActiveDisplay).ToArray(), OverviewWindows().ToArray());
            var preparation = PreparationSnapshot(managed, host, openOverviewAtlas);
            var dialog = preparedOverview.Take(preparation) ?? CreateOverview(preparation);
            overview = dialog;
            dialog.SetInitialSelection(managed.ActiveWindowId ?? lastFocusedWindow);
            dialog.SetPageCells(CompositionOverviewAreas());
            dialog.SetTiling(CompositionOverviewTiles());
            dialog.SetOpenTimings(overviewRequestTimestamp, reconcileMs, System.Diagnostics.Stopwatch.GetElapsedTime(constructionStarted).TotalMilliseconds,
                System.Diagnostics.Stopwatch.GetElapsedTime(overviewRequestTimestamp, overviewReceivedTimestamp).TotalMilliseconds,
                System.Diagnostics.Stopwatch.GetElapsedTime(overviewReceivedTimestamp, openStarted).TotalMilliseconds);
            var retainedFocus = focus;
            if (openingCloseRequested) dialog.ToggleOverview();
            dialog.Shown += (_, _) => globalInput?.SetOverviewHost(inputSession, dialog.Handle);
            dialog.Activated += (_, _) => globalInput?.SetOverviewHost(inputSession, dialog.Handle);
            dialog.SetPreviewSources(OverviewPreviewSources());
            openingOverview = false; openingCloseRequested = false;
            host.PresentOverview(dialog, () =>
            {
                handedOff = true; focus = null;
                FinishOverview(dialog, managed, retainedFocus, inputSession);
            });
            handedOff = true; focus = null;
        }
        catch (Exception exception) when (Expected(exception)) { notice = $"总览未完成：{exception.Message}"; if (!desktopTransitionPending) focus?.TryRestore(); }
        finally
        {
            if (!handedOff)
            {
                openingOverview = false; openingCloseRequested = false;
                overview?.Dispose(); overview = null; focus?.Dispose(); managed.SuspendNavigation(false);
                openOverviewAtlas = null;
                if (!IsDisposed && !Disposing) { globalInput?.EndOverview(inputSession); RefreshState(); }
            }
        }
    }

    private void FinishOverview(IOverviewPresenter dialog, ManagedCanvasSession managed, ForegroundWindowBookmark? focus, long inputSession)
    {
        if (ReferenceEquals(overview, dialog)) { overview = null; openOverviewAtlas = null; }
        if (!IsDisposed && !Disposing) globalInput?.EndOverview(inputSession);
        managed.SuspendNavigation(false);
        try
        {
            if (IsDisposed || Disposing) return;
            if (!desktopTransitionPending && dialog.ConfirmedWorkspaceId is { } workspace && ReferenceEquals(session, managed) && managed.IsRunning)
            {
                OpenWorkspace(workspace, dialog.SelectedDisplayIdentity);
            }
            else if (!desktopTransitionPending && dialog.ConfirmedCameraPosition is { } position && ReferenceEquals(session, managed) && managed.IsRunning)
            {
                if (dialog.SelectedDisplayIdentity is { } display && !managed.SelectDisplay(display)) return;
                if (!managed.NavigateWorkspace(position, DateTimeOffset.UtcNow, WindowEventListener.ForegroundWindow,
                    animate: overviewAnimationChecked && System.Windows.SystemParameters.ClientAreaAnimation)) notice = managed.Message;
                navigationTimer.Start();
            }
            else if (!desktopTransitionPending && dialog.ConfirmedTarget is { } selected && ReferenceEquals(session, managed) && managed.IsRunning)
            {
                if (dialog.SelectedDisplayIdentity is { } display && !managed.SelectDisplay(display)) return;
                managed.SuspendNavigation(true);
                try { managed.Observe(RefreshManagedSnapshot(managed), WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow); }
                finally { managed.SuspendNavigation(false); }
                if (!OverviewWindows().Any(window => window.Id == selected.Id))
                { notice = "目标窗口已关闭或改变，未执行跳转。"; focus?.TryRestore(); }
                else if (!managed.Focus(selected.Id, DateTimeOffset.UtcNow)) notice = managed.Message;
            }
            else
            {
                var restored = !desktopTransitionPending && focus?.TryRestore() == true;
                notice = managed.IsRunning ? restored ? "已取消总览，视角未改变，已返回原窗口。" : "已取消总览，视角未改变。" : managed.Message;
            }
        }
        catch (Exception exception) when (Expected(exception)) { notice = $"总览未完成：{exception.Message}"; }
        finally
        {
            focus?.Dispose(); dialog.Dispose();
            if (!IsDisposed && !Disposing) { globalInput?.EndOverview(inputSession); RefreshState(); }
        }
    }

    private WindowCatalogSnapshot RefreshManagedSnapshot(ManagedCanvasSession managed)
    {
        var ids = managed.Workspace.Windows.Select(window => window.Id).ToHashSet();
        var handles = catalog.Current.Entries.Where(entry => entry.Id is { } id && ids.Contains(id))
            .Select(entry => entry.Observation.Handle).Distinct().ToArray();
        foreach (var handle in handles) catalog.RefreshWindow(handle);
        return lastSnapshot = catalog.Current;
    }

    internal void SetDisplay(DisplayLayout current)
    {
        if (reading || session?.IsBusy == true || editingArrangement || editingSettings || HasOverviewWork)
        { DisplayRecheckRequested?.Invoke(); return; }
        displayFailure = null;
        if (session is not null && session.MatchesDisplay(current)) { layout = current; RefreshState(); return; }
        InvalidateOverviewPreparation();
        overviewRequested = false; overview?.CancelOverview();
        if (session?.IsRunning == true) Pause("显示配置已变化，已暂停恢复；请重新选择窗口开始。");
        if (session is not null && session.ReconfigureDisplay(current))
        { layout = current; RefreshState(); return; }
        session?.Dispose(); layout = current;
        admissionTimer.Stop();
        session = new(() => new RecoverySession(new JsonRecoveryJournalStore(journalPath), new WindowsRecoveryWindowPort()),
            new NativeWindowMotionPort(), current, bookmarks.Collection);
        AttachCompositionSession(session);
        gestures = new(() => session.Workspace.Camera.Position,
            (position, now) => session.Navigate(position, now, recordHistory: false), session.Workspace.RecordNavigationOrigin);
        gestures.Options = inputOptions;
        RefreshState();
    }

    internal void Observe(WindowCatalogSnapshot snapshot, nint foreground)
    {
        if (reading || IsDisposed || desktopTransitionPending || layout is null) return;
        lastSnapshot = snapshot;
        UpdateFixedLaunches(snapshot);
        PruneFixedWindows(snapshot);
        DrainAdmissionHints(snapshot);
        snapshot = ApplyNativeDragEvents(snapshot);
        lastSnapshot = snapshot;
        session?.Observe(snapshot, foreground, DateTimeOffset.UtcNow);
        if (session?.HasNativeDrag != true) HideDragOutline();
        RememberLayoutForeground(snapshot, foreground);
        if (session?.ActiveWindowId is { } focused) lastFocusedWindow = focused;
        RefreshState();
    }

    private void Begin()
    {
        if (session is null || layout is null || !CanUsePanelCommands || externalRecoveryRunning || recoveryAttention) return;
        notice = null;
        try
        {
            reading = true;
            var snapshot = catalog.Inspect();
            lastSnapshot = snapshot;
            UpdateFixedLaunches(snapshot);
            PruneFixedWindows(snapshot);
            var exclusions = AutomaticExclusions;
            var entries = snapshot.Entries.Where(entry => session.StartupUnsupported(entry) is null
                && entry.Observation.Identity is { } identity && !exclusions.Contains(identity)).ToArray();
            session.Start(entries, DateTimeOffset.UtcNow, skipUnavailable: true);
            if (session.IsRunning)
            {
                ResetAutomaticAdmission(snapshot);
                RememberLayoutForeground(snapshot, WindowEventListener.ForegroundWindow);
                if (!firstCanvasStartedNotified)
                {
                    firstCanvasStartedNotified = true;
                    FirstCanvasStarted?.Invoke();
                }
            }
        }
        catch (Exception exception) when (Expected(exception)) { notice = $"接管未完成：{exception.Message}"; }
        finally { reading = false; RefreshState(); }
    }

    internal void StartOnLaunch()
    {
        if (FindForm() is MainForm { IsTransparentFixture: true }) return;
        QueueLaunchStart();
    }

    private void QueueLaunchStart()
    {
        launch.Request();
        launchTimer.Start();
    }

    private void ContinueLaunchStart(bool inputReady)
    {
        if (IsDisposed || Disposing)
        { CancelLaunchStart(); return; }
        var decision = launch.Advance(session?.Status ?? CanvasSessionStatus.Idle, InteractionState, inputReady, session is not null, displayFailure is not null);
        if (decision is LaunchStartDecision.None or LaunchStartDecision.Wait) return;
        CancelLaunchStart();
        if (decision == LaunchStartDecision.Cancel) return;
        if (decision == LaunchStartDecision.InputUnavailable)
        { CancelLaunchStart(); notice = "输入接管未就绪，未自动开始画布。"; RefreshState(); return; }
        Begin();
    }

    private void CancelLaunchStart() { launch.Cancel(); launchTimer.Stop(); }

    private void VerifyPending()
    {
        if (reading || desktopTransitionPending || session?.IsBusy == true) return;
        if (session?.IsRunning != true || !session.HasPending) { verify.Stop(); return; }
        try
        {
            reading = true;
            foreach (var handle in session.PendingHandles) catalog.RefreshWindow(handle);
            session.Observe(catalog.Current, WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow);
        }
        catch (Exception exception) when (Expected(exception)) { session.Pause($"位置确认失败：{exception.Message}"); }
        finally { reading = false; RefreshState(); }
    }

    internal void RefreshCandidates()
    {
        if (reading) return;
        try { Observe(catalog.Inspect(), WindowEventListener.ForegroundWindow); }
        catch (Exception exception) when (Expected(exception)) { notice = exception.Message; RefreshState(); }
    }

    private void ActOnPointerDisplay(Action action) => Act(() =>
    {
        var pointer = Cursor.Position;
        if (SelectInputDisplay(new PointD(pointer.X, pointer.Y), DateTimeOffset.UtcNow)) action();
    });

    private void Act(Action action)
    {
        lastCanvasInput = System.Diagnostics.Stopwatch.GetTimestamp();
        if (reading || desktopTransitionPending || session?.IsBusy == true || layout is null) return;
        try { notice = null; gestures?.End(DateTimeOffset.UtcNow); action(); }
        catch (Exception exception) when (Expected(exception)) { session?.Pause($"导航失败：{exception.Message}"); }
        RefreshState();
    }

    internal void Pause(string reason = "已暂停并恢复原始位置；再次开始可恢复画布布局。")
    { CancelWorkspaceRestore(); CancelLaunchStart(); CloseTouchNavigation(discard: true, refresh: false); InvalidateOverviewPreparation(); notice = null; overviewRequested = false; overview?.CancelOverview(); gestures?.Cancel(); CancelOperationWheel(); verify.Stop(); nativeDragEvents.Clear(); HideDragOutline(); HideThrowPresentation(); canvasDragButtons = 0; session?.Pause(reason); RefreshState(); }

    private void RefreshState()
    {
        ConfigurePointerScreens();
        RefreshPinMenuTargets();
        var running = session?.IsRunning == true;
        if (!running || desktopTransitionPending || externalRecoveryRunning || FindForm() is MainForm { AllowsCanvasCommands: false })
            CloseTouchNavigation(discard: true, refresh: false);
        if (lastSnapshot is not null) RenderCandidates(lastSnapshot);
        UpdateAdmissionState();
        var available = CanCaptureGlobalInput;
        globalInput?.SetApplicationWheelAvailable(available && overview is null && !overviewRequested && !openingOverview
            && session?.CanAcceptCameraNavigation == true);
        RefreshCompositionState(available);
        if (globalInput is not null && (inputAvailable != available || globalInput.State.Available != available))
        { inputAvailable = available; globalInput.SetAvailable(available); }
        if (!running) { navigationTimer.Stop(); feedbackTimer.Stop(); hud?.Hide(); focusLock?.Hide(); gestures?.Cancel(); }
        overview?.UpdateWindows(PresentedOverviewWindows(), running, session?.Message ?? "");
        overview?.SetPreviewSources(OverviewPreviewSources());

        CanStartCanvas = !running && !externalRecoveryRunning && !desktopTransitionPending && (layout?.SupportsCanvas == true || recoveryAttention);
        CanPauseCanvas = running;
        PrimaryActionText = running ? "暂停并恢复" : recoveryAttention ? "恢复" : "开始画布";
        PrimaryActionAccessibleName = running ? "暂停并恢复" : recoveryAttention ? "恢复窗口" : "开始画布";

        if (running && session!.HasPending && !desktopTransitionPending) verify.Start(); else verify.Stop();
        RefreshNavigationPresentation();
        RefreshMirrors();
        StatusChanged?.Invoke();
        SchedulePinToggle();
        ScheduleOverview();
        ScheduleOverviewPreparation();
    }

    private void RefreshNavigationPresentation()
    {
        var running = session?.IsRunning == true;
        var attention = recoveryAttention ? "待恢复 · 点击“恢复”处理旧会话记录，完成后再开始画布。"
            : displayFailure ?? notice ?? (session?.Status is CanvasSessionStatus.RecoveryRequired or CanvasSessionStatus.Paused ? session.Message : null)
                ?? tilingWarning ?? environmentWarning ?? preferences.Warning;
        NoticeText = attention ?? (running ? $"画布 {session?.ManagedCount ?? 0} · 便签 {fixedWindows.Count} · Ctrl＋Alt＋滚轮移动视角" : "开始后接管所有可用窗口 · 便签保持独立");
    }

    internal (bool Running, int Count, PointD Camera) Diagnostics() =>
        (session?.IsRunning == true, session?.Workspace.Windows.Count ?? 0, session?.Workspace.Camera.Position ?? PointD.Zero);

    internal void EndNavigationForEditing()
    { CloseTouchNavigation(discard: true); gestures?.Accept(new(NavigationInputKind.Exit, PointD.Zero), DateTimeOffset.UtcNow); globalInput?.Exit(); hud?.Hide(); focusLock?.Hide(); }

    private bool CanTriggerVisualCue => !IsDisposed && !Disposing && IsHandleCreated && FindForm() is { Visible: true } && !HasOverviewWork;

    private void TryFlashPhysicalRect(RectD rawBounds, bool phosphor, string label)
    {
        if (!CanTriggerVisualCue || session is not { IsRunning: true } owner) return;
        if (owner.DisplayAt(rawBounds.Center) is not { } display) return;
        var rect = new PixelRect((int)Math.Round(rawBounds.Position.X), (int)Math.Round(rawBounds.Position.Y),
            (int)Math.Round(rawBounds.Right), (int)Math.Round(rawBounds.Bottom));
        if (ClipToWork(rect, display) is not { } clipped) return;
        focusLock ??= new();
        focusLock.FlashLock(clipped, display.WorkArea, display.EffectiveDpi ?? 96, phosphor, label);
    }

    private void TryFlashWindowLock(Guid? windowId, bool phosphor, string label)
    {
        if (!CanTriggerVisualCue || windowId is not { } id || session is not { IsRunning: true } owner) return;
        var entry = lastSnapshot?.Entries.FirstOrDefault(e => e.Id == id);
        if (entry?.Observation.Bounds is { } rawBounds)
        {
            TryFlashPhysicalRect(rawBounds, phosphor, label);
            return;
        }
        if (owner.Workspace.Windows.FirstOrDefault(w => w.Id == id) is { } win && owner.ActiveDisplay is { } disp
            && owner.Workspace.MapperFor(disp).TryProjectWindow(win.Bounds, out var projected)
            && ClipToWork(projected, disp) is { } clipped)
        {
            focusLock ??= new();
            focusLock.FlashLock(clipped, disp.WorkArea, disp.EffectiveDpi ?? 96, phosphor, label);
        }
    }

    internal string GoToBookmark(Guid id)
    {
        if (bookmarks.Collection.Items.FirstOrDefault(b => b.Id == id)?.Layout is not null)
        { OpenWorkspace(id); return notice ?? "正在复原工作区。"; }
        if (!CanJumpToBookmark) return "请先在窗口画布页开始管理，再跳转位置标签。";
        var bookmark = bookmarks.Collection.Items.FirstOrDefault(entry => entry.Id == id);
        if (bookmark is null) return "标签已不存在。";
        var accepted = false;
        ActOnPointerDisplay(() => accepted = session!.NavigateWorkspace(bookmark.CameraPosition, DateTimeOffset.UtcNow, WindowEventListener.ForegroundWindow,
            animate: overviewAnimationChecked && System.Windows.SystemParameters.ClientAreaAnimation));
        if (accepted) navigationTimer.Start();
        return accepted ? $"已请求移至“{bookmark.Name}” ({bookmark.CameraPosition.X:G12}, {bookmark.CameraPosition.Y:G12})；窗口布局保持。" : notice ?? session!.Message;
    }

    internal bool ProcessNavigationKey(Keys key) => key switch
    {
        Keys.Home => Key(() => session?.Home(DateTimeOffset.UtcNow)),
        Keys.Back => Key(() => session?.Back(DateTimeOffset.UtcNow)),
        _ => false
    };

    private bool Key(Action action) { if (session?.IsRunning != true) return false; ActOnPointerDisplay(action); return true; }

    private static bool Expected(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
        or Win32Exception or ArgumentException or OverflowException;

    protected override void Dispose(bool disposing)
    {
        if (disposing) { DisposeOperationWheel(); DisposeComposition(); }
        if (disposing) { DisposeWorkspaceRestore(); CancelLaunchStart(); launchTimer.Dispose(); inputHealthTimer.Dispose(); feedbackTimer.Dispose(); nativeDragTimer.Dispose(); nativeDropOutline?.Dispose(); CloseTitleStacks(); CloseMirrors(); }
        if (disposing) { DisposeInputStatus(); CloseTouchNavigation(discard: true, refresh: false); DisposePinControls(); DisposeOverviewPreparation(); overviewRequested = false; overview?.CancelOverview(); moreMenu.Dispose(); admissionTimer.Dispose(); navigationTimer.Dispose(); globalInput?.Dispose(); crosshairOverlay?.Dispose(); focusLock?.Dispose(); hud?.Dispose(); gestures?.Cancel(); verify.Dispose(); session?.Dispose(); }
        base.Dispose(disposing);
    }

    private void ConfigurePointerScreens()
    {
        if (globalInput is null) return;
        var screens = layout?.Monitors.Select(m => m.Bounds).ToArray() ?? [];
        var areas = layout?.Monitors.Select(m => m.WorkArea).ToArray() ?? [];
        if (configuredPointerScreens.SequenceEqual(screens) && configuredTouchAreas.SequenceEqual(areas)) return;
        configuredPointerScreens = screens; configuredTouchAreas = areas; globalInput.ConfigureScreens(screens, areas);
    }
    private PixelRect[] configuredTouchAreas = [];
}
