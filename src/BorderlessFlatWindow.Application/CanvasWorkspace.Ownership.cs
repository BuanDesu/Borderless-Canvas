using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application;

public sealed partial class CanvasWorkspace
{
    internal sealed record ScopedPlacement(RectD Bounds, string Display);
    internal sealed record CanvasView(string Canvas, Camera2D Camera, bool Paged);
    private Dictionary<(Guid Window, string Canvas), ScopedPlacement> savedWindowBounds = [];
    private Dictionary<Guid, string> preferredCanvases = [];

    internal IReadOnlyDictionary<string, CanvasView> CaptureCanvasViews(DisplayLayout displays)
        => displays.Monitors.ToDictionary(m => m.Identity, m => new CanvasView(CanvasIdFor(m), CameraFor(m), IsPaged(m)),
            StringComparer.OrdinalIgnoreCase);

    internal (CanvasWindow Window, DisplayMonitor Display) ReassignCanvas(CanvasWindow window, string owner,
        IReadOnlyDictionary<string, CanvasView> before, DisplayLayout after)
    {
        var current = after.Monitors.FirstOrDefault(m => StringComparer.OrdinalIgnoreCase.Equals(m.Identity, owner));
        var display = HasIndependentPages && preferredCanvases.TryGetValue(window.Id, out var preferred)
            ? after.Monitors.FirstOrDefault(m => CanvasIdFor(m) == preferred) ?? current ?? after.Primary
            : current ?? after.Primary;
        var destination = CanvasIdFor(display);
        if (destination == window.CanvasId) return (window, display);

        savedWindowBounds[(window.Id, window.CanvasId)] = new(window.Bounds, owner);
        if (savedWindowBounds.TryGetValue((window.Id, destination), out var saved))
        {
            var savedDisplay = after.Monitors.FirstOrDefault(m => StringComparer.OrdinalIgnoreCase.Equals(m.Identity, saved.Display)
                && CanvasIdFor(m) == destination);
            return (window with { CanvasId = destination, Bounds = saved.Bounds }, savedDisplay ?? display);
        }

        var nextCamera = CameraFor(display);
        var previousView = before.GetValueOrDefault(owner) ?? before.Values.FirstOrDefault(view => view.Canvas == window.CanvasId);
        if (previousView is null) return (window with { CanvasId = destination }, display);
        var position = nextCamera.Position + (window.Bounds.Position - previousView.Camera.Position);
        if (previousView.Paged && IsPaged(display))
        {
            var priorCell = PageAt(window.CanvasId, window.Bounds.Center, previousView.Camera.ViewportSize);
            if (priorCell.IsValid)
            {
                var priorArea = PageArea(priorCell, previousView.Camera.ViewportSize);
                var nextArea = PageArea(new(priorCell.Column, priorCell.Row, destination));
                position = nextArea.Position + (window.Bounds.Position - priorArea.Position);
            }
        }
        return (window with { CanvasId = destination, Bounds = new(position, window.Bounds.Size) }, display);
    }
}
