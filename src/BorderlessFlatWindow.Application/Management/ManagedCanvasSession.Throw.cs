using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private sealed record FoldedWindow(Guid Window, NativeWindowIdentity Identity, PixelRect Physical, PixelRect? OriginalClip, PointD LogicalGrab);
    private FoldedWindow? explicitThrow, committingThrow;
    public bool HasExplicitThrow => explicitThrow is not null;

    public IReadOnlyList<NativeWindowIdentity> ThrowCandidates()
        => !IsRunning ? [] : managed.Values.Where(state => !state.Suspended
            && state.Deadline is null).Select(state => state.Identity).ToArray();

    public bool BeginExplicitThrow(NativeWindowIdentity identity, PointD grab, out Guid id, Guid mirrorId = default)
    {
        id = default;
        if (!CanAcceptCameraNavigation || busy || HasPending || explicitThrow is not null
            || managed.Values.FirstOrDefault(state => state.Identity == identity && !state.Suspended) is not { } window
            || DisplayAt(grab) is not { } display) return false;
        if (mirrorId == Guid.Empty ? window.Parked || !window.Observed.ToRectD().Contains(grab)
            : mirrorId != window.Id || !MirrorProjections().Any(mirror => mirror.Identity == identity
                && SameDisplay(mirror.Display, display.Identity) && mirror.AllowsHandoff && mirror.VisibleBounds.ToRectD().Contains(grab)))
            return false;
        var world = Workspace.GetWindow(window.Id).Bounds;
        var worldGrab = Workspace.MapperFor(display).PhysicalToWorld(grab);
        if (!world.Contains(worldGrab)) return false;
        busy = true;
        try
        {
            StopCameraTransition();
            explicitThrow = new(window.Id, identity, window.Observed, window.Clip, worldGrab - world.Position);
            PixelRect hidden = default;
            if (motion.SetDragRegion(recovery!, window.RecoveryId, window.Observed, hidden)
                && motion.ConfirmWindowRegion(recovery!, window.RecoveryId, window.Observed, hidden, allowCorrection: false))
            {
                window.Clip = hidden;
                id = window.Id;
                return true;
            }
            RestoreFoldedWindow();
            return false;
        }
        catch (Exception error) when (IsExpected(error))
        {
            RestoreFoldedWindow();
            Message = $"无法折叠所选窗口：{error.Message}";
            return false;
        }
        finally { ExitBusy(); }
    }

    public bool CompleteExplicitThrow(CanvasArrangementPlan plan, DateTimeOffset now)
    {
        if (explicitThrow is not { } folded || !plan.Targets.Any(window => window.Id == folded.Window)) return false;
        explicitThrow = null;
        committingThrow = folded;
        try
        {
            if (ApplyArrangement(plan, now)) return true;
            // A partially submitted tiling edit already owns the rollback.
            if (IsRunning && pendingLayout is null)
            {
                explicitThrow = folded;
                CancelExplicitThrow(now);
            }
            return false;
        }
        finally { committingThrow = null; }
    }

    public void CancelExplicitThrow(DateTimeOffset now)
    {
        if (busy || explicitThrow is null) return;
        busy = true;
        try
        {
            if (RestoreFoldedWindow() && IsRunning)
                ApplyCamera(Workspace.Camera.Position, now, recordHistory: false);
        }
        finally { ExitBusy(); }
    }

    private bool RestoreFoldedWindow()
    {
        if (explicitThrow is not { } folded) return true;
        explicitThrow = null;
        if (!managed.TryGetValue(folded.Window, out var state) || state.Identity != folded.Identity) return true;
        try
        {
            if (recovery?.CanMove(state.RecoveryId) != true) return true; // A later observation verifies an exited window.
            if (motion.ReadOwnedBounds(recovery, state.RecoveryId) is { } actual
                && motion.SetDragRegion(recovery, state.RecoveryId, actual, folded.OriginalClip)
                && motion.ConfirmWindowRegion(recovery, state.RecoveryId, actual, folded.OriginalClip, allowCorrection: false))
            {
                state.Clip = folded.OriginalClip;
                return true;
            }
        }
        catch (Exception error) when (IsExpected(error)) { Message = error.Message; }
        PauseInternal("投放取消后窗口区域未能确认，已暂停并尝试还原接管前状态。");
        return false;
    }
}
