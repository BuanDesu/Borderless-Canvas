using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private CanvasArrangementPlan? lastArrangement;
    private sealed record BeforePlacement(PixelRect Bounds, PixelRect? Clip, string Display, bool Parked, bool ParkedInStack);
    private sealed record PendingLayout(IReadOnlyList<CanvasWindow> Targets, CanvasArrangementPlan? Undo, bool PreserveUndo,
        IReadOnlyDictionary<Guid, BeforePlacement>? Before = null, bool RollingBack = false);
    private PendingLayout? pendingLayout;
    private object arrangementOwner = new();
    public bool CanUndoArrangement => IsRunning && !busy && !HasPending && !NavigationSuspended && lastArrangement is { } plan
        && CanvasArrangementPlan.Matches(plan.Targets, Workspace.Windows, exactSet: false) && MatchesStackParking(plan.TargetStackParking);

    private bool MatchesStackParking(IReadOnlyDictionary<Guid, bool>? expected) => expected is null
        || expected.All(pair => managed.TryGetValue(pair.Key, out var state) && state.ParkedInStack == pair.Value);

    public CanvasArrangementPlan? PreviewArrangement(IReadOnlyCollection<Guid> selection, RectD region)
    {
        if (!IsRunning || busy || HasPending) { Message = "请先开始画布，并等待当前移动完成。"; return null; }
        var source = Workspace.Windows;
        if (selection.Any(id => !managed.TryGetValue(id, out var state) || state.Suspended) || !RegionTiling.TryPlan(source, selection, region, out var targets))
        { Message = "请选择有效窗口，或调整整理起点后重试。"; return null; }
        var projectors = Projectors();
        if (targets.Any(w => !TryPlanPlacement(w.Bounds, managed[w.Id], projectors, out _)))
        { Message = "整理位置无法安全投影；窗口未移动。"; return null; }
        return new(arrangementOwner, source, targets, region);
    }

    public IReadOnlyList<CanvasWindow> GetLayoutCandidates()
        => Workspace.Windows.Where(w => managed.TryGetValue(w.Id, out var state) && !state.Suspended).ToArray();

    public (Guid Id, DisplayMonitor Monitor)? GetLayoutForeground(nint handle, NativeWindowIdentity? identity = null)
    {
        var state = managed.Values.FirstOrDefault(w => w.Identity.Handle == handle && !w.Suspended && !w.Parked
            && (identity is null || w.Identity == identity));
        if (state is null) return null;
        var monitor = layout.Monitors.Where(m => WindowPlacementPlanner.Intersects(m.Bounds, state.Observed))
            .OrderByDescending(m => IntersectionArea(m.Bounds, state.Observed)).ThenByDescending(m => m.IsPrimary).FirstOrDefault();
        return monitor is null ? null : (state.Id, monitor);
    }

    private static long IntersectionArea(PixelRect a, PixelRect b)
        => ((long)Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left))
            * ((long)Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));

    public CanvasArrangementPlan? PreviewLayout(DisplayMonitor monitor, WindowLayoutTemplate template, IReadOnlyList<Guid?> assignments)
    {
        if (!IsRunning || busy || HasPending) { Message = "请先开始画布，并等待当前移动完成。"; return null; }
        if (!layout.Monitors.Contains(monitor)) return null;
        var slots = LayoutSlotFrames(monitor, template);
        var chosen = assignments.OfType<Guid>().ToArray();
        if (slots.Count == 0 || assignments.Count != slots.Count || template == WindowLayoutTemplate.Snap && chosen.Length != 1
            || chosen.Distinct().Count() != chosen.Length
            || chosen.Any(id => !managed.TryGetValue(id, out var state) || state.Suspended))
        { Message = "请为有效的不同窗口选择布局槽。"; return null; }
        var source = Workspace.Windows;
        var byId = source.ToDictionary(w => w.Id);
        var projectors = Projectors();
        var targets = new List<CanvasWindow>();
        for (var index = 0; index < slots.Count; index++)
        {
            if (assignments[index] is not { } id) continue;
            var bounds = slots[index];
            var state = managed[id];
            if (!TryPlanPlacement(bounds, state, projectors, out var target, monitor.Identity))
            { Message = "布局位置无法安全投影；窗口未移动。"; return null; }
            if (template != WindowLayoutTemplate.Snap && !FitsWindowMinimum(state, target!))
            { Message = $"「{byId[id].Title}」的最小尺寸超过此槽；原布局保留。"; return null; }
            targets.Add(byId[id] with { Bounds = bounds });
        }
        return DisplayArrangement(source, targets, monitor, allowResize: true, template: template, assignments: assignments);
    }

    public IReadOnlyList<RectD> LayoutSlotFrames(DisplayMonitor monitor, WindowLayoutTemplate template)
    {
        var mapper = Workspace.MapperFor(monitor);
        if (template == WindowLayoutTemplate.Snap)
        {
            var area = mapper.TryProjectWindow(mapper.Camera.Bounds, out var physical) ? physical : monitor.WorkArea;
            return WindowLayout.Slots(template, area).Select(mapper.PhysicalToWorld).ToArray();
        }
        var count = WindowLayout.Slots(template, monitor.WorkArea).Count;
        if (count == 0 || !FibonacciTiling.FromTemplate(template, new Guid?[count]).TrySlots(mapper.Camera.Bounds, null, out var slots))
            return [];
        // Template assignments and saved groups index quadrants by row, while
        // traversal of the split tree visits the entire left column first.
        return template == WindowLayoutTemplate.Quadrants
            ? [slots[0].Bounds, slots[2].Bounds, slots[1].Bounds, slots[3].Bounds]
            : slots.Select(slot => slot.Bounds).ToArray();
    }

    public CanvasArrangementPlan? PreviewDisplayMove(Guid id, DisplayDirection direction)
    {
        if (!IsRunning || busy || HasPending || !managed.TryGetValue(id, out var state) || state.Suspended || state.Parked)
        { Message = "请先选择可移动的受管普通窗口。"; return null; }
        var from = GetLayoutForeground(state.Identity.Handle, state.Identity)?.Monitor;
        var to = from is null ? null : layout.FindAdjacent(from, direction);
        if (from is null || to is null) { Message = "该方向没有相邻显示器。"; return null; }
        var window = Workspace.GetWindow(id);
        var shift = window.Bounds.Position - Workspace.CameraFor(from).Position;
        var view = Workspace.CameraFor(to).Bounds;
        if (window.Bounds.Size.Width > view.Size.Width || window.Bounds.Size.Height > view.Size.Height)
        { Message = "目标屏幕工作区放不下当前尺寸的窗口。"; return null; }
        var position = new PointD(Math.Clamp(shift.X, 0, view.Size.Width - window.Bounds.Size.Width),
            Math.Clamp(shift.Y, 0, view.Size.Height - window.Bounds.Size.Height));
        var bounds = new RectD(view.Position + position, window.Bounds.Size);
        if (!TryPlanPlacement(bounds, state, Projectors(), out _, to.Identity))
        { Message = "跨屏位置无法安全投影。"; return null; }
        return DisplayArrangement(Workspace.Windows, [window with { Bounds = bounds }], to);
    }

    private CanvasArrangementPlan DisplayArrangement(IReadOnlyList<CanvasWindow> source, IReadOnlyList<CanvasWindow> targets,
        DisplayMonitor monitor, bool allowResize = false, WindowLayoutTemplate? template = null, IReadOnlyList<Guid?>? assignments = null)
        => new(arrangementOwner, source, targets.Select(window => window with { CanvasId = Workspace.CanvasIdFor(monitor) }).ToArray(),
            Workspace.CameraFor(monitor).Bounds, Workspace.CameraFor(monitor).Position,
            allowResize, monitor.Identity, targets.ToDictionary(window => window.Id, window => managed[window.Id].DisplayIdentity),
            template: template, assignments: assignments);

    public bool ArrangementHasChanges(CanvasArrangementPlan? plan) => plan is not null && (plan.ChangedCount > 0
        || plan.IsTiling && plan.Targets.Count > 0
        || plan.Targets.Any(window => (plan.TargetDisplays?.GetValueOrDefault(window.Id) ?? plan.LayoutDisplay) is { } destination
            && managed.TryGetValue(window.Id, out var state) && !SameDisplay(state.DisplayIdentity, destination)));

    public bool ApplyArrangement(CanvasArrangementPlan plan, DateTimeOffset now)
        => ApplyArrangement(plan, now, null);

    private bool ApplyArrangement(CanvasArrangementPlan plan, DateTimeOffset now, PixelRect? dragOrigin, Guid? dragWindow = null,
        PixelRect? dragOriginClip = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!IsRunning || busy || HasPending || NavigationSuspended) { Message = "请等待当前移动或总览结束后再整理。"; return false; }
        if (!ReferenceEquals(plan.Owner, arrangementOwner) || !CanvasArrangementPlan.Matches(plan.Source, Workspace.Windows, exactSet: true)
            || !MatchesStackParking(plan.PreviousStackParking)
            || plan.LayoutDisplay is { } display && (layout.Monitors.FirstOrDefault(m => SameDisplay(m.Identity, display)) is not { } monitor
                || plan.LayoutCamera != Workspace.CameraFor(monitor).Position)
            || plan.ExpectedCameras?.Any(expected => layout.Monitors.FirstOrDefault(m => SameDisplay(m.Identity, expected.Key)) is not { } mapped
                || Workspace.CameraFor(mapped).Position != expected.Value) == true)
        { Message = "预览后窗口布局已经改变，请重新预览整理。"; return false; }
        if (!ArrangementHasChanges(plan))
        { Message = "所选窗口已经位于该整理布局。"; return false; }
        return MoveArrangement(plan.Targets, now, plan, verify: true,
            plan.AllowResize, plan.LayoutDisplay, dragOrigin: dragOrigin, targetDisplays: plan.TargetDisplays, tileTransaction: plan.IsTiling,
            dragWindow: dragWindow, dragOriginClip: dragOriginClip, stackParking: plan.TargetStackParking);
    }

    public bool UndoArrangement(DateTimeOffset now)
    {
        if (!CanUndoArrangement) { Message = "没有可撤销的整理，或相关窗口已经改变。"; return false; }
        var plan = lastArrangement!;
        return MoveArrangement(plan.Before, now, null, verify: true,
            plan.AllowResize, preferred: plan.PreviousDisplays, tileTransaction: plan.IsTiling, stackParking: plan.PreviousStackParking);
    }

    private bool MoveArrangement(IReadOnlyList<CanvasWindow> targets, DateTimeOffset now, CanvasArrangementPlan? undo, bool verify, bool allowResize,
        string? destination = null, IReadOnlyDictionary<Guid, string>? preferred = null, bool preserveUndo = false, PixelRect? dragOrigin = null,
        IReadOnlyDictionary<Guid, string>? targetDisplays = null, bool tileTransaction = false, Guid? dragWindow = null,
        PixelRect? dragOriginClip = null, IReadOnlyDictionary<Guid, bool>? stackParking = null)
    {
        // Preflight every target before altering desired state or submitting any native movement.
        var plans = new Dictionary<Guid, WindowPlacementPlan>();
        var projectors = Projectors();
        foreach (var window in targets)
        {
            if (!managed.TryGetValue(window.Id, out var state) || state.Suspended)
            { Message = "目标位置无法安全投影；窗口未移动。"; return false; }
            var parkInStack = stackParking?.GetValueOrDefault(window.Id) ?? state.ParkedInStack;
            if (!TryPlanPlacement(window.Bounds, state, projectors, out var plan, targetDisplays?.GetValueOrDefault(window.Id) ?? destination,
                preferred?.GetValueOrDefault(window.Id), canvasId: window.CanvasId, parkInStack: parkInStack))
            { Message = "目标位置无法安全投影；窗口未移动。"; return false; }
            if (!parkInStack && (tileTransaction || Workspace.GetWindow(window.Id).CanvasId != window.CanvasId)
                && !FitsTilingMinimum(state, window.Bounds, plan!, window.CanvasId))
            { Message = $"「{window.Title}」的最小尺寸超过此槽；原布局保留。"; return false; }
            plans.Add(window.Id, plan!);
        }
        busy = true;
        try
        {
            activation = cycleTarget = null;
            var crossesCanvas = targets.Any(target => Workspace.GetWindow(target.Id).CanvasId != target.CanvasId);
            var before = tileTransaction || crossesCanvas || dragWindow is not null || committingThrow is not null ? plans.Keys.ToDictionary(id => id, id =>
            {
                var state = managed[id];
                var folded = committingThrow is { } transfer && transfer.Window == id ? transfer : null;
                var origin = dragWindow is null || dragWindow == id ? dragOrigin : null;
                var clip = folded is not null ? folded.OriginalClip : origin is not null ? dragOriginClip : state.Clip;
                return new BeforePlacement(origin ?? folded?.Physical ?? state.Observed, clip, state.DisplayIdentity, state.Parked, state.ParkedInStack);
            }) : null;
            if (before is not null) pendingLayout = new(targets, undo, preserveUndo, before);
            var translations = new List<WindowTranslation>();
            foreach (var (id, plan) in plans)
            {
                var state = managed[id]; state.Parked = plan.IsParked;
                state.ParkedInStack = stackParking?.GetValueOrDefault(id) ?? state.ParkedInStack;
                if (plan.DisplayIdentity is { } owner) state.DisplayIdentity = owner;
                if (verify || state.Observed != plan.PhysicalBounds || state.Clip != plan.Clip)
                {
                    state.Expected.Add(state.Observed); state.Expected.Add(plan.PhysicalBounds);
                    state.Deadline = now.AddMilliseconds(1500);
                    translations.Add(PrepareProjectionMove(state, plan, verify, allowResize && !state.ParkedInStack,
                        dragWindow is null || dragWindow == id ? dragOrigin : null));
                }
                state.Desired = plan.PhysicalBounds;
            }
            if (translations.Count > 0 && motion.RequestBatch(recovery!, translations) is { Accepted: false } failure)
            {
                if (TryRollbackPendingLayout(now, $"窗口拒绝目标布局：{failure.Detail}")) return false;
                PauseInternal($"整理移动被拒绝，已暂停恢复：{failure.Detail}"); return false;
            }
            ThrowIfClosing();
            if (verify || mixedDpiActive && targets.Any(w => managed[w.Id].Crossing is not null))
            {
                pendingLayout ??= new(targets, undo, preserveUndo);
                Message = "正在确认窗口位置与尺寸…";
            }
            else PublishArrangement(targets, undo, preserveUndo);
            return true;
        }
        catch (Exception exception) when (IsExpected(exception)) { PauseInternal($"整理失败，已暂停恢复：{exception.Message}"); return false; }
        finally { ExitBusy(); }
    }

    private void PublishArrangement(IReadOnlyList<CanvasWindow> targets, CanvasArrangementPlan? undo, bool preserveUndo)
    {
        foreach (var target in targets)
        {
            var current = Workspace.GetWindow(target.Id);
            Workspace.UpsertWindow(current with { Bounds = target.Bounds, CanvasId = target.CanvasId });
        }
        if (!preserveUndo)
        {
            var applied = undo ?? lastArrangement;
            lastArrangement = undo;
            if (applied is not null) ArrangementPublished?.Invoke(applied, undo is null);
        }
        Message = preserveUndo ? "已取消跨屏拖动，恢复到开始时的位置。"
            : undo is null ? "已撤销上次整理，恢复整理前的位置和尺寸。" : $"已整理 {targets.Count} 个窗口；可在更多菜单撤销。";
    }

    private bool CheckPendingLayout(IReadOnlyDictionary<nint, InspectedWindow> byHandle, DateTimeOffset now)
    {
        if (pendingLayout is not { } layoutMove) return true;
        foreach (var target in layoutMove.Targets)
        {
            var state = managed[target.Id];
            if (!byHandle.TryGetValue(state.Identity.Handle, out var entry) || entry.Id != state.Id || entry.Observation.Identity != state.Identity
                || !entry.Observation.IsAlive || !entry.Observation.IsVisible || entry.Observation.IsMinimized
                || entry.Observation.IsMaximized || entry.Observation.IsTopMost || IsFullScreen(entry.Observation, state)
                || !AdmittedWhileManaged(entry))
            {
                if (layoutMove.Before is not null && recovery?.ReleaseStaleOwnership(state.RecoveryId) == true)
                {
                    if (!layoutMove.RollingBack && TryRollbackPendingLayout(now, "布局确认期间窗口关闭", state.Id)) return false;
                    if (layoutMove.RollingBack)
                    {
                        ForgetManagedWindow(state.Id);
                        var missing = layoutMove.Targets.Where(window => window.Id != state.Id).ToArray();
                        pendingLayout = missing.Length == 0 ? null : layoutMove with { Targets = missing };
                        return false;
                    }
                }
                PauseInternal("布局确认期间窗口状态改变，已暂停恢复。"); return false;
            }
        }
        return true;
    }

    private void CompletePendingLayout()
    {
        if (pendingLayout is not { } layoutMove || layoutMove.Targets.Any(w => managed[w.Id].Deadline is not null)) return;
        pendingLayout = null;
        if (layoutMove.RollingBack) return;
        PublishArrangement(layoutMove.Targets, layoutMove.Undo, layoutMove.PreserveUndo);
    }

    private bool TryRollbackPendingLayout(DateTimeOffset now, string reason, Guid? closed = null)
    {
        if (pendingLayout is not { RollingBack: false, Before: { } saved } current || recovery is null) return false;
        try
        {
            var moves = new List<WindowTranslation>();
            var unavailable = new List<Guid>();
            foreach (var (id, prior) in saved)
            {
                if (id == closed) { unavailable.Add(id); continue; }
                if (!managed.TryGetValue(id, out var state)) { unavailable.Add(id); continue; }
                if (!recovery.CanMove(state.RecoveryId))
                {
                    if (!recovery.ReleaseStaleOwnership(state.RecoveryId)) return false;
                    unavailable.Add(id);
                    continue;
                }
                if (motion.ReadOwnedBounds(recovery, state.RecoveryId) is not { } actual) return false;
                if (state.Desired is { } expected) state.Expected.Add(expected);
                state.Expected.Add(actual); state.Expected.Add(prior.Bounds);
                state.Crossing = null;
                state.Observed = actual; state.Parked = prior.Parked; state.ParkedInStack = prior.ParkedInStack; state.DisplayIdentity = prior.Display;
                state.Deadline = now.AddMilliseconds(1500);
                moves.Add(PrepareProjectionMove(state, new(prior.Bounds, prior.Parked, prior.Display, prior.Clip), validateSource: true,
                    resizeLayout: true));
                state.Desired = prior.Bounds;
            }
            if (!motion.RequestBatch(recovery, moves).Accepted) return false;
            foreach (var id in unavailable) ForgetManagedWindow(id);
            var targets = current.Targets.Where(window => !unavailable.Contains(window.Id)).ToArray();
            pendingLayout = targets.Length == 0 ? null : current with { Targets = targets, RollingBack = true };
            Message = $"{reason}。已请求还原编辑前的窗口位置和尺寸，原平铺树保留。";
            return true;
        }
        catch (Exception error) when (IsExpected(error)) { return false; }
    }
    private void InvalidateArrangementFor(Guid id)
    { if (lastArrangement?.Targets.Any(w => w.Id == id) == true) lastArrangement = null; }
}
