using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private CanvasOverviewAtlas? openOverviewAtlas;

    private sealed record CanvasOverviewAtlas(IReadOnlyDictionary<string, PointD> Offsets, IReadOnlyDictionary<string, int> Viewports)
    {
        internal PointD Offset(string canvas) => Offsets.GetValueOrDefault(canvas);
        internal RectD Project(RectD world, string canvas) => new(world.Position + Offset(canvas), world.Size);
        internal CanvasWindow Project(CanvasWindow window) => window with { Bounds = Project(window.Bounds, window.CanvasId) };
    }

    private static CanvasOverviewAtlas? CreateCanvasOverviewAtlas(CanvasWorkspace workspace, DisplayMonitor[] displays, CanvasWindow[] windows)
    {
        if (!workspace.HasIndependentPages) return null;
        var offsets = new Dictionary<string, PointD>();
        var viewports = new Dictionary<string, int>();
        var nextLeft = 0d;
        for (var index = 0; index < displays.Length; index++)
        {
            var display = displays[index];
            var canvas = workspace.CanvasIdFor(display);
            var view = workspace.CameraFor(display).Bounds;
            var here = windows.Where(window => window.CanvasId == canvas).Select(window => window.Bounds).ToArray();
            var left = Math.Min(view.Position.X - 4 * view.Size.Width, here.Select(box => box.Position.X).DefaultIfEmpty(view.Position.X).Min());
            var right = Math.Max(view.Right + 4 * view.Size.Width, here.Select(box => box.Right).DefaultIfEmpty(view.Right).Max());
            offsets.Add(canvas, new(nextLeft - left, -view.Position.Y));
            viewports.Add(canvas, index);
            nextLeft += right - left + view.Size.Width / 3;
        }
        return new(offsets, viewports);
    }

    private IEnumerable<CanvasWindow> PresentedOverviewWindows()
        => openOverviewAtlas is { } atlas ? OverviewWindows().Select(atlas.Project) : OverviewWindows();

    private IReadOnlyList<OverviewPageCell> CompositionOverviewAreas()
    {
        if (session is not { } owner || layout is null) return [];
        var workspace = owner.Workspace;
        if (!workspace.Paging) return tilings.Values.Where(region => region.Enabled && region.Area is not null)
            .Select(region => new OverviewPageCell(region.Area!.Value, region.Name, region.Area.Value.Position)).ToArray();

        var active = layout.Monitors.Where(workspace.IsPaged).Select(workspace.PageFor).Distinct().ToArray();
        var pages = new HashSet<CanvasPage>();
        foreach (var cell in active)
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                    if (new CanvasPage(cell.Column + dx, cell.Row + dy, cell.CanvasId) is { IsValid: true } neighbor) pages.Add(neighbor);
        foreach (var window in OverviewWindows())
            if (active.Any(cell => cell.CanvasId == window.CanvasId) && workspace.PageAt(window.CanvasId, window.Bounds.Center) is { IsValid: true } occupied)
                pages.Add(occupied);
        foreach (var (key, region) in tilings)
            if (region.Name.Length > 0 && TryPageKey(key, out var named) && active.Any(cell => cell.CanvasId == named.CanvasId
                && Math.Abs(cell.Column - named.Column) <= 4 && Math.Abs(cell.Row - named.Row) <= 4)) pages.Add(named);

        return pages.OrderBy(page => page.CanvasId, StringComparer.Ordinal).ThenBy(page => page.Row).ThenBy(page => page.Column).Select(page =>
        {
            var world = workspace.PageArea(page);
            var name = tilings.GetValueOrDefault(page.Key)?.Name;
            var label = string.IsNullOrWhiteSpace(name) ? $"页 {page}" : $"{name} · {page}";
            if (openOverviewAtlas is not { } atlas || !atlas.Viewports.TryGetValue(page.CanvasId, out var viewport))
                return new(world, label, world.Position);
            return new OverviewPageCell(atlas.Project(world, page.CanvasId), $"屏幕 {viewport + 1} · {label}", world.Position, viewport);
        }).ToArray();
    }

    private IReadOnlyList<RectD> CompositionOverviewTiles()
    {
        if (session is not { } owner || layout is null) return [];
        var windows = owner.Workspace.Windows.ToDictionary(window => window.Id);
        return ActiveTilingRegions(owner).SelectMany(view => view.Region.Layout.WindowIds.Where(windows.ContainsKey)
            .Select(id => windows[id]).Where(window => window.CanvasId == view.CanvasId)
            .Select(window => openOverviewAtlas?.Project(window.Bounds, window.CanvasId) ?? window.Bounds))
            .Distinct().ToArray();
    }
}
