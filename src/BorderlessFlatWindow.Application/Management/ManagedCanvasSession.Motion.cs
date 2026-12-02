using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private sealed record FocusMotion(Guid? Target, PointD From, PointD To, PointD Origin, DateTimeOffset Started);
    private sealed record PageSlide(CanvasPage Destination, PointD From, PointD Origin, DateTimeOffset Started);
    private FocusMotion? focusMotion;
    private PageSlide? pageSlide;
    public CanvasPage? PageTransitionTarget => pageSlide?.Destination;
    public bool HasPageTransition => pageSlide is not null;
    public bool HasCameraTransition => focusMotion is not null || HasPageTransition;
    public static readonly TimeSpan WindowCycleDuration = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan PageSlideDuration = TimeSpan.FromMilliseconds(185);
    public void StopCameraTransition() { CancelCameraTransition(); activation = cycleTarget = null; }

    public bool NavigateWorkspace(PointD position, DateTimeOffset now, nint returnedForeground, bool animate = true)
    {
        if (!IsRunning || busy || NavigationSuspended) return false;
        // Closing the overview returns foreground to the former app. That return
        // is a handoff, not a user request to find a newly parked window.
        lastForeground = returnedForeground;
        ActiveWindowId = managed.Values.FirstOrDefault(window => window.Identity.Handle == returnedForeground)?.Id;
        if (Workspace.IsPaged(ActiveDisplay)) return NavigateToPage(PageAtCameraPosition(position), now, animate);
        if (!animate) return Navigate(position, now);
        var origin = focusMotion?.Origin ?? Workspace.Camera.Position;
        focusMotion = new(null, Workspace.Camera.Position, position, origin, now);
        activation = cycleTarget = null; return true;
    }

    public bool AdvanceCameraTransition(DateTimeOffset now)
    {
        if (pageSlide is { } slide) return AdvancePageTransition(slide, now, finish: NavigationSuspended);
        if (focusMotion is not { } motion || !IsRunning || busy || NavigationSuspended) return false;
        if (motion.Target is { } target && !managed.ContainsKey(target)) { CancelCameraTransition(); return false; }
        busy = true;
        try
        {
            var progress = Math.Clamp((now - motion.Started).TotalMilliseconds / WindowCycleDuration.TotalMilliseconds, 0, 1);
            var eased = progress * progress * (3 - 2 * progress);
            var position = progress >= 1 ? motion.To : new PointD(motion.From.X + (motion.To.X - motion.From.X) * eased, motion.From.Y + (motion.To.Y - motion.From.Y) * eased);
            if (!ApplyCamera(position, now, recordHistory: false, progress >= 1 ? motion.Target : null))
            { CancelCameraTransition(); return false; }
            if (motion.Target is { } focused && !managed.ContainsKey(focused)) return false;
            if (progress >= 1)
            {
                focusMotion = null; Workspace.RecordNavigationOrigin(motion.Origin);
                activation = motion.Target; CompleteActivation();
            }
            return true;
        }
        catch (Exception error) when (IsExpected(error)) { PauseInternal($"视角过渡失败，已暂停恢复：{error.Message}"); return false; }
        finally { ExitBusy(); }
    }

    private CanvasPage PageAtCameraPosition(PointD position)
    {
        var size = Workspace.PageSizeFor(ActiveDisplay);
        return Workspace.PageAt(ActiveDisplay, position + new PointD(size.Width / 2, size.Height / 2));
    }

    private bool NavigateToPage(CanvasPage destination, DateTimeOffset now, bool animate)
    {
        if (!destination.IsValid || destination.CanvasId != Workspace.CanvasIdFor(ActiveDisplay)) return false;
        var current = PageTransitionTarget ?? Workspace.PageFor(ActiveDisplay);
        var nearby = Math.Abs(destination.Column - current.Column) <= 1 && Math.Abs(destination.Row - current.Row) <= 1;
        // The OS owns the rectangle of a visible maximized or fullscreen window.
        if (!animate || !nearby || pageWindows.Values.Any(window => !window.Hidden && SameDisplay(window.Display, Workspace.ActiveDisplay)))
            return Navigate(Workspace.PageArea(destination).Position, now);
        if (destination == current) return true;
        if (pageSlide is null && !CanAcceptCameraNavigation) return false;
        StopCameraTransition();
        var from = Workspace.Camera.Position;
        pageSlide = new(destination, from, pageSlide?.Origin ?? from, now);
        return true;
    }

    private bool FinishPageTransition(DateTimeOffset now)
        => pageSlide is not { } slide || AdvancePageTransition(slide, now, finish: true);

    private bool AdvancePageTransition(PageSlide slide, DateTimeOffset now, bool finish)
    {
        if (!IsRunning || busy || nativeDrag is not null || projectionHandoff is not null || pendingLayout is not null
            || restoringWindow is not null || HasPageWindowOperation || AwaitingMixedDpiMove || AwaitingRegion) return false;
        busy = true;
        try
        {
            var target = Workspace.PageArea(slide.Destination).Position;
            var progress = finish ? 1 : Math.Clamp((now - slide.Started).TotalMilliseconds / PageSlideDuration.TotalMilliseconds, 0, 1);
            if (progress < 1)
            {
                var eased = progress * progress * (3 - 2 * progress);
                var position = new PointD(slide.From.X + (target.X - slide.From.X) * eased,
                    slide.From.Y + (target.Y - slide.From.Y) * eased);
                if (position == Workspace.Camera.Position || ApplyCamera(position, now, recordHistory: false, pageFrame: true)) return true;
            }
            if (!IsRunning) return false;
            if (ApplyCamera(target, now, recordHistory: false))
            {
                pageSlide = null;
                Workspace.RecordNavigationOrigin(slide.Origin);
                return true;
            }
            if (!IsRunning) return false;
            if (!ApplyCamera(slide.Origin, now, recordHistory: false) && IsRunning)
                PauseInternal("翻页位置无法确认，已暂停恢复。");
            pageSlide = null;
            return false;
        }
        catch (Exception error) when (IsExpected(error)) { PauseInternal($"翻页过渡失败，已暂停恢复：{error.Message}"); return false; }
        finally { ExitBusy(); }
    }

    private void ResetPageTransition()
    {
        if (pageSlide is { } slide) Workspace.SetCameraPosition(slide.Origin);
        pageSlide = null;
    }

    private void CancelCameraTransition()
    {
        if (focusMotion is { } motion) Workspace.RecordNavigationOrigin(motion.Origin);
        focusMotion = null;
    }
}
