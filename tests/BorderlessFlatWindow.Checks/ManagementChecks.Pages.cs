using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

internal static partial class ManagementChecks
{
    private sealed partial class Harness
    {
        internal bool RejectExclusiveFullscreen;
        internal int PageVisibilityRequests;

        public PageVisibilityResult RequestPageVisibility(RecoverySession recovery, Guid id, bool visible, bool maximized, PixelRect expected)
        {
            if (!recovery.CanMove(id)) return PageVisibilityResult.Declined;
            if (RejectExclusiveFullscreen && !maximized) return PageVisibilityResult.ExclusiveFullscreen;
            var handle = recovery.Journal.Entries.Single(entry => entry.Id == id).Identity.Handle;
            var window = Native[handle];
            Require(window.Bounds == expected.ToRectD() && window.IsMaximized == maximized, "Incorrect page-window identity or state.");
            if (!visible)
                Require(recovery.RecordVisibilityManagement(id) && Saved!.Entries.Single(entry => entry.Id == id).Original.VisibilityManaged,
                    "The application hid before recording its movement authority.");
            PageVisibilityRequests++;
            Native[handle] = window with { IsVisible = visible };
            return PageVisibilityResult.Submitted;
        }
    }

    private static void RestorePagePositions()
    {
        var reference = new DisplayMonitor("main", true, new(0, 0, 2000, 1000), new(0, 0, 2000, 960), 96);
        var compatible = new DisplayMonitor("compatible", false, new(-2020, 0, 0, 1000), new(-2020, 0, 0, 1000), 144);
        var free = new DisplayMonitor("free", false, new(2000, 0, 3900, 1080), new(2000, 0, 3900, 1040), 96);
        var layout = new DisplayLayout([reference, compatible, free]);
        using var h = new Harness(layout: layout);
        var separatePage = new CanvasPage(-8, 120);
        var seed = new Dictionary<string, CanvasPage> { [reference.Identity] = new(675, -170), [compatible.Identity] = separatePage };
        Require(h.Session.RestorePaging(true, seed), "Could not configure saved pages before admission.");
        h.Begin();
        var workspace = h.Session.Workspace;
        var referenceId = workspace.CanvasIdFor(reference);
        var compatibleId = workspace.CanvasIdFor(compatible);
        var freeId = workspace.CanvasIdFor(free);
        var restored = new CanvasPage(separatePage.Column, separatePage.Row, compatibleId);
        Require(h.PageVisibilityRequests == 0 && workspace.HasIndependentPages && layout.Monitors.All(workspace.IsPaged)
            && new[] { referenceId, compatibleId, freeId }.Distinct().Count() == 3
            && workspace.PageFor(reference) == new CanvasPage(675, -170, referenceId)
            && workspace.PageFor(compatible) == restored && workspace.PageFor(free) == new CanvasPage(0, 0, freeId),
            "Startup did not migrate saved positions to the corresponding independent display.");
        var unchanged = workspace.CameraFor(free);
        var turned = new CanvasPage(675, -171, referenceId);
        Require(h.Session.TurnPage(0, -1, Now) && workspace.PageFor(reference) == turned
            && workspace.CameraFor(free) == unchanged && workspace.PageFor(compatible) == restored
            && workspace.SavedPages[$"canvas/{referenceId}"] == turned, "Turning one page shifted another display.");
        h.Tick();
        Require(h.Session.SelectDisplay(free.Identity) && h.Session.TurnPage(1, 0, Now)
            && workspace.PageFor(free) == new CanvasPage(1, 0, freeId) && workspace.PageFor(reference) == turned,
            "The differently proportioned display did not turn its own page.");
        var map = workspace.MapperFor(compatible);
        var fitted = map.WorldToPhysical(map.Camera.Bounds.Center);
        var px = map.ViewportToPhysical(new(100, 100)) - map.ViewportToPhysical(PointD.Zero);
        var center = compatible.WorkArea.ToRectD().Center;
        Require(Math.Abs(fitted.X - center.X) < 1e-7 && Math.Abs(fitted.Y - center.Y) < 1e-7 && Math.Abs(px.X - px.Y) < 1e-7
            && map.Camera.ViewportSize == workspace.PageSizeFor(compatible), "Same-page projection distorted the composition instead of fitting.");
    }

    private static void FullscreenPageRoundTrip()
    {
        foreach (var maximized in new[] { false, true })
        {
            using var h = new Harness();
            h.Begin();
            Require(h.Session.SetPaging(true, Now), h.Session.Message);
            h.Tick();
            var original = h.Native[42].Bounds;
            var id = h.Session.ManagedIds.First();
            var full = h.Layout.Primary.Bounds.ToRectD();
            h.Native[42] = h.Native[42] with { IsMaximized = maximized, HasCaption = maximized, Bounds = full };
            h.Native[43] = h.Native[43] with { IsMinimized = true };
            h.Tick(10, 42);
            Require(h.Session.FullscreenPage(id) == default(CanvasPage) && h.Session.TurnPage(1, 0, Now.AddMilliseconds(20)),
                "Fullscreen did not stay attached to the source page.");
            Require(!h.Native[42].IsVisible && h.Native[43].IsMinimized && h.Session.HasPending
                && h.Session.PendingHandles.Contains(42) && h.Activations == 0, "Page transition changed an unrelated minimized target.");
            var hidden = h.Inspection.Inspect().Entries.Single(entry => entry.Observation.Handle == 42);
            Require(h.Session.IsOverviewTarget(hidden), "An isolated fullscreen window vanished from overview navigation.");
            h.Tick(200, 777);
            Require(h.Session.Focus(id, Now.AddMilliseconds(210)) && h.Native[42].IsVisible && h.Activations == 0,
                "Explicit fullscreen focus ignored the owner page or activated before show confirmation.");
            h.Tick(250, 777);
            Require(h.Activations == 1 && h.Native[42].Bounds == full && h.Native[42].IsMaximized == maximized
                && h.Native[43].IsMinimized && !h.Session.HasPending, "Returning changed native fullscreen, foreground timing or user-minimized state.");
            Require(h.Session.TurnPage(1, 0, Now.AddMilliseconds(300)) && !h.Native[42].IsVisible, "Could not repeat the isolation before pause.");
            h.Session.Pause();
            Require(h.Native[42].IsVisible && h.Native[42].Bounds == original && h.Saved!.Entries.Count == 0,
                "Pause could not restore the initially visible window and retire its journal entry.");
        }
    }

    private static void ExclusiveFullscreenPage()
    {
        using var h = new Harness();
        h.RejectExclusiveFullscreen = true;
        h.Begin();
        Require(h.Session.SetPaging(true, Now), h.Session.Message);
        h.Tick();
        h.Native[42] = h.Native[42] with { HasCaption = false, Bounds = h.Layout.Primary.Bounds.ToRectD() };
        h.Native[43] = h.Native[43] with { IsMinimized = true };
        h.Tick(20, 42);
        Require(h.Session.TurnPage(1, 0, Now.AddMilliseconds(30)) && h.Native[42].IsVisible && h.Native[43].IsMinimized
            && h.PageVisibilityRequests == 0 && h.Session.IsRunning && h.Session.Message.Contains("独占全屏", StringComparison.Ordinal),
            "Exclusive fullscreen or user-minimized input was treated as a movable page window.");
    }
}
