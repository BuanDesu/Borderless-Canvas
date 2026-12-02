using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public readonly record struct TilingTarget(RectD Bounds, string? Display = null, bool Force = false, string? CanvasId = null, bool ParkInStack = false);

public sealed partial class ManagedCanvasSession
{
    private readonly Dictionary<(Guid Recovery, uint Dpi), (SizeD? Minimum, DateTimeOffset Expires)> trackingSizes = [];

    public CanvasArrangementPlan? PreviewTiling(IReadOnlyDictionary<Guid, TilingTarget> windows)
    {
        if (!IsRunning || busy || HasPending || windows.Count == 0) return null;
        var source = Workspace.Windows;
        var projectors = Projectors();
        var targets = new List<CanvasWindow>();
        var destinations = new Dictionary<Guid, string>();
        var prior = new Dictionary<Guid, string>();
        var stackBefore = new Dictionary<Guid, bool>();
        var stackAfter = new Dictionary<Guid, bool>();
        foreach (var (id, tile) in windows)
        {
            if (!managed.TryGetValue(id, out var state) || state.Suspended) return null;
            var previous = Workspace.GetWindow(id);
            var canvas = tile.CanvasId ?? (tile.Display is { } requested ? Workspace.CanvasIdFor(requested) : previous.CanvasId);
            if (!TryPlanPlacement(tile.Bounds, state, projectors, out var placement, tile.Display, canvasId: canvas, parkInStack: tile.ParkInStack)) return null;
            if (tile.Display is { } display) destinations.Add(id, display);
            prior.Add(id, state.DisplayIdentity);
            if (!tile.Force && tile.Bounds == previous.Bounds && canvas == previous.CanvasId && tile.ParkInStack == state.ParkedInStack
                && (tile.Display is null || SameDisplay(tile.Display, state.DisplayIdentity))) continue;
            if (!tile.ParkInStack && !FitsTilingMinimum(state, tile.Bounds, placement!, canvas))
            {
                Message = $"「{previous.Title}」的最小尺寸超过此槽；请扩大槽或将窗口设为浮动。";
                return null;
            }
            targets.Add(previous with { Bounds = tile.Bounds, CanvasId = canvas });
            stackBefore.Add(id, state.ParkedInStack);
            stackAfter.Add(id, tile.ParkInStack);
        }
        return new(arrangementOwner, source, targets, Workspace.Camera.Bounds, allowResize: true,
            previousDisplays: prior, targetDisplays: destinations, expectedCameras: layout.Monitors.ToDictionary(m => m.Identity,
                m => Workspace.CameraFor(m).Position, StringComparer.OrdinalIgnoreCase), isTiling: true,
            previousStackParking: stackBefore, targetStackParking: stackAfter);
    }

    private bool FitsTilingMinimum(Managed state, RectD world, WindowPlacementPlan placement, string? canvasId = null)
    {
        if (!placement.IsParked) return FitsWindowMinimum(state, placement);
        // A distant page still has a reference work area. Validate the requested size there,
        // independently of the temporary physical parking rectangle.
        var monitor = layout.Monitors.FirstOrDefault(candidate => SameDisplay(candidate.Identity, placement.DisplayIdentity))
            ?? layout.Monitors.FirstOrDefault(candidate => Workspace.CanvasIdFor(candidate) == canvasId) ?? layout.Primary;
        var mapper = Workspace.MapperFor(monitor);
        return mapper.TryProjectWindow(new(mapper.Camera.Position, world.Size), out var bounds)
            && FitsWindowMinimum(state, new(bounds, false, monitor.Identity));
    }

    private bool FitsWindowMinimum(Managed state, WindowPlacementPlan placement)
    {
        if (recovery is null || placement.IsParked || placement.PhysicalBounds.Size == state.Observed.Size) return true;
        var destination = layout.Monitors.FirstOrDefault(m => SameDisplay(m.Identity, placement.DisplayIdentity));
        var dpi = destination?.EffectiveDpi ?? layout.MonitorFor(placement.PhysicalBounds).EffectiveDpi;
        if (dpi is not { } known) return false;
        return ReadTrackingMinimum(state, known) is not { } minimum
            || placement.PhysicalBounds.Width >= minimum.Width && placement.PhysicalBounds.Height >= minimum.Height;
    }
}
