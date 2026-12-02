using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private sealed record TileDropPreview(TreeEdit? Edit, PixelRect? Area, string Description);

    private static PixelRect? ClipToWork(PixelRect bounds, DisplayMonitor display)
    {
        var area = display.WorkArea;
        var left = Math.Max(area.Left, bounds.Left);
        var top = Math.Max(area.Top, bounds.Top);
        var right = Math.Min(area.Right, bounds.Right);
        var bottom = Math.Min(area.Bottom, bounds.Bottom);
        return left < right && top < bottom ? new(left, top, right, bottom) : null;
    }

    private TileDropPreview PreviewExplicitTarget(ManagedCanvasSession owner, Guid id, PointD grab, PointD pointer)
    {
        if (owner.DisplayAt(pointer) is not { } display || !display.WorkArea.ToRectD().Contains(pointer)
            || owner.PreviewThrow(id, grab, pointer) is not { } plan || plan.Targets.FirstOrDefault() is not { } drop
            || !owner.Workspace.MapperFor(display).TryProjectWindow(drop.Bounds, out var physical))
            return new(null, null, "此处无法投放");

        var edit = PreviewTransfer(owner, id, new(drop.Bounds, display.Identity, Force: true, CanvasId: drop.CanvasId));
        return new(edit, ClipToWork(physical, display), edit is not null ? "投放为浮动窗口" : notice ?? owner.Message);
    }

    private TreeEdit? PreviewTransfer(ManagedCanvasSession owner, Guid id, TilingTarget target)
    {
        var next = CopyTilings();
        var changed = RemoveFromTrees(next, id);
        var edit = PreviewTreeEdit(owner, next, changed, new Dictionary<Guid, TilingTarget> { [id] = target });
        return edit is null ? null : edit with { FloatWindows = [id] };
    }

    private CanvasArrangementPlan? PrepareCanvasTransfer(ManagedCanvasSession owner, CanvasArrangementPlan original, Guid id)
    {
        if (PreviewTransfer(owner, original, id) is not { Plan: { } plan } edit) return null;
        pendingTiling = edit;
        return plan;
    }

    private TreeEdit? PreviewTransfer(ManagedCanvasSession owner, CanvasArrangementPlan plan, Guid id)
        => plan.Targets.FirstOrDefault(item => item.Id == id) is { } window
            ? PreviewTransfer(owner, id, new(window.Bounds, plan.DisplayIdentity, Force: true, CanvasId: window.CanvasId)) : null;

    private static IReadOnlyList<string> RemoveFromTrees(Dictionary<string, TilingRegion> next, Guid id)
    {
        var changed = new List<string>();
        foreach (var (key, region) in next.ToArray())
        {
            if (!region.Layout.Contains(id)) continue;
            next[key] = region with { Layout = region.Layout.Remove(id) };
            changed.Add(key);
        }
        return changed;
    }
}
