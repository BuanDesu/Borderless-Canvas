using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Windows;

public sealed partial class GlobalNavigationInput
{
    private sealed record OperationTarget(NativeWindowIdentity Identity, Guid Id);
    private sealed record OperationWheelPress(OperationTarget Target, PointD Origin, nint Foreground)
    {
        internal PointD Last = Origin;
        internal long? RawReleaseAt;
        internal bool Cancelled;
    }

    private OperationWheelPress? operationWheelPress;
    private OperationTarget? swapSource, swapClick;
    private IReadOnlyDictionary<nint, NativeWindowIdentity> operationTargets = new Dictionary<nint, NativeWindowIdentity>();
    private int operationAvailable;
    private long? swapRawReleaseAt;
    private bool lateWheelRelease, lateSwapRelease;
    private bool HasActiveOperationWheel => operationWheelPress is { Cancelled: false };

    public void SetOperationSwapSource(NativeWindowIdentity? source, Guid id = default)
        => Volatile.Write(ref swapSource, source is { } identity ? new(identity, id) : null);

    public bool IsOperationSwapSource(NativeWindowIdentity identity, Guid id)
        => Volatile.Read(ref swapSource) is { } source && source.Identity == identity && source.Id == id;

    public void SetOperationWheelAvailable(bool value) => Volatile.Write(ref operationAvailable, value ? 1 : 0);

    public void SetOperationTargets(IEnumerable<NativeWindowIdentity> targets)
        => Volatile.Write(ref operationTargets, targets.Where(target => target.IsValid).GroupBy(target => target.Handle)
            .Where(group => group.Distinct().Count() == 1).ToDictionary(group => group.Key, group => group.First()));

    private uint OperationModifiers()
        => (Down(0x12) ? 1u : 0) | (Down(0x11) ? 2u : 0) | (Down(0x10) ? 4u : 0)
            | (Down(0x5B) || Down(0x5C) ? 8u : 0);

    private bool CanRouteOperation => available && !overviewOpen && !crosshair && !touchEnabled
        && Volatile.Read(ref operationAvailable) != 0 && !gate.HasHeldButtons
        && throwPress is null && bufferedMirrorPress is null && !Down(4) && !Down(5) && !Down(6)
        && !MenuActive() && InputTime - Volatile.Read(ref heartbeat) <= 1800
        && (!nativeInput || NativeAllowsCanvasGesture());

    private OperationTarget? OperationTargetAt(Point point, bool validateNative = true)
    {
        var hit = nativeInput ? WindowFromPoint(point) : ForegroundWindow;
        var root = hit == 0 ? 0 : nativeInput ? GetAncestor(hit, 2) : hit;
        var mirrors = Volatile.Read(ref mirrorSurfaces).Windows;
        var mirror = mirrors.TryGetValue(root, out var projection) && Contains(projection.VisibleBounds, point) ? projection : null;
        var handle = mirror?.Identity.Handle ?? root;
        if (!Volatile.Read(ref operationTargets).TryGetValue(handle, out var target) || mirror is not null && mirror.Identity != target
            || nativeInput && validateNative && (!IsWindowEnabled(handle)
                || GetWindowThreadProcessId(handle, out var process) == 0 || process != target.ProcessId))
            return null;
        return new(target, mirror?.WindowId ?? default);
    }

    private bool RouteOperationHardware(nuint message, Point physical)
    {
        if (message is not (0x200 or 0x201 or 0x202 or 0x204 or 0x205 or 0x207 or 0x20B)) return false;
        if (lateWheelRelease && message is 0x204 or 0x205)
        {
            lateWheelRelease = false;
            if (message == 0x205) return true;
        }
        if (lateSwapRelease && message is 0x201 or 0x202)
        {
            lateSwapRelease = false;
            if (message == 0x202) return true;
        }
        if (operationWheelPress is null && swapClick is null && Volatile.Read(ref swapSource) is null
            && (message != 0x204 || bindings.OperationWheelModifiers == 0 || OperationModifiers() != bindings.OperationWheelModifiers))
            return false;

        var point = new PointD(physical.X, physical.Y);
        if (operationWheelPress is { } press)
        {
            press.Last = point;
            if (!CanRouteOperation || !OperationTargetIsCurrent(press.Target) || ForegroundWindow != press.Foreground)
                CancelOperationInput();
            if (message == 0x205)
            {
                operationWheelPress = null;
                if (!press.Cancelled) QueueOperation(NavigationInputKind.OperationWheelEnd, point, press.Target, press.Origin);
                return true;
            }
            if (message == 0x204)
            {
                // A new down starts a new pair if a prior physical up was missed.
                CancelOperationInput();
                operationWheelPress = null;
            }
            else if (message is 0x201 or 0x207 or 0x20B)
                CancelOperationInput();
            else if (message == 0x200 && !press.Cancelled)
                QueueOperation(NavigationInputKind.OperationWheelMove, point, press.Target, press.Origin, passThroughWhenFull: true);
        }

        if (swapClick is { } selected && message == 0x202)
        {
            swapClick = null;
            swapRawReleaseAt = null;
            if (Volatile.Read(ref swapSource) is { } source && CanRouteOperation && OperationTargetIsCurrent(source)
                && OperationTargetAt(physical) is { } current && current.Identity == selected.Identity)
                QueueOperation(NavigationInputKind.SwapTargetSelect, point, selected, null);
            return true;
        }
        if (swapClick is not null && message == 0x201)
        {
            swapClick = null;
            swapRawReleaseAt = null;
        }

        if (!CanRouteOperation) return false;
        var modifiers = OperationModifiers();
        if (message == 0x204 && bindings.OperationWheelModifiers != 0 && modifiers == bindings.OperationWheelModifiers && !Down(1)
            && OperationTargetAt(physical) is { } target)
        {
            if (Volatile.Read(ref swapSource) is not null) CancelOperationInput();
            if (!QueueOperation(NavigationInputKind.OperationWheelStart, point, target, point, passThroughWhenFull: true)) return false;
            operationWheelPress = new(target, point, ForegroundWindow);
            return true;
        }
        if (Volatile.Read(ref swapSource) is not { } choosing || modifiers != 0 || Down(2) || !OperationTargetIsCurrent(choosing))
            return false;
        if (message == 0x200)
        {
            var hovered = OperationTargetAt(physical, validateNative: false);
            QueueOperation(NavigationInputKind.SwapTargetMove, point, hovered?.Identity == choosing.Identity ? null : hovered,
                null, passThroughWhenFull: true);
        }
        if (message == 0x201 && OperationTargetAt(physical) is { } candidate && candidate.Identity != choosing.Identity)
        {
            swapClick = candidate;
            return true;
        }
        return false;
    }

    private bool QueueOperation(NavigationInputKind kind, PointD point, OperationTarget? target, PointD? anchor,
        bool passThroughWhenFull = false)
        => Queue(new(kind, point, TargetWindow: target?.Identity.Handle ?? 0, TargetIdentity: target?.Identity,
            TargetId: target?.Id ?? default, ScreenAnchor: anchor), passThroughWhenFull);

    private bool OperationTargetIsCurrent(OperationTarget target)
        => Volatile.Read(ref operationTargets).TryGetValue(target.Identity.Handle, out var identity) && identity == target.Identity;

    private bool CancelOperationInput()
    {
        var choosing = Interlocked.Exchange(ref swapSource, null);
        if (operationWheelPress is { Cancelled: false } press)
        {
            press.Cancelled = true;
            QueueOperation(NavigationInputKind.OperationWheelCancel, press.Last, press.Target, press.Origin);
            return true;
        }
        if (choosing is null) return false;
        QueueOperation(NavigationInputKind.OperationWheelCancel, PointD.Zero, choosing, null);
        return true;
    }

    private void CheckOperationInput()
    {
        var now = InputTime;
        if (operationWheelPress is { } press)
        {
            if (!CanRouteOperation || !OperationTargetIsCurrent(press.Target) || ForegroundWindow != press.Foreground)
                CancelOperationInput();
            if (press.RawReleaseAt is { } rightUp && now - rightUp >= 120)
            {
                CancelOperationInput();
                operationWheelPress = null;
                lateWheelRelease = true;
            }
        }
        if (Volatile.Read(ref swapSource) is { } source && (!CanRouteOperation || !OperationTargetIsCurrent(source)))
            CancelOperationInput();
        if (swapRawReleaseAt is not { } leftUp || now - leftUp < 120) return;
        swapClick = null;
        swapRawReleaseAt = null;
        lateSwapRelease = true;
    }

    private void ObserveOperationRelease(RawPointerSample sample)
    {
        if ((sample.Buttons & 0x0008) != 0 && operationWheelPress is { } press) press.RawReleaseAt ??= InputTime;
        if ((sample.Buttons & 0x0002) != 0 && swapClick is not null) swapRawReleaseAt ??= InputTime;
    }
}
