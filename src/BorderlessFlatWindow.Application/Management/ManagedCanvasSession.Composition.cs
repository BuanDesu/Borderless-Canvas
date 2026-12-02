using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    public bool SetPaging(bool enabled, DateTimeOffset now)
    {
        if (!CanAcceptCameraNavigation || HasPending || busy || !FinishPageTransition(now)) return false;
        if (Workspace.Paging == enabled) return true;
        StopCameraTransition();
        var previous = Workspace.CapturePaging();
        var beforeViews = Workspace.CaptureCanvasViews(layout);
        var beforeOwners = managed.ToDictionary(pair => pair.Key, pair => pair.Value.DisplayIdentity);
        var beforeStacks = managed.Values.Where(state => state.ParkedInStack).ToArray();
        var independent = Workspace.HasIndependentPages;
        Workspace.ChangePaging(layout, enabled);
        var changedCanvas = Workspace.HasIndependentPages != independent;
        if (changedCanvas) ReassignWindowCanvases(beforeViews, layout, trustNativeHost: !independent);
        foreach (var state in beforeStacks) state.ParkedInStack = false;
        if (Navigate(Workspace.Camera.Position, now, recordHistory: false))
        {
            lastArrangement = null;
            arrangementOwner = new();
            return true;
        }
        Workspace.RollbackPaging(previous);
        foreach (var (id, owner) in beforeOwners)
            if (managed.TryGetValue(id, out var state)) state.DisplayIdentity = owner;
        foreach (var state in beforeStacks) state.ParkedInStack = true;
        return false;
    }

    public bool RestorePaging(bool enabled, IReadOnlyDictionary<string, CanvasPage> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ObjectDisposedException.ThrowIf(disposed, this);
        return !IsRunning && !busy && Workspace.RestorePaging(layout, enabled, pages);
    }

    public bool TurnPage(int dx, int dy, DateTimeOffset now, bool animate = false)
    {
        if (!Workspace.IsPaged(ActiveDisplay) || !IsRunning || busy || NavigationSuspended || dx == 0 && dy == 0
            || pageSlide is null && !CanAcceptCameraNavigation) return false;
        var page = PageTransitionTarget ?? Workspace.PageFor(ActiveDisplay);
        var next = new CanvasPage(checked(page.Column + dx), checked(page.Row + dy), page.CanvasId);
        if (!next.IsValid) return false;
        return NavigateToPage(next, now, animate);
    }

    public bool? AdjacentPages(string a, string b)
    {
        var first = layout.Monitors.FirstOrDefault(m => SameDisplay(m.Identity, a));
        var second = layout.Monitors.FirstOrDefault(m => SameDisplay(m.Identity, b));
        if (first is null || second is null || !Workspace.IsPaged(first) || !Workspace.IsPaged(second)) return null;
        var x = Workspace.PageFor(first);
        var y = Workspace.PageFor(second);
        if (x.CanvasId != y.CanvasId) return false;
        if (x == y) return true;
        foreach (var (direction, dx, dy) in new[] { (DisplayDirection.Left,-1,0),(DisplayDirection.Right,1,0),
            (DisplayDirection.Up,0,-1),(DisplayDirection.Down,0,1) })
            if (layout.FindAdjacent(first, direction) == second && y.Column - x.Column == dx && y.Row - x.Row == dy) return true;
        return false;
    }

    public CanvasArrangementPlan? PreviewTiles(DisplayMonitor monitor, IReadOnlyDictionary<Guid, RectD> windows)
    {
        if (!IsRunning || busy || HasPending || !layout.Monitors.Contains(monitor)) return null;
        var source = Workspace.Windows;
        var projectors = Projectors();
        var targets = new List<CanvasWindow>();
        foreach (var pair in windows)
        {
            if (!managed.TryGetValue(pair.Key, out var state) || state.Suspended ||
                !TryPlanPlacement(pair.Value, state, projectors, out _, monitor.Identity)) return null;
            targets.Add(Workspace.GetWindow(pair.Key) with { Bounds = pair.Value });
        }
        return DisplayArrangement(source, targets, monitor, allowResize: true);
    }

    public event Action<CanvasArrangementPlan, bool>? ArrangementPublished;
    public bool TryGetIdentity(Guid id, out NativeWindowIdentity identity)
    {
        if (managed.TryGetValue(id, out var window)) { identity = window.Identity; return true; }
        identity = default; return false;
    }
}
