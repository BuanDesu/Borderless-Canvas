using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private readonly System.Windows.Forms.Timer automaticTilingTimer = new() { Interval = 200 };
    private readonly Dictionary<string, long> automaticReflows = new(StringComparer.Ordinal);
    private long automaticRevision;
    private DateTimeOffset retryAutomaticTilingAt;

    private bool PreserveNewWindowPlacement(ManagedCanvasSession owner) => owner.Workspace.Paging
        || tilings.Values.Any(region => region.Area is not null && region.Enabled);

    private void FlagAutomaticReflow(string key)
    {
        automaticReflows[key] = ++automaticRevision;
        retryAutomaticTilingAt = default;
    }

    private void OnExternalPlacementPublished(Guid id)
    {
        floatingWindows.Add(id);
        var next = CopyTilings();
        var affected = RemoveFromTrees(next, id);
        if (pendingTiling is { } staged)
            foreach (var key in RemoveFromTrees(staged.Next, id)) FlagAutomaticReflow(key);
        if (affected.Count == 0) return;
        if (session is { } owner)
            foreach (var key in affected) next[key] = RecordApplicationMatches(owner, next[key]);
        tilings = next;
        if (tilingUndo is { } undo)
        {
            RemoveFromTrees(undo.Before, id);
            undo.FloatingBefore.Add(id);
        }
        foreach (var key in affected) FlagAutomaticReflow(key);
        CommitTilingPresentation();
    }

    private bool CanProcessAutomaticTiling => CanArrange && !reading && pendingTiling is null && !OperationSelectionActive
        && gestures?.HasGesture != true && navigationState is not { Crosshair: true };

    private void ScheduleAutomaticTiling()
    {
        if (!CanProcessAutomaticTiling || session is not { } owner)
        { automaticTilingTimer.Stop(); return; }
        if (!owner.Workspace.Paging && !tilings.Values.Any(region => region.Area is not null && region.Enabled))
        { automaticTilingTimer.Stop(); return; }
        var live = owner.ManagedIds.ToHashSet();
        var active = ActiveTilingRegions(owner).ToArray();
        var assigned = active.SelectMany(view => view.Region.Layout.WindowIds).ToHashSet();
        if (active.Any(view => automaticReflows.ContainsKey(view.Key) || view.Region.Layout.WindowIds.Any(id => !live.Contains(id)))
            || owner.GetLayoutCandidates().Any(window => !assigned.Contains(window.Id) && !floatingWindows.Contains(window.Id)
                && AutoRegionFor(owner, window) is not null)) automaticTilingTimer.Start();
        else automaticTilingTimer.Stop();
    }

    private void RunAutomaticTiling()
    {
        if (!CanProcessAutomaticTiling || session is not { } owner)
        { automaticTilingTimer.Stop(); return; }
        var now = DateTimeOffset.UtcNow;
        if (now < retryAutomaticTilingAt) return;
        automaticTilingTimer.Stop();
        try
        {
            if (!UpdateAutomaticTiling(owner)) retryAutomaticTilingAt = now.AddSeconds(1);
            RefreshState();
        }
        catch (Exception error) when (Expected(error))
        {
            owner.Pause($"自动平铺未完成，已暂停恢复：{error.Message}");
            notice = owner.Message;
            RefreshState();
        }
    }

    private IEnumerable<RegionView> ActiveTilingRegions(ManagedCanvasSession owner) =>
        tilings.Where(pair => pair.Value.Enabled).Select(pair => LocateTiling(owner, pair.Key, pair.Value)).OfType<RegionView>();

    private sealed record Reservation(RegionView View, Guid Slot, string Token);
    private sealed record PendingTile(CanvasWindow Window, RegionView View, Guid? Reservation);

    private bool UpdateAutomaticTiling(ManagedCanvasSession owner)
    {
        var live = owner.ManagedIds.ToHashSet();
        floatingWindows.RemoveWhere(id => !live.Contains(id));
        foreach (var id in applicationMatches.Keys.Where(id => !live.Contains(id)).ToArray()) applicationMatches.Remove(id);
        var regions = ActiveTilingRegions(owner).ToArray();
        var assigned = regions.SelectMany(view => view.Region.Layout.WindowIds).ToHashSet();
        var incoming = owner.GetLayoutCandidates().Where(window => !assigned.Contains(window.Id) && !floatingWindows.Contains(window.Id))
            .OrderBy(window => owner.GetAdmissionOrder(window.Id)).ToArray();
        var reservations = regions.SelectMany(view => view.Region.Layout.EmptySlots
            .Select(slot => (Slot: slot, Token: view.Region.ApplicationMatches?.GetValueOrDefault(slot)))
            .Where(slot => slot.Token is not null).Select(slot => new Reservation(view, slot.Slot, slot.Token!)))
            .GroupBy(slot => (slot.View.CanvasId, slot.Token))
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());
        var matches = incoming.GroupBy(window => (window.CanvasId, Token: ApplicationMatch(owner, window.Id)))
            .ToDictionary(group => group.Key, group => group.Count());
        var pending = new List<PendingTile>();
        foreach (var window in incoming)
        {
            var token = ApplicationMatch(owner, window.Id);
            if (token is not null && matches.GetValueOrDefault((window.CanvasId, token)) == 1
                && reservations.TryGetValue((window.CanvasId, token), out var reservation) && reservation.View.Display is not null)
                pending.Add(new(window, reservation.View, reservation.Slot));
            else if (AutoRegionFor(owner, window) is { } ordinary)
                pending.Add(new(window, ordinary, null));
        }

        foreach (var group in pending.GroupBy(item => item.View.Key))
        {
            var batch = group.ToArray();
            var view = batch[0].View;
            if (TryAutomaticEdit(owner, view, batch, live)) return true;
            if (batch.Length > 1)
                foreach (var item in batch)
                    if (TryAutomaticEdit(owner, view, [item], live)) return true;
        }
        foreach (var view in regions)
            if ((automaticReflows.ContainsKey(view.Key) || view.Region.Layout.WindowIds.Any(id => !live.Contains(id)))
                && TryAutomaticEdit(owner, view, [], live)) return true;
        return false;
    }

    private bool TryAutomaticEdit(ManagedCanvasSession owner, RegionView view, IReadOnlyList<PendingTile> pending, IReadOnlySet<Guid> live)
    {
        var tree = view.Region.Layout;
        foreach (var id in tree.WindowIds.Where(id => !live.Contains(id)).ToArray()) tree = tree.Remove(id);
        foreach (var item in pending)
            tree = item.Reservation is { } slot ? tree.FillSlot(slot, item.Window.Id) : tree.AppendWindow(item.Window.Id, Reserved(view.Region));
        var next = CopyTilings();
        next[view.Key] = view.Region with { Layout = tree };
        if (PreviewTreeEdit(owner, next, [view.Key]) is not { } edit) return false;
        if (automaticReflows.TryGetValue(view.Key, out var revision)) edit = edit with { Reflow = (view.Key, revision) };
        return ApplyTreeEdit(edit);
    }

    private RegionView? AutoRegionFor(ManagedCanvasSession owner, CanvasWindow window)
    {
        if (layout is null) return null;
        var displays = layout.Monitors.Where(m => owner.Workspace.CanShowOn(window, m)).OrderByDescending(m => m == owner.ActiveDisplay);
        if (owner.TryGetIdentity(window.Id, out var identity) && owner.GetLayoutForeground(identity.Handle, identity) is { } physical
            && owner.Workspace.CanShowOn(window, physical.Monitor))
        {
            if (owner.Workspace.IsPaged(physical.Monitor))
                return CurrentTiling(owner, physical.Monitor) is { Region.Enabled: true } visible ? visible : null;
            displays = layout.Monitors.Where(m => owner.Workspace.CanShowOn(window, m)).OrderByDescending(m => m == physical.Monitor);
        }
        return displays.Select(m => CurrentTiling(owner, m, window.Bounds.Center))
            .FirstOrDefault(region => region is { Region.Enabled: true } && region.Area.Contains(window.Bounds.Center));
    }
}
