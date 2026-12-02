using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public enum CanvasSessionStatus { Idle, Running, Paused, RecoveryRequired }

/// <summary>Owns the logical layout. Native parked rectangles never replace world coordinates.</summary>
public sealed partial class ManagedCanvasSession : IDisposable
{
    private readonly Func<RecoverySession> createRecovery;
    private readonly IWindowMotionPort motion;
    private bool mixedDpiActive;
    private DisplayLayout layout;
    private WindowPlacementPlanner planner;
    private readonly Dictionary<Guid, Managed> managed = [];
    private RecoverySession? recovery;
    private Guid? activation;
    private Guid? cycleTarget;
    private nint lastForeground;
    private long nextAdmissionOrder;
    private readonly List<NativeWindowIdentity> skippedUnavailable = [];
    public IReadOnlyList<NativeWindowIdentity> SkippedUnavailable => skippedUnavailable.AsReadOnly();
    private bool busy;
    private bool disposed, disposeRequested;
    private sealed class Managed(Guid id, NativeWindowIdentity identity, Guid recoveryId, PixelRect observed, string displayIdentity)
    {
        internal readonly Guid Id = id;
        internal readonly NativeWindowIdentity Identity = identity;
        internal readonly Guid RecoveryId = recoveryId;
        internal long AdmissionOrder;
        internal PixelRect Observed = observed;
        internal string DisplayIdentity = displayIdentity;
        internal PixelRect? Desired;
        internal PixelRect? Clip;
        internal bool RegionPending, RegionCorrectionAttempted;
        internal bool Parked, ParkedInStack;
        internal bool Suspended;
        internal bool Minimized, CaptureOrdinaryPageBounds;
        internal DateTimeOffset? Deadline;
        internal DpiMove? Crossing;
        internal readonly HashSet<PixelRect> Expected = [];
    }

    public ManagedCanvasSession(Func<RecoverySession> createRecovery, IWindowMotionPort motion, DisplayLayout layout, BookmarkCollection? bookmarks = null)
    {
        this.createRecovery = createRecovery; this.motion = motion; this.layout = layout;
        mixedDpiActive = layout.HasMixedDpi;
        planner = new(layout.CanvasWorkArea, layout.Monitors.Select(monitor => monitor.Bounds), layout.Monitors.Select(monitor => monitor.WorkArea));
        Workspace = CanvasWorkspace.ForDisplays(layout, bookmarks);
    }
    public CanvasWorkspace Workspace { get; }
    public CanvasSessionStatus Status { get; private set; }
    public string Message { get; private set; } = "尚未开始接管。";
    public string? LastPauseReason { get; private set; }
    public bool IsRunning => Status == CanvasSessionStatus.Running;
    public bool IsBusy => busy;
    public bool HasPending => restoringWindow is not null || HasPageWindowOperation || externalPlacements.Count != 0 || pendingNativeTransfer is not null
        || managed.Values.Any(window => window.Deadline is not null);
    public Guid? ActiveWindowId { get; private set; }
    public IReadOnlyList<nint> PendingHandles => pendingLayout is { } layoutMove
        ? layoutMove.Targets.Select(window => managed[window.Id].Identity.Handle).ToArray()
        : managed.Values.Where(window => window.Deadline is not null || restoringWindow?.Id == window.Id || externalPlacements.ContainsKey(window.Id)
            || pendingNativeTransfer?.Drag.Window == window.Id
            || pageWindows.TryGetValue(window.Id, out var page) && page.VisibilityDeadline is not null).Select(window => window.Identity.Handle).ToArray();
    public IReadOnlyList<nint> ManagedHandles => managed.Values.Select(window => window.Identity.Handle).ToArray();
    public IReadOnlyList<Guid> ManagedIds => managed.Keys.ToArray();
    public long GetAdmissionOrder(Guid id) => managed[id].AdmissionOrder;
    public int ManagedCount => managed.Count;
    public int ParkedCount => managed.Values.Count(window => window.Parked);
    public bool NavigationSuspended { get; private set; }
    public bool CanAcceptCameraNavigation => IsRunning && !NavigationSuspended && nativeDrag is null && projectionHandoff is null
        && pendingLayout is null && restoringWindow is null && !HasPageWindowOperation && !AwaitingMixedDpiMove && !AwaitingRegion
        && externalPlacements.Count == 0 && pendingNativeTransfer is null;
    private bool AwaitingRegion => managed.Values.Any(window => window.RegionPending && window.Deadline is not null);
    public void SuspendNavigation(bool suspended) { NavigationSuspended = suspended; if (suspended) { activation = null; CancelCameraTransition(); } }

    public static string? Unsupported(InspectedWindow entry, DisplayLayout layout)
    {
        if (!entry.Admission.IsAdmitted || entry.Id is null || entry.Observation.Identity is null) return entry.Admission.Description;
        var window = entry.Observation;
        if (window.IsEnabled == false) return "请先关闭阻挡该窗口的对话框。";
        if (window.IsMaximized || window.IsTopMost) return "请先取消最大化或置顶。";
        if (window.HasCaption != true && window.Bounds is { } bounds && layout.Monitors.Any(monitor => bounds.Position.X <= monitor.Bounds.Left
            && bounds.Position.Y <= monitor.Bounds.Top && bounds.Right >= monitor.Bounds.Right && bounds.Bottom >= monitor.Bounds.Bottom))
            return "全屏或覆盖整块屏幕的窗口暂不接管。";
        return null;
    }

    private static bool AdmittedWhileManaged(InspectedWindow entry)
        => entry.Admission.IsAdmitted || entry.Admission.Reason == WindowExclusionReason.Untitled
        && entry.Observation is { MetadataAvailable: true, IsCloaked: false, IsOnCurrentDesktop: true, IsMinimized: false, Bounds.Size.IsPositive: true };

    public bool Start(IReadOnlyList<InspectedWindow> selection, DateTimeOffset now, bool skipUnavailable = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (busy || IsRunning) return false;
        if (!layout.SupportsCanvas)
        { Message = "有显示器的有效 DPI 未知，请在设备诊断重新检查后开始。"; return false; }
        if (selection.Select(entry => entry.Id).Distinct().Count() != selection.Count)
        { Message = "请选择不同的普通窗口。"; return false; }
        var unsupported = selection.Select(StartupUnsupported).FirstOrDefault(reason => reason is not null);
        if (unsupported is not null) { Message = unsupported; return false; }
        busy = true;
        var registering = false;
        try
        {
            var previousStates = new Dictionary<Guid, Managed>(managed);
            var resume = Status == CanvasSessionStatus.Paused && managed.Count == 0
                || selection.Any(entry => previousStates.TryGetValue(entry.Id!.Value, out var prior) && prior.Identity == entry.Observation.Identity);
            var previous = Workspace.Windows.ToDictionary(window => window.Id);
            recovery?.Dispose(); recovery = createRecovery();
            if (recovery.Journal.Entries.Count > 0)
            {
                recovery.Dispose(); recovery = null;
                Status = CanvasSessionStatus.RecoveryRequired; Message = "检测到旧会话记录，请先在恢复日志页处理。";
                return false;
            }
            registering = true;
            managed.Clear(); pageWindows.Clear(); externalPlacements.Clear(); skippedUnavailable.Clear();
            nextAdmissionOrder = 0;
            if (!resume) Workspace.ResetWindowsAndNavigation();
            else
            {
                var selectedIds = selection.Select(entry => entry.Id!.Value).ToHashSet();
                foreach (var window in Workspace.Windows.Where(window => !selectedIds.Contains(window.Id)).ToArray()) Workspace.RemoveWindow(window.Id);
            }
            foreach (var entry in selection)
            {
                var identity = entry.Observation.Identity!.Value;
                var pageWindow = DescribeInitialPageWindow(entry);
                RecoveryEntry original;
                try { original = recovery.Register(identity); }
                catch (System.ComponentModel.Win32Exception error) when (skipUnavailable && error.NativeErrorCode == 5
                    && recovery.Journal.Entries.All(item => item.Identity != identity))
                { skippedUnavailable.Add(identity); Workspace.RemoveWindow(entry.Id!.Value); continue; }
                ThrowIfClosing();
                var id = entry.Id!.Value;
                var physical = original.Original.PhysicalBounds;
                var modeMatches = pageWindow is not null
                    ? physical == pageWindow.Bounds && original.Original.Placement.ShowCommand == (pageWindow.Maximized ? 3u : 1u)
                        && motion.CanCapturePageWindow(identity, pageWindow.Maximized, physical)
                    : !entry.Observation.IsMaximized && !IsFullScreen(entry.Observation) && original.Original.Placement.ShowCommand == 1;
                if (!modeMatches)
                {
                    if (!skipUnavailable || !recovery.ReleaseOwnership(original.Id))
                        throw new InvalidOperationException("窗口已改变显示状态，请恢复普通窗口后重试。");
                    Workspace.RemoveWindow(id);
                    continue;
                }
                var display = layout.MonitorFor(physical);
                previousStates.TryGetValue(id, out var prior);
                var sameWindow = resume && prior?.Identity == identity && previous.ContainsKey(id);
                var window = ResolveAdmissionWindow(id, entry.Observation.Title, physical, display,
                    sameWindow ? previous[id] : null, pageWindow?.Page);
                var owner = pageWindow?.Display ?? ResolveWindowDisplay(window, sameWindow ? prior!.DisplayIdentity : display.Identity)?.Identity
                    ?? display.Identity;
                var restoreOrdinaryBounds = pageWindow is not null && (!sameWindow || previous[id].CanvasId != window.CanvasId
                    || prior!.CaptureOrdinaryPageBounds);
                Workspace.UpsertWindow(window);
                managed.Add(id, new(id, identity, original.Id, physical, owner)
                {
                    AdmissionOrder = nextAdmissionOrder++, Suspended = pageWindow is not null,
                    CaptureOrdinaryPageBounds = restoreOrdinaryBounds,
                    ParkedInStack = sameWindow && prior!.ParkedInStack
                });
                if (pageWindow is not null) pageWindows.Add(id, pageWindow);
            }
            Status = CanvasSessionStatus.Running;
            LastPauseReason = null;
            Message = managed.Count == 0 ? "画布运行中，等待新窗口。" : resume ? "画布已恢复，保留上次世界布局与相机。" : "已接管可用窗口。";
            if (skippedUnavailable.Count > 0) Message += $" 已跳过 {skippedUnavailable.Count} 个权限不足的窗口。";
            return ApplyCamera(Workspace.Camera.Position, now, recordHistory: false);
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            if (registering) PauseInternal($"接管失败：{exception.Message}");
            else { recovery?.Dispose(); recovery = null; Status = CanvasSessionStatus.RecoveryRequired; Message = $"无法开始接管：{exception.Message}"; }
            return false;
        }
        finally { ExitBusy(); }
    }

    public bool Navigate(PointD camera, DateTimeOffset now, bool recordHistory = true)
        => Navigate(camera, now, recordHistory, null);

    private bool Navigate(PointD camera, DateTimeOffset now, bool recordHistory, Guid? focusOnActive)
    {
        if (!IsRunning || busy || NavigationSuspended || pageSlide is not null && !CanAcceptCameraNavigation) return false;
        var interrupted = pageSlide;
        busy = true;
        CancelCameraTransition();
        activation = null; cycleTarget = null;
        try
        {
            if (!ApplyCamera(camera, now, recordHistory && interrupted is null, focusOnActive)) return false;
            if (interrupted is not null)
            {
                pageSlide = null;
                if (recordHistory) Workspace.RecordNavigationOrigin(interrupted.Origin);
            }
            return true;
        }
        catch (Exception exception) when (IsExpected(exception)) { PauseInternal($"平移失败：{exception.Message}"); return false; }
        finally { ExitBusy(); }
    }
    public bool AddWindows(IReadOnlyList<InspectedWindow> selection, DateTimeOffset now, bool preservePhysicalPosition = false, bool skipUnavailable = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!IsRunning || busy || NavigationSuspended || HasPending || nativeDrag is not null || explicitThrow is not null)
        { Message = "请等待当前移动或总览结束后再接入窗口。"; return false; }
        if (selection.Count == 0 || selection.Any(entry => entry.Id is null || entry.Id == Guid.Empty || entry.Observation.Identity is not { IsValid: true })
            || selection.Select(entry => entry.Id).Distinct().Count() != selection.Count
            || selection.Select(entry => entry.Observation.Handle).Distinct().Count() != selection.Count
            || selection.Any(entry => managed.ContainsKey(entry.Id!.Value) || managed.Values.Any(window => window.Identity.Handle == entry.Observation.Handle)))
        { Message = "请选择尚未接入的不同普通窗口。"; return false; }
        var unsupported = selection.Select(entry => Unsupported(entry, layout)).FirstOrDefault(reason => reason is not null);
        if (unsupported is not null) { Message = unsupported; return false; }
        busy = true; var accepted = false; var published = new List<Guid>();
        var registered = new List<Guid>();
        try
        {
            var occupied = Workspace.Windows.ToList();
            var staged = new List<(CanvasWindow Window, Managed State, WindowPlacementPlan Plan)>();
            var projectors = Projectors();
            // Register every new identity before the first native move. Existing windows are never re-registered or replanned.
            foreach (var entry in selection)
            {
                var identity = entry.Observation.Identity!.Value;
                RecoveryEntry original;
                try { original = recovery!.Register(identity); }
                catch (System.ComponentModel.Win32Exception error) when (skipUnavailable && error.NativeErrorCode == 5
                    && recovery!.Journal.Entries.All(item => item.Identity != identity))
                { skippedUnavailable.Add(identity); continue; }
                ThrowIfClosing();
                if (original.Original.Placement.ShowCommand != 1 && skipUnavailable && recovery!.ReleaseOwnership(original.Id)) continue;
                registered.Add(original.Id);
                if (original.Original.Placement.ShowCommand != 1) throw new InvalidOperationException("新窗口已改变显示状态，请恢复普通窗口后重试。");
                var id = entry.Id!.Value;
                var physical = original.Original.PhysicalBounds;
                var display = layout.MonitorFor(physical);
                var atSource = Workspace.MapperFor(display).PhysicalToWorld(physical);
                var bounds = atSource;
                var keepSource = preservePhysicalPosition;
                if (!keepSource)
                {
                    if (!TryPlaceNewWindow(atSource.Size, display, occupied, out var placed, out var destination))
                        throw new InvalidOperationException("无法为新窗口规划可恢复的空闲位置。");
                    // Large native windows often straddle a physical seam when they open.
                    // Keep their actual placement when no viewport can fit the original size.
                    keepSource = !NearbyWindowPlacement.FitsInside(placed, Workspace.CameraFor(destination).Bounds)
                        && WindowPlacementPlanner.Intersects(physical, display.WorkArea);
                    if (!keepSource) { bounds = placed; display = destination; }
                }
                var canvas = Workspace.CanvasIdFor(display);
                var state = new Managed(id, identity, original.Id, physical, display.Identity) { AdmissionOrder = nextAdmissionOrder++ };
                if (!TryPlanPlacement(bounds, state, projectors, out var plan, keepSource ? display.Identity : null, canvasId: canvas))
                    throw new InvalidOperationException("无法为新窗口规划可恢复的空闲位置。");
                var window = new CanvasWindow(id, entry.Observation.Title, bounds) { CanvasId = canvas };
                staged.Add((window, state, plan!));
                occupied.Add(window);
            }
            var translations = new List<WindowTranslation>();
            ThrowIfClosing();
            foreach (var (window, state, plan) in staged)
            {
                Workspace.UpsertWindow(window); managed.Add(window.Id, state); published.Add(window.Id);
                state.Desired = plan.PhysicalBounds; state.Parked = plan.IsParked;
                if (plan.DisplayIdentity is { } owner) state.DisplayIdentity = owner;
                if (state.Observed != plan.PhysicalBounds || plan.Clip is not null)
                {
                    state.Expected.Add(state.Observed); state.Expected.Add(plan.PhysicalBounds); state.Deadline = now.AddMilliseconds(1500);
                    translations.Add(PrepareProjectionMove(state, plan));
                }
            }
            if (translations.Count > 0 && motion.RequestBatch(recovery!, translations) is { Accepted: false } failure)
            { RollBackNewWindows(registered, failure.Detail); return false; }
            accepted = true;
            if (staged.Count == 0) { Message = "新窗口暂时无法接入，既有画布继续运行。"; return false; }
            var outside = staged.Count(item => !layout.Monitors.Any(display => Workspace.CanvasIdFor(display) == item.Window.CanvasId
                && NearbyWindowPlacement.FitsInside(item.Window.Bounds, Workspace.CameraFor(display).Bounds)));
            Message = $"已接入 {staged.Count} 个窗口；既有布局、相机和标签保持。"
                + (outside > 0 ? $" {outside} 个空位位于视口附近，可用总览定位。" : "");
            return true;
        }
        catch (Exception exception) when (IsExpected(exception)) { RollBackNewWindows(registered, exception.Message); return false; }
        finally
        {
            if (!accepted) foreach (var id in published) { Workspace.RemoveWindow(id); managed.Remove(id); }
            ExitBusy();
        }
    }
    private void RollBackNewWindows(List<Guid> registrations, string reason)
    {
        try
        {
            if (recovery is not null && registrations.All(recovery.RestoreOwnedWindow)
                && recovery.Journal.Entries.All(entry => managed.Values.Any(state => state.RecoveryId == entry.Id)))
            {
                Message = $"新窗口未能接入，既有窗口继续运行：{reason}";
                return;
            }
        }
        catch (Exception error) when (IsExpected(error)) { reason += $" · {error.Message}"; }
        PauseInternal($"新窗口原位未能核验，已暂停恢复：{reason}");
    }

    private bool RecoverProjectionWindow(Managed state, string reason)
    {
        // Layout transactions remain all-or-nothing. Isolate a projection failure only
        // after its original placement and region were restored by the durable port.
        if (pendingLayout is not null || !IsRunning || recovery?.RestoreOwnedWindow(state.RecoveryId) != true) return false;
        if (projectionHandoff?.Window == state.Id) projectionHandoff = null;
        if (nativeDrag?.Window == state.Id) ClearNativeDrag();
        if (focusMotion?.Target == state.Id) CancelCameraTransition();
        if (activation == state.Id) activation = null;
        if (cycleTarget == state.Id) cycleTarget = null;
        if (ActiveWindowId == state.Id) ActiveWindowId = null;
        skippedUnavailable.Add(state.Identity);
        InvalidateArrangementFor(state.Id);
        externalPlacements.Remove(state.Id);
        managed.Remove(state.Id);
        Workspace.RemoveWindow(state.Id);
        Message = $"此窗口已恢复原位，其他窗口继续管理：{reason}";
        return true;
    }

    public bool GoToBookmark(Guid id, DateTimeOffset now)
    {
        var bookmark = Workspace.Bookmarks.FirstOrDefault(entry => entry.Id == id);
        return bookmark is not null && Navigate(bookmark.CameraPosition, now);
    }
    public bool Pan(PointD delta, DateTimeOffset now) => Navigate(Workspace.Camera.Position + delta, now);
    public bool Home(DateTimeOffset now) => Navigate(Workspace.HomePosition, now);
    public bool Back(DateTimeOffset now)
    {
        if (pageSlide is { } slide) return Navigate(slide.Origin, now, recordHistory: false);
        if (Workspace.PreviousView is not { } previous || !IsRunning || busy) return false;
        if (!Navigate(previous, now, recordHistory: false)) return false;
        Workspace.ReturnToPreviousView();
        return true;
    }
    public bool Focus(Guid id, DateTimeOffset now, bool activate = true)
    {
        if (!IsRunning || busy || NavigationSuspended || !managed.TryGetValue(id, out var focusState)) return false;
        if (pageWindows.TryGetValue(id, out var page)) return FocusPageWindow(focusState, page, now, activate);
        if (focusState.Suspended) return RestoreForFocus(focusState, now, activate);
        if (focusState.ParkedInStack) return RequestStackActivation(id, activate);
        var target = Workspace.GetWindow(id);
        if (!Workspace.CanShowOn(target, ActiveDisplay)
            && (ResolveWindowDisplay(target, focusState.DisplayIdentity) is not { } display || !SelectDisplay(display.Identity))) return false;
        if (!Navigate(FocusPosition(target.Bounds), now, recordHistory: true, focusOnActive: id)
            || !managed.TryGetValue(id, out var focused)) return false;
        activation = activate ? id : null;
        if (focused.Deadline is null) CompleteActivation();
        return true;
    }

    public bool CycleWindow(int direction, DateTimeOffset now, bool animate = false)
    {
        if (!IsRunning || busy || NavigationSuspended || direction == 0 || managed.Count == 0) return false;
        var ids = Workspace.Windows.Select(w => w.Id).Where(id => managed.TryGetValue(id, out var state)
            && (!state.Suspended || pageWindows.ContainsKey(id))).ToArray();
        if (ids.Length == 0) return false;
        var index = Array.IndexOf(ids, activation ?? cycleTarget ?? ActiveWindowId ?? Guid.Empty);
        var next = index < 0 ? direction > 0 ? 0 : ids.Length - 1 : (index + Math.Sign(direction) + ids.Length) % ids.Length;
        if (animate && !Workspace.IsPaged(ActiveDisplay) && !pageWindows.ContainsKey(ids[next]) && !managed[ids[next]].ParkedInStack)
        {
            var target = Workspace.GetWindow(ids[next]);
            var origin = focusMotion?.Origin ?? Workspace.Camera.Position;
            focusMotion = new(ids[next], Workspace.Camera.Position, FocusPosition(target.Bounds), origin, now);
            activation = null; cycleTarget = ids[next]; return true;
        }
        var accepted = Focus(ids[next], now);
        if (accepted) cycleTarget = ids[next];
        return accepted;
    }
    private PointD FocusPosition(RectD bounds) => Workspace.IsPaged(ActiveDisplay)
        ? Workspace.PageArea(Workspace.PageAt(bounds.Center)).Position : Workspace.Camera.CenterOn(bounds).Position;
    private bool TryPlaceNewWindow(SizeD size, DisplayMonitor source, IReadOnlyList<CanvasWindow> windows,
        out RectD bounds, out DisplayMonitor display)
    {
        var canvas = Workspace.CanvasIdFor(source);
        var occupied = windows.Where(window => window.CanvasId == canvas).Select(window => window.Bounds).ToArray();
        foreach (var monitor in layout.Monitors.Where(m => Workspace.CanvasIdFor(m) == canvas).OrderByDescending(m => m == source))
        {
            var viewport = Workspace.CameraFor(monitor).Bounds;
            if (NearbyWindowPlacement.TryPlace(size, viewport, occupied, out bounds) && NearbyWindowPlacement.FitsInside(bounds, viewport))
            { display = monitor; return true; }
        }
        display = source;
        return NearbyWindowPlacement.TryPlace(size, Workspace.CameraFor(source).Bounds, occupied, out bounds);
    }

    private bool ApplyCamera(PointD camera, DateTimeOffset now, bool recordHistory, Guid? focusOnActive = null, bool pageFrame = false)
    {
        if (!pageFrame && Workspace.IsPaged(ActiveDisplay)) camera = Workspace.PageArea(PageAtCameraPosition(camera)).Position;
        if (nativeDrag is not null || projectionHandoff is not null || pendingLayout is not null || restoringWindow is not null || HasPageWindowOperation
            || AwaitingMixedDpiMove || AwaitingRegion || externalPlacements.Count != 0 || pendingNativeTransfer is not null) return false;
        var translations = new List<WindowTranslation>();
        var plans = new Dictionary<Guid, WindowPlacementPlan>();
        var projectors = Projectors(camera);
        foreach (var window in Workspace.Windows)
        {
            var state = managed[window.Id];
            if (state.Suspended || explicitThrow?.Window == state.Id) continue;
            if (!TryPlanPlacement(window.Bounds, state, projectors, out var plan,
                window.Id == focusOnActive && Workspace.CanShowOn(window, ActiveDisplay) ? Workspace.ActiveDisplay : null,
                stayOnOwner: true, canvasId: window.CanvasId))
            { Message = "目标位置无法安全投影；相机未改变。"; return false; }
            plans.Add(window.Id, plan!);
        }
        foreach (var pair in plans)
        {
            var plan = pair.Value;
            var state = managed[pair.Key];
            if (plan.DisplayIdentity is { } owner) state.DisplayIdentity = owner;
            // A queued request already owns its target. Its observation/timeout
            // path remains active when consecutive frames round to the same pixels.
            if ((state.Desired ?? state.Observed) != plan.PhysicalBounds || state.Clip != plan.Clip)
            {
                state.Expected.Add(state.Observed);
                if (state.Desired is { } prior) state.Expected.Add(prior);
                state.Expected.Add(plan.PhysicalBounds);
                if (state.Expected.Count > 128) { PauseInternal("移动请求积压，已暂停恢复。"); return false; }
                state.Desired = plan.PhysicalBounds;
                state.Deadline ??= now.AddMilliseconds(1500);
                translations.Add(PrepareProjectionMove(state, plan));
            }
            else state.Desired ??= plan.PhysicalBounds;
            state.Parked = plan.IsParked;
        }
        if (translations.Count > 0 && !SubmitCameraMoves(translations)) return false;
        if (pageFrame)
        {
            // A frame projects the viewport without publishing another page or toggling fullscreen windows.
            Workspace.SetCameraFramePosition(camera);
            return true;
        }
        if (recordHistory) Workspace.NavigateTo(camera); else Workspace.SetCameraPosition(camera);
        return UpdatePageWindowVisibility(now, lastForeground);
    }

    private bool SubmitCameraMoves(IReadOnlyList<WindowTranslation> translations)
    {
        var byRecovery = managed.Values.ToDictionary(window => window.RecoveryId);
        // Preserve the fast batch for unchanged-size moves. Size, DPI and shape
        // changes can reject independently and have a single-window fallback.
        var plain = translations.Where(move => move.Region is null && move.Kind == WindowMotionKind.Translation
            && byRecovery[move.RecoveryId].Crossing is null).ToList();
        while (plain.Count > 0)
        {
            var result = motion.RequestBatch(recovery!, plain);
            if (result.Accepted) break;
            if (result.FailedRecoveryId is { } rejected && plain.RemoveAll(move => move.RecoveryId == rejected) == 1
                && RecoverProjectionWindow(byRecovery[rejected], result.Detail)) continue;
            PauseInternal($"窗口拒绝平移，已暂停：{result.Detail}");
            return false;
        }
        foreach (var move in translations)
        {
            var state = byRecovery[move.RecoveryId];
            if (move.Region is null && move.Kind == WindowMotionKind.Translation && state.Crossing is null) continue;
            string failure;
            try
            {
                var result = motion.RequestBatch(recovery!, [move]);
                if (result.Accepted) continue;
                failure = result.Detail;
            }
            catch (Exception error) when (IsExpected(error)) { failure = error.Message; }
            if (RecoverProjectionWindow(state, failure)) continue;
            PauseInternal($"窗口投影或原位恢复失败，已暂停：{failure}");
            return false;
        }
        return true;
    }

    public void Observe(WindowCatalogSnapshot snapshot, nint foreground, DateTimeOffset now)
    {
        if (busy || disposed) return;
        if (pendingNativeTransfer is not null)
        {
            try { AdvanceNativeTransfer(snapshot, now); }
            catch (Exception error) when (IsExpected(error)) { Pause($"跨屏投放未能确认，已暂停恢复：{error.Message}"); }
            if (!IsRunning || disposed) return;
        }
        busy = true;
        try
        {
            var byHandle = snapshot.Entries.ToDictionary(entry => entry.Observation.Handle);
            if (!CheckPendingLayout(byHandle, now) || !PruneClosed(byHandle, foreground) || !IsRunning) return;
            if (!ObservePageWindows(byHandle, foreground, now)) return;
            // Temporarily unavailable windows retain their recovery ownership and world geometry.
            foreach (var state in managed.Values)
                if (byHandle.TryGetValue(state.Identity.Handle, out var hidden) && hidden.Id == state.Id && hidden.Observation.Identity == state.Identity
                    && hidden.Observation.IsAlive && IsTemporarilyUnavailable(hidden.Observation, state))
                {
                    externalPlacements.Remove(state.Id);
                    RememberTemporaryState(state, hidden, now);
                    if (state.Identity.Handle == lastForeground) lastForeground = foreground;
                }
            foreach (var entry in snapshot.Entries)
            {
                var observation = entry.Observation;
                if (observation is { IsAlive: true, IsVisible: true, IsCloaked: not true, IsOnCurrentDesktop: not false }
                    && observation.OwnerHandle != 0 && observation.ClassName != "#32768"
                    && HasBlockedManagedOwner(observation.OwnerHandle, byHandle))
                { PauseInternal("检测到受管窗口被模态弹窗禁用，已暂停并恢复窗口以便完成交互。"); return; }
            }
            // Foreground is handled before geometry: shells/apps may reposition an activated parked window.
            var active = managed.Values.FirstOrDefault(window => window.Identity.Handle == foreground);
            if (foreground != lastForeground && focusMotion is not null) CancelCameraTransition();
            if (foreground != lastForeground && active?.Id != cycleTarget) cycleTarget = null;
            ActiveWindowId = active is { Suspended: false, ParkedInStack: false } ? active.Id : null;
            if (!NavigationSuspended && !HasPageTransition && pendingLayout is null && restoringWindow is null && pendingNativeTransfer is null && !HasPageWindowOperation
                && !AwaitingMixedDpiMove
                && foreground != lastForeground && active is not null && (active.Parked || active.Suspended))
            {
                var window = Workspace.GetWindow(active.Id);
                if (byHandle.TryGetValue(foreground, out var activated) && activated.Id == active.Id
                    && activated.Observation.Identity == active.Identity && activated.Admission.IsAdmitted
                    && !IsTemporarilyUnavailable(activated.Observation, active) && !activated.Observation.IsTopMost
                    && activated.Observation.Bounds is { } current && current.Size == active.Observed.Size
                    && (active.Parked || current == active.Observed.ToRectD()))
                {
                    // Shell activation may move an offscreen window before its foreground event arrives.
                    // Accept that physical intermediate location without changing the logical layout.
                    active.Observed = new(checked((int)current.Position.X), checked((int)current.Position.Y),
                        checked((int)current.Right), checked((int)current.Bottom));
                    if (active.Suspended) { active.Suspended = false; active.Minimized = false; active.Desired = null; }
                    activation = null;
                    if (active.ParkedInStack)
                    {
                        active.Desired = active.Observed;
                        if (!RequestStackActivation(active.Id, activate: true)
                            && !ApplyCamera(Workspace.Camera.Position, now, recordHistory: false)) return;
                    }
                    else
                    {
                        if (!Workspace.CanShowOn(window, ActiveDisplay) && ResolveWindowDisplay(window, active.DisplayIdentity) is { } display)
                            Workspace.SelectDisplay(display.Identity);
                        if (!ApplyCamera(FocusPosition(window.Bounds), now, recordHistory: true, active.Id)) return;
                        if (managed.ContainsKey(active.Id)) ActiveWindowId = active.Id;
                    }
                }
            }
            lastForeground = foreground;
            foreach (var state in managed.Values.ToArray())
            {
                if (state.Suspended && byHandle.TryGetValue(state.Identity.Handle, out var hidden) && hidden.Id == state.Id
                    && hidden.Observation.Identity == state.Identity && IsTemporarilyUnavailable(hidden.Observation, state)) continue;
                if (!byHandle.TryGetValue(state.Identity.Handle, out var entry) || entry.Id != state.Id
                    || entry.Observation.Identity != state.Identity
                    || !AdmittedWhileManaged(entry)
                    || entry.Observation.IsMaximized || entry.Observation.IsTopMost)
                {
                    PauseInternal("受管理窗口的身份或状态无法核验，已暂停恢复。"); return;
                }
                if (entry.Observation.Bounds is not { Size.IsPositive: true } bounds)
                { PauseInternal("受管理窗口的矩形无法核验，已暂停恢复。"); return; }
                var actual = PixelBounds(bounds);
                var world = Workspace.GetWindow(state.Id);
                if (explicitThrow?.Window == state.Id)
                {
                    if (actual != state.Observed && !RestoreFoldedWindow()) return;
                    if (explicitThrow?.Window == state.Id) continue;
                }
                if (nativeDrag?.Window == state.Id)
                {
                    if (liveDragPhysical != actual) NativeDragVisualRevision++;
                    liveDragPhysical = actual;
                    if (world.Title != entry.Observation.Title) Workspace.UpsertWindow(world with { Title = entry.Observation.Title });
                    continue;
                }
                if (pendingNativeTransfer?.Drag.Window == state.Id) continue;
                if (state.Suspended)
                {
                    if (HasPageTransition || pendingLayout is not null || AwaitingMixedDpiMove || HasPageWindowOperation
                        || externalPlacements.Count != 0 || pendingNativeTransfer is not null
                        || restoringWindow is { } waiting && waiting.Id != state.Id) continue;
                    var externalRestore = !workspaceRestoring && restoringWindow is null && !state.Parked && !state.CaptureOrdinaryPageBounds
                        && actual != state.Observed && !state.Minimized;
                    world = CaptureOrdinaryPageBounds(state, world, actual);
                    state.Suspended = false; state.Minimized = false;
                    if (externalRestore) QueueExternalPlacement(state, bounds, now);
                    else { state.Observed = actual; state.Desired = null; }
                    if (restoringWindow is { } restore)
                    {
                        restoringWindow = null;
                        if (state.ParkedInStack && RequestStackActivation(state.Id, restore.Activate))
                            state.Desired = actual;
                        else
                        {
                            if (!ApplyCamera(FocusPosition(world.Bounds), now, recordHistory: true, state.Id)) return;
                            if (!managed.ContainsKey(state.Id)) continue;
                            activation = restore.Activate ? state.Id : null;
                            Message = restore.Activate ? "已恢复窗口，正在定位…" : "已恢复窗口并请求定位。";
                        }
                    }
                    else if (!workspaceRestoring && !externalRestore && !ApplyCamera(Workspace.Camera.Position, now, recordHistory: false)) return;
                }
                if (state.Deadline is not null)
                {
                    var layoutAtObservation = pendingLayout;
                    if (state.Crossing is not null && !ObserveDpiMove(state, actual, now))
                    {
                        if (!IsRunning || !ReferenceEquals(pendingLayout, layoutAtObservation)) return;
                        continue;
                    }
                    if (actual == state.Desired)
                    {
                        if (state.RegionPending)
                        {
                            var allowCorrection = !state.RegionCorrectionAttempted;
                            state.RegionCorrectionAttempted = true;
                            if (!motion.ConfirmWindowRegion(recovery!, state.RecoveryId, actual, state.Clip, allowCorrection))
                            {
                                if (now >= state.Deadline && TryRollbackPendingLayout(now, "目标窗口裁切未在期限内稳定")) return;
                                if (now >= state.Deadline && !RecoverProjectionWindow(state, "窗口裁切区域未能确认。"))
                                { PauseInternal("窗口裁切区域未能确认，已暂停恢复。"); return; }
                                continue;
                            }
                            state.RegionPending = false;
                        }
                        state.Deadline = null; state.Crossing = null; state.Expected.Clear(); state.Observed = actual;
                        CompleteProjectionHandoff(state);
                    }
                    else if (state.Expected.Contains(actual))
                    {
                        if (actual != state.Observed)
                        {
                            state.Observed = actual;
                            if (pendingLayout?.Before is null) state.Deadline = now.AddMilliseconds(1500);
                        }
                        if (now >= state.Deadline)
                        {
                            if (TryRollbackPendingLayout(now, "应用未确认目标矩形或保留了最小尺寸")) return;
                            if (RecoverProjectionWindow(state, "应用未在期限内确认画布移动。")) continue;
                            PauseInternal("窗口移动未在期限内确认，已暂停恢复。"); return;
                        }
                    }
                    else
                    {
                        if (TryRollbackPendingLayout(now, "应用调整了目标窗口位置或尺寸")) return;
                        if (RecoverProjectionWindow(state, "应用未确认画布预期的矩形。")) continue;
                        PauseInternal("移动期间出现意外位置或尺寸，已暂停恢复。"); return;
                    }
                }
                else if (actual != state.Observed || externalPlacements.ContainsKey(state.Id))
                {
                    if (pendingLayout?.Targets.Any(w => w.Id == state.Id) == true)
                    {
                        if (TryRollbackPendingLayout(now, "布局确认期间窗口再次移动")) return;
                        PauseInternal("布局确认期间窗口再次移动，已暂停恢复。"); return;
                    }
                    if (state.Parked && !layout.Monitors.Any(monitor => WindowPlacementPlanner.Intersects(actual, monitor.Bounds)))
                    {
                        if (RecoverProjectionWindow(state, "离屏窗口被外部移动。")) continue;
                        PauseInternal("离屏窗口被外部移动，已暂停恢复。"); return;
                    }
                    if (!ObserveExternalPlacement(state, actual, now)) return;
                    if (!managed.ContainsKey(state.Id)) continue;
                    world = Workspace.GetWindow(state.Id);
                }
                Workspace.UpsertWindow(world with { Title = entry.Observation.Title });
            }
            CompletePendingLayout();
            if (!NavigationSuspended && !HasPageTransition && !UpdatePageWindowVisibility(now, foreground)) return;
            CompleteActivation();
        }
        catch (Exception exception) when (IsExpected(exception)) { PauseInternal($"同步失败：{exception.Message}"); }
        finally { ExitBusy(); }
    }

    private bool PruneClosed(IReadOnlyDictionary<nint, InspectedWindow> entries, nint foreground)
    {
        foreach (var candidate in managed.Values.ToArray())
        {
            if (entries.TryGetValue(candidate.Identity.Handle, out var current) && current.Observation.IsAlive
                && (current.Id is null || current.Id == candidate.Id) && (current.Observation.Identity is null || current.Observation.Identity == candidate.Identity)) continue;
            if (recovery is not null && !recovery.ReleaseStaleOwnership(candidate.RecoveryId))
            { PauseInternal("窗口从目录消失但仍有原生所有权，已暂停核验。"); return false; }
            if (candidate.Identity.Handle == lastForeground) lastForeground = foreground;
            ForgetManagedWindow(candidate.Id);
        }
        return true;
    }

    private void ForgetManagedWindow(Guid id)
    {
        if (focusMotion?.Target == id) CancelCameraTransition();
        if (nativeDrag?.Window == id) ClearNativeDrag();
        if (pendingNativeTransfer?.Drag.Window == id) pendingNativeTransfer = null;
        if (explicitThrow?.Window == id) explicitThrow = null;
        if (projectionHandoff?.Window == id) projectionHandoff = null;
        if (activation == id) activation = null;
        if (restoringWindow?.Id == id) { restoringWindow = null; Message = "正在恢复的窗口已关闭。"; }
        if (cycleTarget == id) cycleTarget = null;
        Workspace.RemoveWindow(id);
        managed.Remove(id);
        externalPlacements.Remove(id);
        pageWindows.Remove(id);
        InvalidateArrangementFor(id);
        if (ActiveWindowId == id) ActiveWindowId = null;
    }

    private bool CompleteActivation()
    {
        if (activation is not { } id || !managed.TryGetValue(id, out var target) || target.Suspended || target.Deadline is not null) return false;
        activation = null;
        if (target.ParkedInStack) return false;
        var activated = motion.RequestActivation(recovery!, target.RecoveryId);
        Message = activated
            ? "已定位并请求激活目标窗口。" : "已定位目标；Windows 未允许激活，请点击窗口。";
        return activated;
    }

    private bool HasBlockedManagedOwner(nint owner, Dictionary<nint, InspectedWindow> entries)
    {
        var visited = new HashSet<nint>();
        while (owner != 0 && visited.Add(owner) && visited.Count <= 32 && entries.TryGetValue(owner, out var entry))
        {
            if (entry.Id is { } id && managed.TryGetValue(id, out var window) && window.Identity == entry.Observation.Identity)
                return entry.Observation.IsEnabled == false;
            owner = entry.Observation.OwnerHandle;
        }
        return false;
    }
    public void Pause(string reason = "已暂停并恢复原始窗口位置。")
    {
        if (busy) return;
        busy = true; try { PauseInternal(reason); } finally { ExitBusy(); }
    }
    private void PauseInternal(string reason)
    {
        // A failed/inherited journal is no longer owned by this session. Repeated pause/exit must
        // not announce success without performing recovery or checking its durable outcome.
        if (recovery is null && Status is CanvasSessionStatus.RecoveryRequired or CanvasSessionStatus.Idle) return;
        LastPauseReason ??= reason;
        pageWindows.Clear();
        externalPlacements.Clear();
        pendingNativeTransfer = null;
        explicitThrow = committingThrow = null;
        trackingSizes.Clear();
        lastArrangement = null; pendingLayout = null; restoringWindow = null; ClearNativeDrag(); projectionHandoff = null; arrangementOwner = new();
        CancelCameraTransition();
        ResetPageTransition();
        activation = null;
        foreach (var state in managed.Values) { state.Deadline = null; state.Crossing = null; state.Expected.Clear(); }
        try
        {
            var result = recovery?.RecoverAll();
            Status = result is { IsComplete: false } ? CanvasSessionStatus.RecoveryRequired : CanvasSessionStatus.Paused;
            Message = reason + (result is { IsComplete: false } ? $" 仍有 {result.Remaining} 项待恢复，请打开恢复日志。" : "");
        }
        catch (Exception exception) when (IsExpected(exception))
        { Status = CanvasSessionStatus.RecoveryRequired; Message = $"{reason} 恢复日志已保留：{exception.Message}"; }
        finally { recovery?.Dispose(); recovery = null; }
    }
    public bool MatchesDisplay(DisplayLayout current) => layout.Monitors.Count == current.Monitors.Count
        && layout.Monitors.All(previous => current.Monitors.Contains(previous));
    public bool ReconfigureDisplay(DisplayLayout current)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (busy || IsRunning) return false;
        var nextPlanner = new WindowPlacementPlanner(current.CanvasWorkArea, current.Monitors.Select(m => m.Bounds), current.Monitors.Select(m => m.WorkArea));
        var previous = layout;
        var beforeViews = Workspace.CaptureCanvasViews(previous);
        layout = current; planner = nextPlanner;
        mixedDpiActive = current.HasMixedDpi;
        Workspace.ConfigureDisplays(current);
        ReassignWindowCanvases(beforeViews, previous, trustNativeHost: false);
        foreach (var state in managed.Values) state.ParkedInStack = false;
        lastArrangement = null; arrangementOwner = new(); activation = cycleTarget = null;
        return true;
    }
    public bool RecheckAfterExternalRecovery(RecoveryReport report)
    {
        if (disposed || busy || recovery is not null || Status != CanvasSessionStatus.RecoveryRequired
            || report is not { Remaining: 0, Results: { Count: > 0 } }
            || report.Results.Any(result => result is null || result.EntryId == Guid.Empty || !Enum.IsDefined(result.Outcome) || !result.IsTerminal)) return false;
        busy = true;
        try
        {
            using var checkedRecovery = createRecovery();
            if (checkedRecovery.Journal.Entries.Count != 0) return false;
            Status = CanvasSessionStatus.Paused;
            Message = "独立恢复已完成；画布保持暂停，请明确选择并开始。";
            return true;
        }
        catch (Exception error) when (IsExpected(error))
        { Message = $"恢复结果尚未确认，请检查恢复中心：{error.Message}"; return false; }
        finally { ExitBusy(); }
    }
    private static bool IsExpected(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException
        or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or OverflowException;
    private void ThrowIfClosing()
    { if (disposeRequested) throw new InvalidOperationException("会话正在退出，已取消接管。"); }
    private void ExitBusy()
    {
        busy = false;
        if (workspaceEndRequested) { workspaceEndRequested = false; CancelWorkspacePrepared(); SuspendNavigation(false); }
        if (disposeRequested) Dispose();
    }
    public void Dispose()
    {
        if (disposed) return;
        if (busy) { disposeRequested = true; return; }
        disposeRequested = false;
        if (IsRunning || recovery is not null) Pause();
        disposed = true;
    }
}
