using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private readonly record struct DisplayProjection(DisplayMonitor Monitor, DesktopCoordinateMapper Mapper, string CanvasId);

    public DisplayMonitor ActiveDisplay => layout.Monitors.First(m => SameDisplay(m.Identity, Workspace.ActiveDisplay));
    public DisplayMonitor? DisplayAt(PointD physical) => layout.MonitorAt(physical);

    public bool SelectDisplay(PointD physical)
        => DisplayAt(physical) is { } display && SelectDisplay(display.Identity);

    public bool SelectDisplay(string identity)
    {
        if (SameDisplay(identity, Workspace.ActiveDisplay)) return true;
        if (busy || nativeDrag is not null || projectionHandoff is not null || restoringWindow is not null
            || !layout.Monitors.Any(m => SameDisplay(m.Identity, identity)) || !FinishPageTransition(DateTimeOffset.UtcNow)) return false;
        StopCameraTransition();
        return Workspace.SelectDisplay(identity);
    }

    private static bool SameDisplay(string? left, string? right)
        => StringComparer.OrdinalIgnoreCase.Equals(left, right);

    private DisplayProjection[] Projectors(PointD? activePosition = null)
        => layout.Monitors.Select(m => new DisplayProjection(m, activePosition is { } position && SameDisplay(m.Identity, Workspace.ActiveDisplay)
            ? Workspace.MapperFor(m, position) : Workspace.MapperFor(m), Workspace.CanvasIdFor(m))).ToArray();

    private bool TryPlanPlacement(RectD world, Managed window, DisplayProjection[] projectors, out WindowPlacementPlan? placement,
        string? destination = null, string? preferred = null, bool stayOnOwner = false, string? canvasId = null, bool? parkInStack = null)
    {
        placement = null;
        canvasId ??= destination is not null ? Workspace.CanvasIdFor(destination)
            : Workspace.FindWindow(window.Id)?.CanvasId ?? Workspace.CanvasIdFor(window.DisplayIdentity);
        if (parkInStack ?? window.ParkedInStack) return TryParkForProjection(window, projectors, canvasId, destination ?? preferred, out placement);
        WindowPlacementPlan? firstVisible = null;
        var requestedDisplay = destination ?? (stayOnOwner ? window.DisplayIdentity : null);
        foreach (var display in projectors)
        {
            if (display.CanvasId != canvasId || requestedDisplay is not null && !SameDisplay(display.Monitor.Identity, requestedDisplay)) continue;
            var view = display.Mapper.Camera.Bounds;
            if (world.Position.X >= view.Right || world.Right <= view.Position.X || world.Position.Y >= view.Bottom || world.Bottom <= view.Position.Y)
                continue;
            if (!display.Mapper.TryProjectWindow(world, out var physical) || !WindowPlacementPlanner.WithinBudget(physical))
                continue;
            var spills = projectors.Any(other =>
                !SameDisplay(other.Monitor.Identity, display.Monitor.Identity) && WindowPlacementPlanner.Intersects(physical, other.Monitor.Bounds)
                && (other.CanvasId != canvasId || !other.Mapper.TryProjectWindow(world, out var neighbor) || neighbor != physical));
            PixelRect? clip = null;
            if (spills)
            {
                var area = display.Monitor.WorkArea;
                if (!WindowPlacementPlanner.Intersects(physical, area)) continue;
                clip = new PixelRect(Math.Max(physical.Left, area.Left) - physical.Left, Math.Max(physical.Top, area.Top) - physical.Top,
                    Math.Min(physical.Right, area.Right) - physical.Left, Math.Min(physical.Bottom, area.Bottom) - physical.Top);
            }
            var candidate = new WindowPlacementPlan(physical, false, display.Monitor.Identity, clip);
            if (SameDisplay(preferred ?? window.DisplayIdentity, display.Monitor.Identity))
            { placement = candidate; return true; }
            if (firstVisible is null || SameDisplay(Workspace.ActiveDisplay, display.Monitor.Identity))
                firstVisible = candidate;
        }
        if (firstVisible is { } chosen)
        {
            placement = chosen;
            return true;
        }
        return destination is null && TryParkForProjection(window, projectors, canvasId, preferred, out placement);
    }

    private bool TryParkForProjection(Managed window, DisplayProjection[] projectors, string canvasId, string? preferred,
        out WindowPlacementPlan? placement)
    {
        if (!planner.TryPark(window.Observed.Size, out placement)) return false;
        var owner = projectors.Where(display => display.CanvasId == canvasId)
            .OrderByDescending(display => SameDisplay(display.Monitor.Identity, preferred ?? window.DisplayIdentity))
            .FirstOrDefault().Monitor;
        if (owner is not null) placement = placement! with { DisplayIdentity = owner.Identity };
        return true;
    }

    private WindowTranslation PrepareProjectionMove(Managed window, WindowPlacementPlan plan, bool validateSource = false,
        bool resizeLayout = false, PixelRect? dragOrigin = null)
    {
        var target = plan.PhysicalBounds;
        var resize = resizeLayout || window.Observed.Size != target.Size;
        // Applying a region to a stationary window does not need a native move.
        // Check the exact source and exclude previously queued different rectangles.
        var regionOnly = !resize && window.Observed == target && window.Clip != plan.Clip
            && window.Expected.All(bounds => bounds == target);
        var kind = resize ? WindowMotionKind.Layout : WindowMotionKind.Translation;
        var move = regionOnly ? new WindowTranslation(window.RecoveryId, target, kind, window.Observed) { RegionOnly = true }
            : PrepareMove(window, target, kind, resize || validateSource ? window.Observed : null, dragOrigin);
        window.RegionCorrectionAttempted = false;
        if (window.Clip is null && plan.Clip is null) return move;
        var update = new WindowRegionUpdate(plan.Clip, window.Clip);
        window.Clip = plan.Clip;
        window.RegionPending = true;
        return move with { Region = update };
    }

    private DisplayMonitor? ResolveWindowDisplay(CanvasWindow window, string? preferred = null)
        => layout.Monitors.FirstOrDefault(monitor => SameDisplay(monitor.Identity, preferred) && Workspace.CanShowOn(window, monitor))
            ?? layout.Monitors.FirstOrDefault(monitor => Workspace.CanShowOn(window, monitor));

    private CanvasWindow ResolveAdmissionWindow(Guid id, string title, PixelRect physical, DisplayMonitor monitor,
        CanvasWindow? previousWindow, CanvasPage? page)
    {
        if (previousWindow is not null && ResolveWindowDisplay(previousWindow, monitor.Identity) is not null
            && (page is null || previousWindow.CanvasId == page.Value.CanvasId))
            return previousWindow with { Title = title };
        return new(id, title, page is { } cell ? Workspace.PageArea(cell) : Workspace.MapperFor(monitor).PhysicalToWorld(physical))
        { CanvasId = Workspace.CanvasIdFor(monitor) };
    }

    private void ReassignWindowCanvases(IReadOnlyDictionary<string, CanvasWorkspace.CanvasView> before,
        DisplayLayout oldLayout, bool trustNativeHost)
    {
        foreach (var window in Workspace.Windows)
        {
            if (!managed.TryGetValue(window.Id, out var state)) continue;
            var owner = trustNativeHost && !state.Parked ? oldLayout.MonitorFor(state.Observed).Identity : state.DisplayIdentity;
            var assigned = Workspace.ReassignCanvas(window, owner, before, layout);
            Workspace.UpsertWindow(assigned.Window, rememberOwnershipChange: false);
            state.DisplayIdentity = assigned.Display.Identity;
        }
    }

    private bool ReconcileObservedWindowRegion(Managed window, RectD world, DateTimeOffset now)
    {
        if (window.Parked)
        {
            if (window.Clip is null) return true;
            if (recovery?.RestoreWindowRegion(window.RecoveryId) != true) return false;
            window.Clip = null;
            return true;
        }
        if (!TryPlanPlacement(world, window, Projectors(), out var planned, window.DisplayIdentity)
            || planned!.PhysicalBounds != window.Observed) return window.Clip is null;
        if (planned.Clip == window.Clip) return true;
        window.Expected.Add(window.Observed);
        window.Deadline = now.AddMilliseconds(1500);
        return motion.RequestBatch(recovery!, [PrepareProjectionMove(window, planned, validateSource: true)]).Accepted;
    }
}
