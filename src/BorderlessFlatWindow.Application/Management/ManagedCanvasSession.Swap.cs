using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed record WindowSwapTarget(Guid Window, NativeWindowIdentity Identity, RectD World, PixelRect Physical,
    string CanvasId, string Display);

public sealed partial class ManagedCanvasSession
{
    public IReadOnlyList<NativeWindowIdentity> OperationCandidates()
        => !IsRunning ? [] : managed.Values.Where(state => !state.Suspended && !state.Parked)
            .Select(state => state.Identity).ToArray();

    public WindowSwapTarget? CaptureSwapTarget(NativeWindowIdentity identity, Guid id = default)
    {
        if (!IsRunning || managed.Values.FirstOrDefault(state => state.Identity == identity
                && !state.Suspended && !state.Parked && (id == Guid.Empty || state.Id == id)) is not { } selected
            || !selected.Observed.IsValid) return null;
        var window = Workspace.GetWindow(selected.Id);
        return new(selected.Id, identity, window.Bounds, selected.Observed, window.CanvasId, selected.DisplayIdentity);
    }

    public WindowSwapTarget? CaptureSwapTarget(Guid id)
        => TryGetIdentity(id, out var identity) ? CaptureSwapTarget(identity, id) : null;

    public bool CanPrepareSwap => CanAcceptCameraNavigation && !busy && !HasPending && !HasCameraTransition && !HasExplicitThrow;

    public CanvasArrangementPlan? PreviewSwap(WindowSwapTarget source, WindowSwapTarget other)
    {
        if (!CanPrepareSwap)
        {
            Message = "正在等待当前操作结束。";
            return null;
        }
        if (source.Window == other.Window || recovery is null)
        {
            Message = "请选择另一扇受管窗口。";
            return null;
        }
        if (!VerifySwapTarget(source) || !VerifySwapTarget(other))
        {
            Message = "窗口已关闭、移动或改变尺寸。请重新发起换位。";
            return null;
        }
        if (source.World == other.World && source.CanvasId == other.CanvasId && SameDisplay(source.Display, other.Display))
        {
            Message = "两扇窗口已在同一位置。";
            return null;
        }
        Message = "窗口目标位置无法安全投影，原位置保留。";
        return PreviewTiling(new Dictionary<Guid, TilingTarget>
        {
            [source.Window] = new(other.World, other.Display, Force: true, CanvasId: other.CanvasId),
            [other.Window] = new(source.World, source.Display, Force: true, CanvasId: source.CanvasId)
        });
    }

    private bool VerifySwapTarget(WindowSwapTarget expected)
    {
        if (CaptureSwapTarget(expected.Identity, expected.Window) != expected
            || !managed.TryGetValue(expected.Window, out var state) || recovery is not { } ownership) return false;
        try
        {
            return ownership.CanMove(state.RecoveryId) && motion.ReadOwnedBounds(ownership, state.RecoveryId) == expected.Physical;
        }
        catch (Exception error) when (IsExpected(error))
        {
            return false;
        }
    }
}
