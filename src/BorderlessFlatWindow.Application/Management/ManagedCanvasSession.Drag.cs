using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Core.Canvas;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private sealed record NativeDrag(Guid Window, string Display, PixelRect Initial, PixelRect? InitialClip, RectD World,
        PointD LogicalGrab, long Started, bool Moving);
    private NativeDrag? nativeDrag;
    private PixelRect? liveDragPhysical;
    private RectD? liveDragWorld;
    private string? liveDragDisplay;
    private bool dragClipUnverified;
    private long dragClipRetryAt;
    private bool nativeFolded, nativeDragCancelled, nativeTransferAttempted;
    private sealed record PendingNativeTransfer(NativeDrag Drag, DisplayMonitor Target, PointD Pointer, PixelRect Bounds,
        WindowDpi? Dpi, DateTimeOffset Since, DateTimeOffset Deadline, bool RequireNativePlacement);
    private PendingNativeTransfer? pendingNativeTransfer;
    public bool HasNativeDrag => nativeDrag is not null;
    public long NativeDragVisualRevision { get; private set; }
    public (nint Handle, long Started)? NativeDragTarget => nativeDrag is { } active && managed.TryGetValue(active.Window, out var state)
        ? (state.Identity.Handle, active.Started) : null;
    public NativeWindowIdentity? NativeFoldedIdentity => nativeFolded && nativeDrag is { } drag
        && managed.TryGetValue(drag.Window, out var window) ? window.Identity : null;
    public Func<CanvasArrangementPlan, Guid, CanvasArrangementPlan?>? PrepareNativeCanvasTransfer { get; set; }

    public void BeginNativeDrag(nint handle, PointD pointer, long timestamp)
    {
        if (!CanAcceptCameraNavigation || busy || HasPending || activation is not null || explicitThrow is not null) return;
        var state = managed.Values.FirstOrDefault(w => w.Identity.Handle == handle && !w.Parked && !w.Suspended);
        if (state is null || DisplayAt(pointer) is not { } source || !state.Observed.ToRectD().Contains(pointer)) return;
        var mapper = Workspace.MapperFor(source);
        var grab = mapper.PhysicalToViewport(pointer) - mapper.PhysicalToViewport(state.Observed.Position);
        var world = Workspace.GetWindow(state.Id).Bounds;
        var moving = grab.X >= 8 && grab.Y >= 8 && grab.X < world.Size.Width - 8 && grab.Y < world.Size.Height - 8;
        StopCameraTransition();
        nativeDrag = new(state.Id, source.Identity, state.Observed, state.Clip, world, grab, timestamp, moving);
        liveDragPhysical = state.Observed;
        liveDragWorld = world;
        liveDragDisplay = source.Identity;
        dragClipUnverified = false;
        dragClipRetryAt = 0;
        NativeDragVisualRevision++;
    }

    private bool IsLocalDrag(DisplayMonitor source, DisplayMonitor target)
    {
        if (SameDisplay(source.Identity, target.Identity)) return true;
        var physical = NativePassage(source.Bounds, target.Bounds);
        if (physical is null) return false;
        if (AdjacentPages(source.Identity, target.Identity) is { } pages) return pages;
        if (Workspace.IsHomeView(source) && Workspace.IsHomeView(target)) return true;
        var a = Workspace.CameraFor(source).Bounds;
        var b = Workspace.CameraFor(target).Bounds;
        if (AreasOverlap(a, b)) return true;
        // Only accept the touching face traversed by the cursor, with positive transverse overlap.
        var xOverlap = Math.Min(a.Right, b.Right) - Math.Max(a.Position.X, b.Position.X);
        var yOverlap = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Position.Y, b.Position.Y);
        return physical switch
        {
            DisplayDirection.Right => yOverlap > 0 && Math.Abs(a.Right - b.Position.X) <= 1,
            DisplayDirection.Left => yOverlap > 0 && Math.Abs(b.Right - a.Position.X) <= 1,
            DisplayDirection.Down => xOverlap > 0 && Math.Abs(a.Bottom - b.Position.Y) <= 1,
            _ => xOverlap > 0 && Math.Abs(b.Bottom - a.Position.Y) <= 1
        };
    }

    private static DisplayDirection? NativePassage(PixelRect source, PixelRect target)
    {
        if (Math.Min(source.Bottom, target.Bottom) > Math.Max(source.Top, target.Top))
        {
            if (source.Left == target.Right) return DisplayDirection.Left;
            if (source.Right == target.Left) return DisplayDirection.Right;
        }
        if (Math.Min(source.Right, target.Right) > Math.Max(source.Left, target.Left))
        {
            if (source.Top == target.Bottom) return DisplayDirection.Up;
            if (source.Bottom == target.Top) return DisplayDirection.Down;
        }
        return null;
    }

    private DisplayMonitor DragDisplay(NativeDrag drag, PointD pointer)
    {
        var source = layout.Monitors.First(m => SameDisplay(m.Identity, liveDragDisplay ?? drag.Display));
        if (!drag.Moving) return source;
        return DisplayAt(pointer) is { } target && IsLocalDrag(source, target) ? target : source;
    }

    private DisplayMonitor? AcrossIndependentSeam(NativeDrag drag, PointD pointer)
    {
        if (!drag.Moving || !Workspace.HasIndependentPages || DisplayAt(pointer) is not { } target) return null;
        var source = layout.Monitors.First(m => SameDisplay(m.Identity, drag.Display));
        return Workspace.CanvasIdFor(target) != Workspace.CanvasIdFor(source)
            && NativePassage(source.Bounds, target.Bounds) is not null ? target : null;
    }

    private static bool IsInWorkArea(DisplayMonitor display, PointD pointer) => pointer.X >= display.WorkArea.Left
        && pointer.Y >= display.WorkArea.Top && pointer.X < display.WorkArea.Right && pointer.Y < display.WorkArea.Bottom;

    public PixelRect? NativeDragPreview(PointD pointer, long escape = 0)
    {
        if (nativeDrag is not { } drag || !managed.TryGetValue(drag.Window, out var state)) return null;
        nativeDragCancelled |= escape >= drag.Started && escape != 0;
        var transfer = nativeDragCancelled ? null : AcrossIndependentSeam(drag, pointer);
        nativeTransferAttempted |= transfer is not null;
        var display = DragDisplay(drag, pointer);
        var actual = motion.ReadOwnedBounds(recovery!, state.RecoveryId) ?? liveDragPhysical;
        var mapper = Workspace.MapperFor(display);
        var pointingAtHost = DisplayAt(pointer) == display;
        RectD? world = drag.Moving && pointingAtHost ? new RectD(mapper.PhysicalToWorld(pointer) - drag.LogicalGrab, drag.World.Size)
            : !drag.Moving && actual is { } resized ? mapper.PhysicalToWorld(resized) : liveDragWorld;
        var oldClip = state.Clip;
        var foldedBefore = nativeFolded;
        if (actual is { } bounds)
        {
            if (transfer is not null) SetNativeDragClip(state, bounds, default(PixelRect));
            else if (nativeDragCancelled) SetNativeDragClip(state, bounds, drag.InitialClip);
            else UpdateDraggedClip(state, bounds, display);
        }
        nativeFolded = transfer is not null && state.Clip is { IsValid: false } && !dragClipUnverified;
        if (actual != liveDragPhysical || world != liveDragWorld || !SameDisplay(liveDragDisplay, display.Identity) || oldClip != state.Clip
            || foldedBefore != nativeFolded)
            NativeDragVisualRevision++;
        liveDragPhysical = actual;
        liveDragWorld = world;
        liveDragDisplay = display.Identity;
        if (nativeDragCancelled) return null;
        if (transfer is not null)
        {
            if (!nativeFolded || !IsInWorkArea(transfer, pointer)) return null;
            var destinationBounds = TransferBounds(transfer, pointer, drag.LogicalGrab, drag.World.Size);
            return TryPlanPlacement(destinationBounds, state, Projectors(), out var drop, transfer.Identity)
                ? VisiblePlacement(drop!, transfer) : null;
        }
        if (!drag.Moving || !pointingAtHost) return null;
        return !SameDisplay(display.Identity, drag.Display) && world is { } destination && mapper.TryProjectWindow(destination, out var target)
            && WindowPlacementPlanner.WithinBudget(target)
            ? target : null;
    }

    private void UpdateDraggedClip(Managed state, PixelRect actual, DisplayMonitor host)
    {
        // Keep the HWND spanning a compatible native seam throughout Windows' capture.
        // Only unrelated displays require a clip while the captured pointer crosses.
        var spills = layout.Monitors.Any(m => !SameDisplay(m.Identity, host.Identity)
            && WindowPlacementPlanner.Intersects(actual, m.Bounds) && !IsLocalDrag(host, m));
        PixelRect? clip = null;
        if (spills)
        {
            var area = host.WorkArea;
            clip = WindowPlacementPlanner.Intersects(actual, area)
                ? new PixelRect(Math.Max(actual.Left, area.Left) - actual.Left, Math.Max(actual.Top, area.Top) - actual.Top,
                    Math.Min(actual.Right, area.Right) - actual.Left, Math.Min(actual.Bottom, area.Bottom) - actual.Top)
                : default(PixelRect);
        }
        SetNativeDragClip(state, actual, clip);
    }

    private void SetNativeDragClip(Managed state, PixelRect actual, PixelRect? clip)
    {
        if (clip == state.Clip && !dragClipUnverified) return;
        if (Environment.TickCount64 < dragClipRetryAt) return;
        try
        {
            dragClipUnverified = !motion.SetDragRegion(recovery!, state.RecoveryId, actual, clip);
            if (!dragClipUnverified) state.Clip = clip;
        }
        catch (Exception error) when (IsExpected(error))
        { dragClipUnverified = true; Message = $"拖动裁切尚未更新：{error.Message}"; }
        if (dragClipUnverified) dragClipRetryAt = Environment.TickCount64 + 200;
    }

    private static PixelRect? VisiblePlacement(WindowPlacementPlan plan, DisplayMonitor target)
    {
        var bounds = plan.PhysicalBounds;
        var area = target.WorkArea;
        return WindowPlacementPlanner.Intersects(bounds, area) ? new PixelRect(Math.Max(bounds.Left, area.Left), Math.Max(bounds.Top, area.Top),
            Math.Min(bounds.Right, area.Right), Math.Min(bounds.Bottom, area.Bottom)) : null;
    }

    private CanvasArrangementPlan? PlanDragTransfer(Managed state, DisplayMonitor target, PointD pointer, PointD logicalGrab,
        SizeD size, PixelRect? nativePlacement = null)
    {
        if (!IsInWorkArea(target, pointer)) return null;
        var bounds = nativePlacement is { } actual ? Workspace.MapperFor(target).PhysicalToWorld(actual)
            : TransferBounds(target, pointer, logicalGrab, size);
        var moved = Workspace.GetWindow(state.Id) with { Bounds = bounds };
        return TryPlanPlacement(bounds, state, Projectors(), out _, target.Identity)
            ? DisplayArrangement(Workspace.Windows, [moved], target) : null;
    }

    private RectD TransferBounds(DisplayMonitor target, PointD pointer, PointD logicalGrab, SizeD size)
        => new(Workspace.MapperFor(target).PhysicalToWorld(pointer) - logicalGrab, size);

    public CanvasArrangementPlan? PreviewThrow(Guid id, PointD grabbedAt, PointD releasedAt)
    {
        if (!CanAcceptCameraNavigation || HasPending || !managed.TryGetValue(id, out var state) || state.Suspended
            || DisplayAt(grabbedAt) is not { } source || DisplayAt(releasedAt) is not { } target) return null;
        var window = Workspace.GetWindow(id);
        var offset = explicitThrow is { Window: var throwing, LogicalGrab: var saved } && throwing == id
            ? saved : Workspace.MapperFor(source).PhysicalToWorld(grabbedAt) - window.Bounds.Position;
        if (offset.X < 0 || offset.Y < 0 || offset.X >= window.Bounds.Size.Width || offset.Y >= window.Bounds.Size.Height) return null;
        return PlanDragTransfer(state, target, releasedAt, offset, window.Bounds.Size);
    }

    public void FinishNativeDrag(nint handle, PointD? pointer, long ended, long escape, WindowCatalogSnapshot snapshot, DateTimeOffset now,
        (PointD Pointer, long Time)? buttonRelease = null)
    {
        if (nativeDrag is not { } drag || !managed.TryGetValue(drag.Window, out var state) || state.Identity.Handle != handle) return;
        if (buttonRelease is { } button && button.Time >= drag.Started) pointer = button.Pointer;
        var transfer = pointer is { } released ? AcrossIndependentSeam(drag, released) : null;
        var unverifiedClip = dragClipUnverified;
        var wasFolded = state.Clip is { IsValid: false };
        var cancelled = nativeDragCancelled || nativeTransferAttempted && transfer is null
            || escape != 0 && escape >= drag.Started && escape <= ended;
        ClearNativeDrag();
        if (unverifiedClip && IsRunning && !RestoreUnverifiedDragRegion(state)) return;
        if (!IsRunning || busy || HasPending || NavigationSuspended || snapshot.Entries.FirstOrDefault(item => item.Observation.Handle == handle) is not { } entry
            || entry.Id != state.Id || entry.Observation.Identity != state.Identity || !AdmittedWhileManaged(entry)
            || IsTemporarilyUnavailable(entry.Observation, state) || entry.Observation.IsTopMost || entry.Observation.Bounds is not { } rect)
        {
            if (IsRunning && wasFolded && !unverifiedClip) RestoreUnverifiedDragRegion(state);
            return;
        }
        var actual = motion.ReadOwnedBounds(recovery!, state.RecoveryId) ?? PixelBounds(rect);
        state.Observed = actual;
        state.Desired = actual;
        if (cancelled)
        {
            RestoreOriginalDrag(state, drag, now);
            return;
        }
        var source = layout.Monitors.First(m => SameDisplay(m.Identity, drag.Display));
        var releaseDisplay = pointer is { } releasedAt ? DisplayAt(releasedAt) : null;
        var sharedSeam = drag.Moving && releaseDisplay is not null && releaseDisplay != source
            && NativePassage(source.Bounds, releaseDisplay.Bounds) is not null && !Workspace.HasIndependentPages;
        if ((transfer ?? (sharedSeam ? releaseDisplay : null)) is { } destination)
        {
            if (pointer is { } drop && (transfer is null || IsInWorkArea(destination, drop)))
            {
                pendingNativeTransfer = new(drag, destination, drop, actual, ReadExternalDpi(state, destination), now, now.AddSeconds(1),
                    RequireNativePlacement: transfer is null && !IsLocalDrag(source, destination));
                Message = "正在确认跨屏投放的目标位置…";
                return;
            }
            if (IsRunning && !HasPending) RestoreOriginalDrag(state, drag, now);
            return;
        }
        // An external layout can finish on a different physical screen or after the release event.
        // The settled rectangle provides its owner even when the pointer was outside that camera.
        var display = layout.MonitorFor(actual);
        if (actual == drag.Initial && display == source)
        {
            if (state.Clip != drag.InitialClip) RestoreOriginalDrag(state, drag, now);
            return;
        }
        try
        {
            if (state.Clip is not null)
            {
                var work = display.WorkArea;
                var spills = layout.Monitors.Any(other => other != display && !IsLocalDrag(display, other)
                    && WindowPlacementPlanner.Intersects(actual, other.Bounds));
                var clip = spills && WindowPlacementPlanner.Intersects(actual, work)
                    ? new PixelRect(Math.Max(actual.Left, work.Left) - actual.Left, Math.Max(actual.Top, work.Top) - actual.Top,
                        Math.Min(actual.Right, work.Right) - actual.Left, Math.Min(actual.Bottom, work.Bottom) - actual.Top) : (PixelRect?)null;
                if (clip != state.Clip && !motion.SetDragRegion(recovery!, state.RecoveryId, actual, clip))
                {
                    if (!RestoreUnverifiedDragRegion(state)) return;
                }
                else state.Clip = clip;
            }
        }
        catch (Exception error) when (IsExpected(error))
        {
            Message = error.Message;
            if (!RestoreUnverifiedDragRegion(state)) return;
        }
        QueueExternalPlacement(state, actual.ToRectD(), now, display);
    }

    private void AdvanceNativeTransfer(WindowCatalogSnapshot snapshot, DateTimeOffset now)
    {
        if (pendingNativeTransfer is not { } pending || !managed.TryGetValue(pending.Drag.Window, out var state)) return;
        var observed = snapshot.Entries.FirstOrDefault(item => item.Observation.Handle == state.Identity.Handle);
        if (observed?.Id != state.Id || observed.Observation.Identity != state.Identity || !observed.Observation.IsAlive)
        { pendingNativeTransfer = null; return; }
        if (IsTemporarilyUnavailable(observed.Observation, state) || observed.Observation.IsTopMost
            || !AdmittedWhileManaged(observed))
        {
            pendingNativeTransfer = null;
            RestoreUnverifiedDragRegion(state);
            return;
        }
        if (observed.Observation.Bounds is not { Size.IsPositive: true } physical) return;
        var actual = PixelBounds(physical);
        var dpi = ReadExternalDpi(state, pending.Target);
        if (actual != pending.Bounds || dpi != pending.Dpi)
        {
            pending = pending with { Bounds = actual, Dpi = dpi, Since = now };
            pendingNativeTransfer = pending;
        }
        if (now < pending.Deadline && now - pending.Since < ExternalPlacementQuietTime) return;
        if (pendingLayout is not null || restoringWindow is not null || HasPageWindowOperation || externalPlacements.Count != 0
            || managed.Values.Any(window => window.Deadline is not null)) return;
        pendingNativeTransfer = null;
        state.Observed = actual;
        state.Desired = actual;
        if (now < pending.Deadline && !NavigationSuspended)
        {
            var drag = pending.Drag;
            var nativeBounds = NativeAdjustedDrop(pending, actual) ? actual : (PixelRect?)null;
            if (!pending.RequireNativePlacement || nativeBounds is not null)
            {
                var preview = PlanDragTransfer(state, pending.Target, pending.Pointer, drag.LogicalGrab, drag.World.Size, nativeBounds);
                var plan = preview is not null && PrepareNativeCanvasTransfer is { } prepare ? prepare(preview, state.Id) : preview;
                if (plan is not null && ApplyArrangement(plan, now, drag.Initial, drag.Window, drag.InitialClip)) return;
            }
        }
        if (IsRunning && !HasPending) RestoreOriginalDrag(state, pending.Drag, now);
    }

    private bool NativeAdjustedDrop(PendingNativeTransfer pending, PixelRect actual)
    {
        var target = pending.Target;
        var expected = TransferBounds(target, pending.Pointer, pending.Drag.LogicalGrab, pending.Drag.World.Size);
        if (!Workspace.MapperFor(target).TryProjectWindow(expected, out var projected)) return false;
        var screen = target.WorkArea;
        var inset = (long)(target.EffectiveDpi ?? 96) * 12 / 96;
        if (actual.Left < screen.Left - inset || actual.Top < screen.Top - inset
            || actual.Right > screen.Right + inset || actual.Bottom > screen.Bottom + inset) return false;
        var tolerance = 3 * inset;
        return Math.Abs((long)actual.Width - projected.Width) > tolerance || Math.Abs((long)actual.Height - projected.Height) > tolerance
            || Math.Abs((long)actual.Left - projected.Left) > tolerance || Math.Abs((long)actual.Top - projected.Top) > tolerance;
    }

    private void ClearNativeDrag()
    {
        nativeDrag = null;
        liveDragWorld = null;
        liveDragPhysical = null;
        liveDragDisplay = null;
        dragClipUnverified = false;
        dragClipRetryAt = 0;
        nativeFolded = nativeDragCancelled = nativeTransferAttempted = false;
        NativeDragVisualRevision++;
    }

    private void RestoreOriginalDrag(Managed state, NativeDrag drag, DateTimeOffset now)
    {
        if (state.Observed == drag.Initial && state.Clip == drag.InitialClip) return;
        if (!MoveArrangement([Workspace.GetWindow(state.Id)], now, null, verify: true, allowResize: false, destination: drag.Display, preserveUndo: true)
            && !RecoverProjectionWindow(state, "拖动取消后未能确认原位。")) Pause("拖动取消后未能确认原位，已暂停恢复。");
    }

    private bool RestoreUnverifiedDragRegion(Managed state)
    {
        try
        {
            if (recovery?.CanMove(state.RecoveryId) != true) return true; // Observe handles HWND loss and re-use.
            if (recovery.RestoreWindowRegion(state.RecoveryId))
            {
                state.Clip = null;
                return true;
            }
        }
        catch (Exception error) when (IsExpected(error)) { Message = error.Message; }
        if (!RecoverProjectionWindow(state, "拖动结束时未能恢复窗口形状。")) Pause("拖动窗口形状未能恢复，已暂停。");
        return false;
    }
}
