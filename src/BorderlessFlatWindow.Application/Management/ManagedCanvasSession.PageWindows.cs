using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private sealed class PageWindow(string display, CanvasPage page, PixelRect bounds, bool maximized)
    {
        internal readonly string Display = display;
        internal readonly CanvasPage Page = page;
        internal readonly PixelRect Bounds = bounds;
        internal readonly bool Maximized = maximized;
        internal bool Hidden, HideBlocked, HeldFocus, FocusRequested;
        internal DateTimeOffset? VisibilityDeadline;
        internal nint ForegroundBeforeShow;
    }

    private readonly Dictionary<Guid, PageWindow> pageWindows = [];
    private bool HasPageWindowOperation => pageWindows.Values.Any(window => window.VisibilityDeadline is not null);
    public CanvasPage? FullscreenPage(Guid id) => pageWindows.TryGetValue(id, out var window) ? window.Page : null;

    public string? StartupUnsupported(InspectedWindow entry)
    {
        var reason = Unsupported(entry, layout);
        return reason is not null && DescribeInitialPageWindow(entry) is not null ? null : reason;
    }

    private PageWindow? DescribeInitialPageWindow(InspectedWindow entry)
    {
        var observed = entry.Observation;
        if (!Workspace.Paging || entry.Id is null || !entry.Admission.IsAdmitted || observed.Identity is not { IsValid: true } identity
            || observed is not { IsVisible: true, IsMinimized: false, IsEnabled: not false, Bounds: { } bounds }
            || !observed.IsMaximized && !(observed.HasCaption == false && IsFullScreen(observed))) return null;
        var actual = PixelBounds(bounds);
        var display = layout.MonitorFor(actual);
        return Workspace.IsPaged(display) && motion.CanCapturePageWindow(identity, observed.IsMaximized, actual)
            ? new(display.Identity, Workspace.PageFor(display), actual, observed.IsMaximized) : null;
    }

    private static PixelRect PixelBounds(RectD bounds) => new(checked((int)bounds.Position.X), checked((int)bounds.Position.Y),
        checked((int)bounds.Right), checked((int)bounds.Bottom));

    private CanvasWindow CaptureOrdinaryPageBounds(Managed state, CanvasWindow window, PixelRect physical)
    {
        if (!state.CaptureOrdinaryPageBounds) return window;
        var display = layout.MonitorFor(physical);
        state.DisplayIdentity = display.Identity;
        state.CaptureOrdinaryPageBounds = false;
        var ordinary = window with { Bounds = Workspace.MapperFor(display).PhysicalToWorld(physical), CanvasId = Workspace.CanvasIdFor(display) };
        Workspace.UpsertWindow(ordinary);
        return ordinary;
    }

    private void AddPageWindowMirrors(List<CanvasMirror> result, DisplayProjection[] projectors)
    {
        foreach (var (id, page) in pageWindows)
        {
            if (!managed.TryGetValue(id, out var state)) continue;
            foreach (var display in projectors)
            {
                if (SameDisplay(display.Monitor.Identity, page.Display) || !Workspace.IsPaged(display.Monitor)
                    || Workspace.PageFor(display.Monitor) != page.Page
                    || !display.Mapper.TryProjectWindow(Workspace.PageArea(page.Page), out var physical)
                    || !WindowPlacementPlanner.WithinBudget(physical)) continue;
                // Fullscreen views never acquire a second real HWND or relocate the owner monitor.
                result.Add(new(id, state.Identity, display.Monitor.Identity, physical, physical,
                    new(PointD.Zero, new(1, 1)), false));
            }
        }
    }

    private bool ObservePageWindows(IReadOnlyDictionary<nint, InspectedWindow> entries, nint foreground, DateTimeOffset now)
    {
        foreach (var (id, page) in pageWindows.ToArray())
        {
            if (!managed.TryGetValue(id, out var state)) { pageWindows.Remove(id); continue; }
            if (!entries.TryGetValue(state.Identity.Handle, out var entry) || entry.Id != id
                || entry.Observation.Identity != state.Identity) continue;
            var observation = entry.Observation;
            // An iconic window was minimized by the user/app. Never reveal it as a side effect of navigation.
            if (observation.IsMinimized) { pageWindows.Remove(id); continue; }
            if (page.VisibilityDeadline is { } deadline)
            {
                if (page.Hidden == observation.IsVisible) // Show when hidden; hide when visible.
                {
                    page.VisibilityDeadline = null;
                    page.Hidden = !observation.IsVisible;
                    if (!page.Hidden)
                    {
                        if (!PageSpecialStateMatches(observation, page))
                        {
                            pageWindows.Remove(id);
                            Message = "应用在隐藏期间改变了全屏状态，已显示当前窗口；可在应用中恢复全屏。";
                        }
                        else if ((page.HeldFocus || page.FocusRequested) && SameDisplay(page.Display, Workspace.ActiveDisplay)
                            && (foreground == page.ForegroundBeforeShow || foreground == state.Identity.Handle))
                            ActivatePageWindow(state);
                        page.FocusRequested = false;
                    }
                }
                else if (now >= deadline && !RecoverPageWindow(state, "未能核验翻页窗口的显示状态。")) return false;
                continue;
            }
            if (page.Hidden && observation.IsVisible)
            {
                // The app already revealed itself. Preserve the page association and do not fight a foreground change.
                page.Hidden = false;
                page.HideBlocked = true;
            }
            if (!page.Hidden && (!observation.IsVisible || !PageSpecialStateMatches(observation, page))) pageWindows.Remove(id);
        }
        if (!Workspace.Paging) return true;
        foreach (var state in managed.Values)
        {
            if (pageWindows.ContainsKey(state.Id) || state.Parked || nativeDrag?.Window == state.Id
                || !entries.TryGetValue(state.Identity.Handle, out var entry) || entry.Id != state.Id || entry.Observation.Identity != state.Identity
                || !entry.Admission.IsAdmitted || entry.Observation is not { IsAlive: true, IsVisible: true, IsMinimized: false, Bounds: { } bounds }
                || !(entry.Observation.IsMaximized || entry.Observation.HasCaption == false && IsFullScreen(entry.Observation, state))) continue;
            var actual = PixelBounds(bounds);
            var display = layout.MonitorFor(actual);
            if (!Workspace.IsPaged(display)) continue;
            var page = Workspace.PageFor(display);
            var window = Workspace.GetWindow(state.Id);
            if (!SameDisplay(display.Identity, state.DisplayIdentity) && Workspace.PageAt(window.CanvasId, window.Bounds.Center) != page)
            {
                state.DisplayIdentity = display.Identity;
                state.CaptureOrdinaryPageBounds = true;
                Workspace.UpsertWindow(window with { Bounds = Workspace.PageArea(page), CanvasId = page.CanvasId });
                InvalidateArrangementFor(state.Id);
                ExternalPlacementPublished?.Invoke(state.Id);
            }
            pageWindows.Add(state.Id, new(display.Identity, page, actual, entry.Observation.IsMaximized));
        }
        return true;
    }

    private bool PageSpecialStateMatches(WindowObservation observed, PageWindow page)
        => observed.IsMaximized == page.Maximized && (page.Maximized || observed.HasCaption == false && IsFullScreen(observed))
            && observed.Bounds == page.Bounds.ToRectD();

    private bool PageIsVisible(PageWindow page)
        => layout.Monitors.FirstOrDefault(display => SameDisplay(display.Identity, page.Display)) is not { } monitor
            || !Workspace.IsPaged(monitor) || Workspace.PageFor(monitor) == page.Page;

    private bool UpdatePageWindowVisibility(DateTimeOffset now, nint foreground)
    {
        if (nativeDrag is not null || pendingNativeTransfer is not null || pendingLayout is not null || restoringWindow is not null || projectionHandoff is not null) return true;
        foreach (var (id, page) in pageWindows.ToArray())
        {
            if (!managed.TryGetValue(id, out var state)) { pageWindows.Remove(id); continue; }
            if (PageIsVisible(page)) { page.HideBlocked = false; continue; }
            if (page.Hidden || page.VisibilityDeadline is not null || page.HideBlocked) continue;
            page.HeldFocus = foreground == state.Identity.Handle;
            var result = motion.RequestPageVisibility(recovery!, state.RecoveryId, visible: false, page.Maximized, page.Bounds);
            if (result == PageVisibilityResult.Submitted) page.VisibilityDeadline = now.AddMilliseconds(1500);
            else
            {
                page.HideBlocked = true;
                Message = result == PageVisibilityResult.ExclusiveFullscreen
                    ? "独占全屏由应用管理。退出全屏后可继续使用页面隔离。"
                    : "应用当前无法安全离开全屏页，已保留现有窗口状态。";
            }
        }
        // The outgoing surface may change the foreground. Wait until it is hidden before remembering the new focus baseline.
        if (pageWindows.Values.Any(page => !page.Hidden && page.VisibilityDeadline is not null)) return true;
        foreach (var (id, page) in pageWindows.ToArray())
        {
            if (!page.Hidden || page.VisibilityDeadline is not null || !PageIsVisible(page)) continue;
            var state = managed[id];
            var result = motion.RequestPageVisibility(recovery!, state.RecoveryId, visible: true, page.Maximized, page.Bounds);
            if (result is PageVisibilityResult.Submitted or PageVisibilityResult.AlreadyInState)
            {
                page.VisibilityDeadline = now.AddMilliseconds(1500);
                page.ForegroundBeforeShow = foreground;
            }
            else if (!RecoverPageWindow(state, "应用未接受全屏页显示请求。")) return false;
        }
        if (!Workspace.Paging)
            foreach (var (id, page) in pageWindows.ToArray())
                if (!page.Hidden && page.VisibilityDeadline is null) pageWindows.Remove(id);
        return true;
    }

    private bool RecoverPageWindow(Managed state, string reason)
    {
        pageWindows.Remove(state.Id);
        if (RecoverProjectionWindow(state, reason)) return true;
        PauseInternal(reason + " 已暂停以恢复受管窗口。");
        return false;
    }

    private bool FocusPageWindow(Managed state, PageWindow page, DateTimeOffset now, bool activate)
    {
        if (HasPending || !SelectDisplay(page.Display)) return false;
        if (!page.Hidden && PageIsVisible(page)) return !activate || ActivatePageWindow(state);
        page.FocusRequested = activate;
        if (Navigate(Workspace.PageArea(page.Page).Position, now)) return true;
        page.FocusRequested = false;
        return false;
    }

    private bool ActivatePageWindow(Managed state)
    {
        if (motion.RequestActivation(recovery!, state.RecoveryId)) return true;
        Message = "已显示全屏页，Windows 未允许自动聚焦；可直接点击窗口。";
        return false;
    }
}
