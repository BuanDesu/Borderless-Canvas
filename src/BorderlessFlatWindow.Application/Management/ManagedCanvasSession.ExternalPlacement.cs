using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private static readonly TimeSpan ExternalPlacementQuietTime = TimeSpan.FromMilliseconds(160);
    private readonly Dictionary<Guid, ExternalPlacement> externalPlacements = [];
    private sealed record ExternalPlacement(PixelRect Bounds, DisplayMonitor Display, WindowDpi? Dpi, DateTimeOffset Since);

    public event Action<Guid>? ExternalPlacementPublished;

    private void QueueExternalPlacement(Managed state, RectD actual, DateTimeOffset now, DisplayMonitor? monitor = null)
    {
        var bounds = PixelBounds(actual);
        if (externalPlacements.TryGetValue(state.Id, out var previous) && previous.Bounds == bounds) return;
        var display = monitor ?? layout.MonitorFor(bounds);
        externalPlacements[state.Id] = new(bounds, display, ReadExternalDpi(state, display), now);
    }

    private WindowDpi? ReadExternalDpi(Managed state, DisplayMonitor display)
        => layout.HasMixedDpi && !SameDisplay(display.Identity, state.DisplayIdentity)
            ? motion.ReadWindowDpi(recovery!, state.RecoveryId) : null;

    private bool ObserveExternalPlacement(Managed state, PixelRect actual, DateTimeOffset now)
    {
        QueueExternalPlacement(state, actual.ToRectD(), now);
        var placement = externalPlacements[state.Id];
        if (now - placement.Since < ExternalPlacementQuietTime) return true;
        var dpi = ReadExternalDpi(state, placement.Display);
        if (dpi != placement.Dpi)
        {
            externalPlacements[state.Id] = placement with { Dpi = dpi, Since = now };
            return true;
        }

        externalPlacements.Remove(state.Id);
        var display = placement.Display;
        var window = Workspace.GetWindow(state.Id);
        var bounds = Workspace.MapperFor(display).PhysicalToWorld(actual);
        var canvas = Workspace.CanvasIdFor(display);
        var moved = window.Bounds != bounds || window.CanvasId != canvas;
        state.Observed = actual;
        state.Desired = actual;
        state.DisplayIdentity = display.Identity;
        state.Parked = !layout.Monitors.Any(monitor => WindowPlacementPlanner.Intersects(actual, monitor.WorkArea));
        state.ParkedInStack = false;
        if (moved) Workspace.UpsertWindow(window with { Bounds = bounds, CanvasId = canvas });
        if (!ReconcileObservedWindowRegion(state, bounds, now))
        {
            if (RecoverProjectionWindow(state, "外部摆放后未能核验窗口裁切。")) return true;
            PauseInternal("外部摆放后未能核验窗口裁切，已暂停恢复。");
            return false;
        }
        if (moved)
        {
            InvalidateArrangementFor(state.Id);
            ExternalPlacementPublished?.Invoke(state.Id);
        }
        return true;
    }
}
