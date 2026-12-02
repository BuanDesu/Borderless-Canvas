using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed record CanvasMirror(Guid WindowId, NativeWindowIdentity Identity, string Display,
    PixelRect PhysicalBounds, PixelRect VisibleBounds, RectD SourceFraction, bool AllowsHandoff);

public sealed partial class ManagedCanvasSession
{
    private (Guid Window, string Display)? projectionHandoff;

    public IReadOnlyList<CanvasMirror> MirrorProjections()
    {
        if (!IsRunning || layout.Monitors.Count < 2) return [];
        var projectors = Projectors();
        var result = new List<CanvasMirror>();
        foreach (var window in Workspace.Windows)
        {
            var state = managed[window.Id];
            if (state.Suspended || state.ParkedInStack || explicitThrow?.Window == state.Id || nativeFolded && nativeDrag?.Window == state.Id
                || pendingNativeTransfer?.Drag.Window == state.Id
                || pendingLayout?.Targets.Any(target => target.Id == state.Id && target.CanvasId != window.CanvasId) == true) continue;
            var dragging = nativeDrag?.Window == state.Id;
            var bounds = dragging ? liveDragWorld ?? window.Bounds : window.Bounds;
            var host = dragging ? liveDragDisplay ?? state.DisplayIdentity : state.DisplayIdentity;
            foreach (var display in projectors)
            {
                if (display.CanvasId != window.CanvasId || (!state.Parked && SameDisplay(display.Monitor.Identity, host))
                    || !AreasOverlap(bounds, display.Mapper.Camera.Bounds)
                    || !display.Mapper.TryProjectWindow(bounds, out var physical)
                    || !WindowPlacementPlanner.Intersects(physical, display.Monitor.WorkArea)) continue;
                // Adjacent, aligned projections already show the same native pixels.
                if (!state.Parked && !state.RegionPending && state.Clip is null && (dragging ? liveDragPhysical : state.Observed) == physical) continue;
                var work = display.Monitor.WorkArea;
                var visible = new PixelRect(Math.Max(physical.Left, work.Left), Math.Max(physical.Top, work.Top),
                    Math.Min(physical.Right, work.Right), Math.Min(physical.Bottom, work.Bottom));
                var fraction = new RectD(new((visible.Left - physical.Left) / (double)physical.Width,
                    (visible.Top - physical.Top) / (double)physical.Height),
                    new(visible.Width / (double)physical.Width, visible.Height / (double)physical.Height));
                var allowsHandoff = nativeDrag is null && !HasPageTransition && TryPlanPlacement(bounds, state, projectors, out var plan, display.Monitor.Identity)
                    && plan!.PhysicalBounds == physical;
                result.Add(new(state.Id, state.Identity, display.Monitor.Identity, physical, visible, fraction, allowsHandoff));
            }
        }
        AddPageWindowMirrors(result, projectors);
        return result;
    }

    private static bool AreasOverlap(RectD a, RectD b) => a.Position.X < b.Right && a.Right > b.Position.X
        && a.Position.Y < b.Bottom && a.Bottom > b.Position.Y;

    public bool TryHandoffMirror(CanvasMirror mirror, DateTimeOffset now)
    {
        if (!mirror.AllowsHandoff || !CanAcceptCameraNavigation || busy || HasPending || HasPageTransition || !managed.TryGetValue(mirror.WindowId, out var state)
            || state.Identity != mirror.Identity || state.Suspended || state.ParkedInStack || !state.Parked && SameDisplay(state.DisplayIdentity, mirror.Display)
            || Workspace.GetWindow(mirror.WindowId) is not { } window || window.CanvasId != Workspace.CanvasIdFor(mirror.Display)
            || !TryPlanPlacement(window.Bounds, state, Projectors(), out var plan, mirror.Display, canvasId: window.CanvasId)
            || plan!.PhysicalBounds != mirror.PhysicalBounds) return false;

        busy = true;
        try
        {
            var move = PrepareProjectionMove(state, plan, validateSource: true);
            if (motion.RequestBatch(recovery!, [move]) is { Accepted: false } rejected)
            {
                if (move.Region is not null || move.Kind != WindowMotionKind.Translation || state.Crossing is not null
                    || rejected.FailedRecoveryId is null)
                {
                    if (!RecoverProjectionWindow(state, $"跨屏交接未能提交：{rejected.Detail}"))
                        PauseInternal($"跨屏交接未能提交，已暂停恢复：{rejected.Detail}");
                    return false;
                }
                state.Crossing = null;
                return false;
            }
            state.Expected.Add(state.Observed);
            state.Expected.Add(mirror.PhysicalBounds);
            state.Desired = mirror.PhysicalBounds;
            state.Deadline = now.AddMilliseconds(1500);
            projectionHandoff = (state.Id, mirror.Display);
            return true;
        }
        catch (Exception error) when (IsExpected(error))
        {
            if (!RecoverProjectionWindow(state, $"跨屏交互未确认：{error.Message}"))
                PauseInternal($"跨屏交互未确认，已暂停恢复：{error.Message}");
            return false;
        }
        finally { ExitBusy(); }
    }

    public bool IsMirrorOnDisplay(CanvasMirror mirror) => IsRunning
        && managed.TryGetValue(mirror.WindowId, out var state) && state.Identity == mirror.Identity
        && state.Deadline is null && !state.Suspended && !state.Parked && state.Observed == mirror.PhysicalBounds
        && SameDisplay(state.DisplayIdentity, mirror.Display) && recovery?.CanMove(state.RecoveryId) == true;

    public bool IsHandoffPending(CanvasMirror mirror) => projectionHandoff is { } handoff
        && handoff.Window == mirror.WindowId && SameDisplay(handoff.Display, mirror.Display)
        && managed.TryGetValue(mirror.WindowId, out var state) && state.Identity == mirror.Identity && state.Desired == mirror.PhysicalBounds;

    private void CompleteProjectionHandoff(Managed state)
    {
        if (projectionHandoff is not { } handoff || handoff.Window != state.Id) return;
        state.DisplayIdentity = handoff.Display;
        state.Parked = false;
        projectionHandoff = null;
    }
}
