using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Windows;
using BorderlessFlatWindow.Windows.WindowGroups;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private sealed record RegionView(string Key, TilingRegion Region, RectD Area, DisplayMonitor? Display)
    {
        public string CanvasId => TryPageKey(Key, out var page) ? page.CanvasId : CanvasWorkspace.SharedCanvasId;
    }

    private sealed record TreeEdit(Dictionary<string, TilingRegion> Next, CanvasArrangementPlan? Plan,
        IReadOnlyCollection<Guid>? FloatWindows = null, (string Key, long Revision)? Reflow = null);
    private sealed record TreeUndo(Dictionary<string, TilingRegion> Before, CanvasArrangementPlan? Plan, HashSet<Guid> FloatingBefore);
    private TreeEdit? pendingTiling;
    private TreeUndo? tilingUndo;
    private readonly HashSet<Guid> floatingWindows = [];
    private readonly Dictionary<Guid, string?> applicationMatches = [];

    private RegionView? CurrentTiling(ManagedCanvasSession owner, DisplayMonitor display, PointD? point = null)
    {
        if (owner.Workspace.IsPaged(display))
        {
            var page = point is { } world ? owner.Workspace.PageAt(display, world) : owner.Workspace.PageFor(display);
            return page.IsValid ? PageTiling(owner, page, display) : null;
        }
        var camera = owner.Workspace.CameraFor(display).Bounds;
        var anchor = point ?? camera.Center;
        return tilings.Where(pair => pair.Value.Area is { } area && area.Contains(anchor))
            .OrderByDescending(pair => pair.Value.Enabled)
            .ThenBy(pair => pair.Value.Area!.Value.Size.Width * pair.Value.Area.Value.Size.Height)
            .Select(pair => new RegionView(pair.Key, pair.Value, pair.Value.Area!.Value, display))
            .FirstOrDefault();
    }

    private RegionView PageTiling(ManagedCanvasSession owner, CanvasPage page, DisplayMonitor? display)
        => new(page.Key, tilings.GetValueOrDefault(page.Key) ?? new("", FibonacciTiling.Empty), owner.Workspace.PageArea(page), display);

    private RegionView? LocateTiling(ManagedCanvasSession owner, string key, TilingRegion region)
    {
        if (region.Area is { } area)
        {
            if (owner.Workspace.Paging) return null;
            var monitor = layout!.Monitors.FirstOrDefault(m => owner.Workspace.CameraFor(m).Bounds.Contains(area.Center));
            return new(key, region, area, monitor);
        }
        if (!owner.Workspace.Paging || !TryPageKey(key, out var page)
            || layout!.Monitors.All(m => owner.Workspace.CanvasIdFor(m) != page.CanvasId)) return null;
        var display = layout.Monitors.OrderByDescending(m => m == owner.ActiveDisplay)
            .FirstOrDefault(m => owner.Workspace.PageFor(m) == page);
        return new(key, region, owner.Workspace.PageArea(page), display);
    }

    private static bool TryPageKey(string key, out CanvasPage page) => CanvasPage.TryParseKey(key, out page);

    private Guid? CompositionFocus(ManagedCanvasSession owner)
    {
        if (lastLayoutForeground is { } native && owner.GetLayoutForeground(native.Handle, native) is { } focused) return focused.Id;
        return owner.ActiveWindowId ?? lastFocusedWindow;
    }

    private Dictionary<string, TilingRegion> CopyTilings() => new(tilings, StringComparer.Ordinal);

    private TreeEdit? PreviewTreeEdit(ManagedCanvasSession owner, Dictionary<string, TilingRegion> next, IEnumerable<string> changed,
        IReadOnlyDictionary<Guid, TilingTarget>? overrides = null, string? destinationRegion = null, string? destinationDisplay = null,
        Guid? destinationWindow = null)
    {
        var affected = changed.Distinct(StringComparer.Ordinal).ToArray();
        var targets = new Dictionary<Guid, TilingTarget>();
        var candidates = owner.GetLayoutCandidates().Select(window => window.Id).ToHashSet();
        var known = owner.Workspace.Windows.ToDictionary(window => window.Id);
        foreach (var key in affected)
        {
            if (!next.TryGetValue(key, out var tree)) continue;
            if (!tree.Enabled || LocateTiling(owner, key, tree) is not { } view)
            {
                next[key] = tree with { TitleStack = null, ActiveStackWindow = null };
                continue;
            }
            var reference = view.Display ?? layout!.Monitors.First(monitor => owner.Workspace.CanvasIdFor(monitor) == view.CanvasId);
            var members = tree.Layout.WindowIds.Where(known.ContainsKey)
                .Select(id => new AutomaticTileMember(id, owner.ReadTilingMinimum(id, reference))).ToArray();
            var automatic = BuildAutomaticLayout(view, tree, members, known, overrides, owner.ActiveWindowId);
            if (automatic is null)
            {
                notice = "自动平铺区域没有足够的空位，已保留窗口位置。";
                return null;
            }
            next[key] = tree with { TitleStack = automatic.TitleStack, ActiveStackWindow = automatic.TitleStack?.ActiveWindow };
            if (automatic.NeedsLargerArea) notice = "窗口最小尺寸超过了分配槽位，已保留可操作尺寸。";
            foreach (var placement in automatic.Placements)
            {
                var id = placement.Window;
                if (overrides?.ContainsKey(id) == true) continue;
                var current = known[id];
                if (!candidates.Contains(id))
                {
                    if (current.Bounds == placement.Bounds && current.CanvasId == view.CanvasId
                        && owner.IsTitleStackParked(id) == placement.ParkInStack) continue;
                    notice = "受影响区域内有暂停排布的窗口。恢复该窗口后将继续处理。";
                    return null;
                }
                var display = key == destinationRegion && (destinationWindow is null || destinationWindow == id) ? destinationDisplay : null;
                if (!targets.TryAdd(id, new(placement.Bounds, display, CanvasId: view.CanvasId, ParkInStack: placement.ParkInStack)))
                    return null;
            }
        }
        foreach (var key in affected)
            if (tilings.TryGetValue(key, out var before))
                foreach (var id in before.Layout.WindowIds)
                    if (candidates.Contains(id) && owner.IsTitleStackParked(id) && overrides?.ContainsKey(id) != true)
                        targets.TryAdd(id, new(known[id].Bounds, CanvasId: known[id].CanvasId));
        if (overrides is not null)
            foreach (var (id, target) in overrides) targets[id] = target;
        if (targets.Count == 0) return new(next, null);
        var plan = owner.PreviewTiling(targets);
        if (plan is not null) return new(next, plan.Targets.Count == 0 ? null : plan);
        notice = owner.Message;
        return null;
    }

    private bool ApplyTreeEdit(TreeEdit? edit)
    {
        if (edit is null || session is not { } owner) return false;
        if (edit.Plan is not { } plan)
        {
            PublishTrees(edit.Next, null, edit);
            return true;
        }
        pendingTiling = edit;
        if (owner.ApplyArrangement(plan, DateTimeOffset.UtcNow)) return true;
        pendingTiling = null;
        notice = owner.Message;
        return false;
    }

    private void OnCompositionArrangement(CanvasArrangementPlan plan, bool undone)
    {
        if (undone && ReferenceEquals(tilingUndo?.Plan, plan)) RestoreTreesFromUndo();
        else if (!undone && pendingTiling is { } edit && ReferenceEquals(edit.Plan, plan))
        {
            pendingTiling = null;
            PublishTrees(edit.Next, plan, edit);
            RhineAudioEngine.Play(RhineAudioCue.Lock);
            TryFlashWindowLock(session?.ActiveWindowId ?? plan.Targets.Select(target => (Guid?)target.Id).FirstOrDefault(), phosphor: true, label: "LOCK // TILE");
        }
        else if (!undone) tilingUndo = null;
    }

    private void PublishTrees(Dictionary<string, TilingRegion> next, CanvasArrangementPlan? plan, TreeEdit? edit = null)
    {
        var prior = tilings;
        var floatingBefore = new HashSet<Guid>(floatingWindows);
        if (session is { } owner)
        {
            var live = owner.ManagedIds.ToHashSet();
            var members = next.Where(pair => pair.Value.Enabled && LocateTiling(owner, pair.Key, pair.Value) is not null)
                .SelectMany(pair => pair.Value.Layout.WindowIds).ToHashSet();
            floatingWindows.UnionWith(prior.Where(pair => pair.Value.Enabled && next.GetValueOrDefault(pair.Key)?.Enabled != false
                    && LocateTiling(owner, pair.Key, pair.Value) is not null)
                .SelectMany(pair => pair.Value.Layout.WindowIds).Where(id => live.Contains(id) && !members.Contains(id)));
            floatingWindows.ExceptWith(members);
            floatingWindows.RemoveWhere(id => !live.Contains(id));
            if (edit?.FloatWindows is { } moved) floatingWindows.UnionWith(moved);
            foreach (var key in next.Keys.ToArray())
                if (!prior.TryGetValue(key, out var before) || before != next[key])
                    next[key] = RecordApplicationMatches(owner, next[key]);
        }
        tilings = next;
        if (edit?.Reflow is { } reflow && automaticReflows.GetValueOrDefault(reflow.Key) == reflow.Revision)
            automaticReflows.Remove(reflow.Key);
        tilingUndo = new(prior, plan, floatingBefore);
        CommitTilingPresentation();
    }

    private void RestoreTreesFromUndo()
    {
        var undo = tilingUndo!;
        var removed = tilings.Values.SelectMany(region => region.Layout.WindowIds)
            .Except(undo.Before.Values.SelectMany(region => region.Layout.WindowIds)).ToArray();
        tilings = undo.Before;
        floatingWindows.Clear();
        floatingWindows.UnionWith(undo.FloatingBefore);
        floatingWindows.UnionWith(removed);
        tilingUndo = null;
        CommitTilingPresentation();
    }

    private void CommitTilingPresentation()
    {
        ScheduleCompositionSave();
        InvalidateOverviewPreparation();
        RefreshCompositionView();
        overview?.SetPageCells(CompositionOverviewAreas());
        overview?.SetTiling(CompositionOverviewTiles());
    }

    private TilingRegion RecordApplicationMatches(ManagedCanvasSession owner, TilingRegion region)
    {
        var rules = new Dictionary<Guid, string>();
        foreach (var slot in region.Layout.Assignments)
        {
            var token = slot.Window is { } id ? ApplicationMatch(owner, id) : region.ApplicationMatches?.GetValueOrDefault(slot.Slot);
            if (token is not null) rules[slot.Slot] = token;
        }
        return region with { ApplicationMatches = rules };
    }

    private string? ApplicationMatch(ManagedCanvasSession owner, Guid id)
    {
        if (applicationMatches.TryGetValue(id, out var cached)) return cached;
        return applicationMatches[id] = owner.TryGetIdentity(id, out var identity)
            && NativeWindowIdentityGuard.Executable(identity) is { } path ? JsonWindowGroupStore.ApplicationToken(path) : null;
    }

    private void UndoComposition()
    {
        if (!CanArrange || session is not { } owner) return;
        if (tilingUndo is { Plan: null }) RestoreTreesFromUndo();
        else if (owner.CanUndoArrangement) owner.UndoArrangement(DateTimeOffset.UtcNow);
        else notice = "撤销的窗口已关闭或其位置已改变。";
        RefreshState();
    }

    private void ToggleCurrentTiling()
    {
        if (!CanArrange || session is not { } owner) return;
        var display = owner.ActiveDisplay;
        var view = CurrentTiling(owner, display);
        if (view is null)
        {
            var area = owner.Workspace.CameraFor(display).Bounds;
            view = new($"area/{Guid.NewGuid():N}", new("区域平铺", FibonacciTiling.Empty, area, Enabled: false), area, display);
        }
        var next = CopyTilings();
        next[view.Key] = view.Region with { Enabled = !view.Region.Enabled };
        ApplyTreeEdit(PreviewTreeEdit(owner, next, [view.Key]));
        RefreshState();
    }

    private RegionView? FindAutomaticRegion(ManagedCanvasSession owner, Guid id)
    {
        foreach (var (key, region) in tilings)
            if (region.Enabled && region.Layout.Contains(id) && LocateTiling(owner, key, region) is { } member) return member;
        return owner.Workspace.Windows.FirstOrDefault(window => window.Id == id) is { } window
            ? AutoRegionFor(owner, window) : null;
    }

    private Guid? GetTilingMain(Guid id)
    {
        if (session is not { } owner || FindAutomaticRegion(owner, id) is not { } view) return null;
        var main = view.Region.Layout.WindowIds.FirstOrDefault();
        return main == Guid.Empty ? null : main;
    }

    private void SetAutoTilingMembership(Guid id)
    {
        if (!CanArrange || session is not { } owner || FindAutomaticRegion(owner, id) is not { Region.Enabled: true } view)
        { notice = "请先开启窗口所在区域的自动平铺。"; RefreshState(); return; }
        var next = CopyTilings();
        var tree = view.Region.Layout;
        next[view.Key] = view.Region with { Layout = tree.Contains(id) ? tree.Remove(id) : tree.AppendWindow(id, Reserved(view.Region)) };
        ApplyTreeEdit(PreviewTreeEdit(owner, next, [view.Key]));
        RefreshState();
    }

    private void ToggleAutomaticStrategy(Guid id)
    {
        if (session is { } owner && FindAutomaticRegion(owner, id) is { } view) ToggleAutomaticStrategy(view);
        else { notice = "请先开启窗口所在区域的自动平铺。"; RefreshState(); }
    }

    private void ToggleAutomaticStrategy(RegionView view)
    {
        if (!CanArrange || session is not { } owner) return;
        var next = CopyTilings();
        var strategy = view.Region.Strategy == AutomaticTilingStrategy.RecursiveHalves
            ? AutomaticTilingStrategy.MainAndStack : AutomaticTilingStrategy.RecursiveHalves;
        next[view.Key] = view.Region with { Strategy = strategy };
        ApplyTreeEdit(PreviewTreeEdit(owner, next, [view.Key]));
        RefreshState();
    }

    private static HashSet<Guid>? Reserved(TilingRegion region) => region.ApplicationMatches?.Keys.ToHashSet();
}
