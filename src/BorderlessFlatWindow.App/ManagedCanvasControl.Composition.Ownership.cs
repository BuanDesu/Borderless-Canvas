using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private sealed record TilingTopology(bool Paging, bool Separate, DisplayMonitor[] Displays);
    private TilingTopology? lastTilingTopology;

    private void SynchronizeCanvasTilings(ManagedCanvasSession owner)
    {
        if (layout is null) return;
        var workspace = owner.Workspace;
        var separate = workspace.HasIndependentPages;
        if (lastTilingTopology is { } previous && previous.Paging == workspace.Paging && previous.Separate == separate
            && previous.Displays.SequenceEqual(layout.Monitors)) return;
        lastTilingTopology = new(workspace.Paging, separate, layout.Monitors.ToArray());
        var next = CopyTilings();
        var live = workspace.Windows.ToDictionary(window => window.Id);
        if (separate) SeedIndependentRegions(owner, next);
        foreach (var (key, region) in next.ToArray())
        {
            if (LocateTiling(owner, key, region) is not { } view) continue;
            var tree = region.Layout;
            foreach (var id in region.Layout.WindowIds)
                if (!live.TryGetValue(id, out var window) || window.CanvasId != view.CanvasId || floatingWindows.Contains(id))
                    tree = tree.Vacate(id);
            next[key] = region with { Layout = tree, TitleStack = null, ActiveStackWindow = null };
            if (region.Enabled && tree.WindowIds.Any()) FlagAutomaticReflow(key);
        }
        tilings = next;
        tilingUndo = null;
        CommitTilingPresentation();
    }

    private void SeedIndependentRegions(ManagedCanvasSession owner, Dictionary<string, TilingRegion> next)
    {
        var workspace = owner.Workspace;
        var ordinary = owner.GetLayoutCandidates().Where(window => !floatingWindows.Contains(window.Id)).ToArray();
        foreach (var monitor in layout!.Monitors)
        {
            var canvas = workspace.CanvasIdFor(monitor);
            var onCanvas = ordinary.Where(window => window.CanvasId == canvas).ToArray();
            var byPage = onCanvas.GroupBy(window => workspace.PageAt(canvas, window.Bounds.Center)).ToDictionary(group => group.Key, group => group.ToArray());
            var pages = byPage.Keys.Append(workspace.PageFor(monitor)).Distinct().Where(page => page.IsValid);
            foreach (var page in pages)
            {
                if (next.ContainsKey(page.Key) || !tilings.TryGetValue(new CanvasPage(page.Column, page.Row).Key, out var shared)) continue;
                var local = byPage.GetValueOrDefault(page) ?? [];
                var candidates = local.Select(window => window.Id).ToHashSet();
                var tree = shared.Layout;
                var matches = new Dictionary<Guid, string>();
                foreach (var (slot, member) in shared.Layout.Assignments)
                {
                    var token = shared.ApplicationMatches?.GetValueOrDefault(slot);
                    if (member is { } id && !candidates.Remove(id))
                    {
                        tree = tree.Vacate(id);
                        continue;
                    }
                    if (member is null && token is not null && shared.ApplicationMatches!.Values.Count(value => value == token) == 1)
                    {
                        var matched = local.Where(window => candidates.Contains(window.Id) && ApplicationMatch(owner, window.Id) == token).Take(2).ToArray();
                        if (matched.Length == 1)
                        {
                            tree = tree.FillSlot(slot, matched[0].Id);
                            candidates.Remove(matched[0].Id);
                        }
                    }
                    if (token is not null && tree.Assignments.Any(item => item.Slot == slot && item.Window is not null)) matches.Add(slot, token);
                }
                next[page.Key] = shared with { Layout = tree, ApplicationMatches = matches, TitleStack = null, ActiveStackWindow = null };
            }
        }
    }
}
