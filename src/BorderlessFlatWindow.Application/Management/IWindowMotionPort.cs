using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public enum WindowMotionKind { Translation, Layout, DpiCorrection }

public sealed record WindowRegionUpdate(PixelRect? Clip, PixelRect? PreviousClip);
public sealed record WindowTranslation(Guid RecoveryId, PixelRect Target,
    WindowMotionKind Kind = WindowMotionKind.Translation, PixelRect? ExpectedSource = null, uint? ExpectedDpi = null,
    WindowRegionUpdate? Region = null, bool RegionOnly = false);
public sealed record MotionBatchResult(bool Accepted, string Detail, Guid? FailedRecoveryId = null);
public readonly record struct WindowDpi(uint Value, bool IsPerMonitor);
public enum PageVisibilityResult { Declined, Submitted, AlreadyInState, ExclusiveFullscreen }
public interface IWindowMotionPort
{
    MotionBatchResult RequestBatch(RecoverySession recovery, IReadOnlyList<WindowTranslation> translations);
    PixelRect? ReadOwnedBounds(RecoverySession recovery, Guid id) => null;
    SizeD? ReadMinimumTrackingSize(RecoverySession recovery, Guid id, uint targetDpi) => null;
    bool SetDragRegion(RecoverySession recovery, Guid id, PixelRect actual, PixelRect? clip) => clip is null;
    bool RequestActivation(RecoverySession recovery, Guid recoveryId);
    bool RequestRestore(RecoverySession recovery, Guid recoveryId) => false;
    bool CanCapturePageWindow(NativeWindowIdentity identity, bool maximized, PixelRect expected) => false;
    PageVisibilityResult RequestPageVisibility(RecoverySession recovery, Guid recoveryId, bool visible, bool maximized, PixelRect expected)
        => PageVisibilityResult.Declined;
    WindowDpi? ReadWindowDpi(RecoverySession recovery, Guid recoveryId) => null;
    bool ConfirmWindowRegion(RecoverySession recovery, Guid recoveryId, PixelRect target, PixelRect? clip, bool allowCorrection)
        => clip is null;
}
