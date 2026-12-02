using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Geometry;

internal static partial class ManagementChecks
{
    private static IEnumerable<(string Name, Action Run)> MixedDpiCases()
    {
        yield return ("Mixed-DPI projection keeps within-screen pan responsive and verifies handoff DPI and size", MixedDpiPan);
        yield return ("Mixed-DPI arrangement validates an unchanged logical layout until native dimensions settle", MixedDpiArrangement);
        yield return ("A mixed-DPI move to an unexpected position pauses and restores the complete group", MixedDpiWrongPosition);
        yield return ("Fixed-DPI windows preserve world size when native scaling follows their top-left monitor", () => FixedDpiCrossing(expectedScale: true));
        yield return ("Fixed-DPI correction refuses a size inconsistent with the known screen-scale ratio", () => FixedDpiCrossing(expectedScale: false));
        yield return ("A verified overlapping projection moves one native window without editing the canvas or its cameras", OverlapHandoff);
        yield return ("A partial projection crops source pixels and can hand off across an outer desktop edge", PartialOverlapHandoff);
        yield return ("An incompatible monitor seam requires verified native clipping before input handoff", ClippedSeamOverlapHandoff);
        yield return ("Cross-screen drag preserves logical grip and publishes one undoable world change", NativeDragDrop);
        yield return ("A 150-percent camera revealing a parked 100-percent window leaves the actual HWND parked", PassiveMixedDpiOverlap);
        yield return ("An oversized newcomer intersecting a seam keeps its original physical rectangle", OversizedAdmission);
        yield return ("A native title drag cannot drop into a distant free camera", RemoteNativeDrag);
        yield return ("A precise native preflight failure isolates one window and keeps the other camera moves", IsolatedNativePreflight);
        yield return ("A bounded per-monitor DPI suggestion is corrected with verified source geometry", DpiSuggestedBounds);
    }

    private static void IsolatedNativePreflight()
    {
        using var h = new Harness(multiple: true);
        h.Begin();
        var original = h.Native[42].Bounds;
        h.RejectPreflightHandle = 42;
        Require(h.Session.Pan(new PointD(50, 0), Now), "A precise preflight rejection stopped the other camera moves.");
        h.Tick();
        Require(h.Session.IsRunning && h.Restorations == 1 && h.Session.ManagedHandles.SequenceEqual(new nint[] { 43 })
            && h.Native[42].Bounds == original && h.Native[43].Bounds == Rect(850, 140) && h.Saved!.Entries.Count == 1,
            "A precise preflight failure released unrelated recovery owners or failed to restore the identified HWND.");
    }

    private static void DpiSuggestedBounds()
    {
        using var h = new Harness(multiple: true);
        h.DpiByHandle[42] = new(96, true);
        h.Begin();
        var plan = h.Session.PreviewDisplayMove(h.Session.GetLayoutForeground(42)!.Value.Id, DisplayDirection.Left);
        h.Delayed = true;
        Require(plan is not null && h.Session.ApplyArrangement(plan, Now), "Could not stage a native DPI move.");
        var move = h.LastBatch.Single();
        var drift = new PixelRect(move.Target.Left + 20, move.Target.Top + 10, move.Target.Left + 1460, move.Target.Top + 1090);
        h.DpiByHandle[42] = new(144, true);
        h.Native[42] = h.Native[42] with { Bounds = drift.ToRectD() };
        h.Tick(5); h.Tick(80);
        Require(h.Session.HasPending && h.LastBatch.Single() is { Kind: WindowMotionKind.Layout, ExpectedDpi: 144 } correction
            && correction.Target == move.Target && correction.ExpectedSource == drift,
            "The native DPI suggestion was not reconciled with the exact planned rectangle.");
        h.Apply(h.LastBatch);
        h.Tick(90); h.Tick(170);
        Require(h.Session.IsRunning && h.Session.CanUndoArrangement && h.Native[42].Bounds == move.Target.ToRectD(),
            "The exact post-suggestion rectangle did not publish the layout.");
    }

    private static void PassiveMixedDpiOverlap()
    {
        using var h = new Harness(multiple: true);
        h.DpiByHandle[42] = new(96, true);
        h.Begin();
        var home = h.Session.Workspace.Camera.Position;
        var secondary = h.Layout.Monitors.Single(monitor => !monitor.IsPrimary);
        Require(h.Session.Navigate(new PointD(8000, 0), Now), "Could not leave the source viewport.");
        h.Tick(10); h.Tick(80);
        var parked = h.Native[42].Bounds;
        var batches = h.Batches;
        Require(h.Session.SelectDisplay(secondary.Identity) && h.Session.Navigate(home, Now.AddMilliseconds(100)),
            "Could not reveal the parked window from the alternate camera.");
        h.Tick(105);
        Require(h.Session.IsRunning && h.Session.ParkedCount == 2 && h.Native[42].Bounds == parked
            && h.Batches == batches && h.Session.MirrorProjections().Any(projection => projection.Identity.Handle == 42 && projection.AllowsHandoff),
            "Seeing a window on the other-DPI camera moved the native window, or disabled an explicit click.");
    }

    private static void OversizedAdmission()
    {
        using var h = new Harness(multiple: true);
        h.Begin();
        var secondary = h.Layout.Monitors.Single(monitor => !monitor.IsPrimary);
        Require(h.Session.SelectDisplay(secondary.Identity) && h.Session.Navigate(new PointD(900, 120), Now),
            "Could not position the secondary view.");
        h.Tick();
        var native = Rect(-500, 140, 2390, 760);
        h.Native[50] = Window(50, native);
        var newcomer = h.Selected().Single(entry => entry.Observation.Handle == 50);
        Require(h.Session.AddWindows([newcomer], Now), h.Session.Message);
        Require(h.LastBatch.Single() is { RegionOnly: true } move && move.Target.ToRectD() == native,
            "A large newcomer had its existing native placement reissued or resized.");
        h.Tick();
        Require(h.Session.IsRunning && h.Session.ManagedCount == 3 && h.Native[50].Bounds == native,
            "A clipped oversized newcomer paused the canvas or moved an unrelated HWND.");
    }

    private static void RemoteNativeDrag()
    {
        using var h = new Harness(multiple: true);
        h.Begin();
        var secondary = h.Layout.Monitors.Single(monitor => !monitor.IsPrimary);
        Require(h.Session.SelectDisplay(secondary.Identity) && h.Session.Navigate(new PointD(8500, 0), Now)
            && h.Session.SelectDisplay(h.Layout.Primary.Identity), "Could not establish a distant alternate viewport.");
        h.Tick();
        var original = h.Native[42].Bounds;
        var before = h.Session.Workspace.Windows.ToArray();
        h.Session.BeginNativeDrag(42, new PointD(125, 160), 10);
        var release = new PointD(-1650, 10);
        h.Native[42] = h.Native[42] with { Bounds = Rect(-1675, -18, 960, 720) };
        Require(h.Session.NativeDragPreview(release) is null, "A distant camera offered an ordinary drop.");
        h.Session.FinishNativeDrag(42, release, 20, 0, h.Inspection.Inspect(), Now);
        h.Tick(160); h.Tick(240);
        Require(h.Session.IsRunning && h.Session.Workspace.Windows.SequenceEqual(before) && h.Native[42].Bounds == original
            && !h.Session.CanUndoArrangement, "An ordinary drag into a distant viewport changed its world placement or undo.");
    }

    private static void OverlapHandoff()
    {
        using var h = new Harness(multiple: true, sameDpi: true);
        h.Begin();
        var primary = h.Session.Workspace.Camera;
        var secondary = h.Layout.Monitors.Single(monitor => !monitor.IsPrimary);
        Require(h.Session.SelectDisplay(secondary.Identity) && h.Session.Navigate(primary.Position, Now), "Could not overlap the two views.");
        h.Tick();
        var before = h.Session.Workspace.Windows.ToArray();
        var other = h.Native[43].Bounds;
        var secondaryCamera = h.Session.Workspace.Camera;
        var mirror = h.Session.MirrorProjections().Single(projection => projection.Identity.Handle == 42);
        Require(h.Session.TryHandoffMirror(mirror, Now) && !h.Session.IsMirrorOnDisplay(mirror), "Unobserved handoff was already interactive.");
        h.Tick();
        Require(h.Session.IsMirrorOnDisplay(mirror) && h.Native[42].Bounds == mirror.PhysicalBounds.ToRectD()
            && h.Native[43].Bounds == other && h.Activations == 0 && h.Session.Workspace.Windows.SequenceEqual(before)
            && h.Session.Workspace.CameraFor(h.Layout.Primary) == primary && h.Session.Workspace.Camera == secondaryCamera,
            "Handoff moved another window, changed focus, or edited the shared canvas.");
    }

    private static void PartialOverlapHandoff()
    {
        using var h = new Harness(multiple: true, sameDpi: true);
        h.Begin();
        var secondary = h.Layout.Monitors.Single(monitor => !monitor.IsPrimary);
        Require(h.Session.SelectDisplay(secondary.Identity) && h.Session.Navigate(new PointD(2150, 240), Now), "Could not overlap the two views.");
        h.Tick();
        var mirror = h.Session.MirrorProjections().Single(projection => projection.Identity.Handle == 42);
        Require(mirror.AllowsHandoff && mirror.PhysicalBounds.Left == -2050 && mirror.VisibleBounds.Left == -1920
            && mirror.SourceFraction.Position.X == 130d / 640 && mirror.SourceFraction.Size.Width == 510d / 640,
            "Projection lost the partial source crop or rejected an outer desktop edge.");
        Require(h.Session.TryHandoffMirror(mirror, Now), "The verified partial projection refused handoff.");
        h.Tick();
        Require(h.Session.IsMirrorOnDisplay(mirror) && h.Native[42].Bounds == mirror.PhysicalBounds.ToRectD(),
            "Handoff used the clipped thumbnail rectangle for the real window.");
    }

    private static void ClippedSeamOverlapHandoff()
    {
        using var h = new Harness(multiple: true, sameDpi: true);
        h.Begin();
        var secondary = h.Layout.Monitors.Single(monitor => !monitor.IsPrimary);
        Require(h.Session.SelectDisplay(secondary.Identity) && h.Session.Navigate(new PointD(200, 240), Now), "Could not overlap the views at the seam.");
        h.Tick();
        var mirror = h.Session.MirrorProjections().Single(projection => projection.Identity.Handle == 42);
        Require(mirror.AllowsHandoff && mirror.PhysicalBounds == new PixelRect(-100, -100, 540, 380)
            && mirror.VisibleBounds == new PixelRect(-100, -100, 0, 380), "The seam projection did not retain both physical rectangles.");
        h.RegionConfirmed = false;
        Require(h.Session.TryHandoffMirror(mirror, Now)
            && h.LastBatch.Single().Region == new WindowRegionUpdate(new PixelRect(0, 0, 100, 480), null),
            "The native handoff was missing the work-area crop.");
        h.Tick(10);
        Require(!h.Session.IsMirrorOnDisplay(mirror), "Input could hand off before both bounds and region were verified.");
        h.RegionConfirmed = true;
        h.Tick(20);
        Require(h.Session.IsMirrorOnDisplay(mirror) && h.Session.Navigate(new PointD(850, 240), Now.AddMilliseconds(30)),
            "The verified projection could not continue panning.");
        Require(h.LastBatch.Single().Region == new WindowRegionUpdate(null, new PixelRect(0, 0, 100, 480)),
            "Returning to a fully visible position did not request removal of the work-area crop.");
    }

    private static void NativeDragDrop()
    {
        using var h = new Harness(multiple: true);
        h.DpiByHandle[42] = new(96, true);
        h.Begin();
        var primary = h.Session.Workspace.Camera;
        var secondary = h.Layout.Monitors.Single(monitor => !monitor.IsPrimary);
        var secondCamera = h.Session.Workspace.CameraFor(secondary);
        var world = h.Session.Workspace.Windows.ToArray();
        var press = new PointD(125, 160);
        var release = new PointD(-1650, 10);
        h.Session.BeginNativeDrag(42, press, 10);
        Require(h.Session.NativeDragPreview(release) == new PixelRect(-1688, -20, -728, 700), "Preview lost the target scale or grabbed point.");
        h.Native[42] = h.Native[42] with { Bounds = Rect(-1675, -18, 960, 720) };
        h.DpiByHandle[42] = new(144, true);
        h.Session.FinishNativeDrag(42, release, 15, 0, h.Inspection.Inspect(), Now);
        Require(h.Session.HasPending && h.Session.Workspace.Windows.SequenceEqual(world), "Drag published before position verification.");
        h.Tick(160); h.Tick(180); h.Tick(260);
        Require(h.Session.CanUndoArrangement && h.Session.Workspace.Windows.Single(window => window.Id == world[0].Id).Bounds.Size == world[0].Bounds.Size
            && h.Session.Workspace.Camera == primary && h.Session.Workspace.CameraFor(secondary) == secondCamera, "Drag changed camera or logical window size.");
        Require(h.Session.UndoArrangement(Now.AddMilliseconds(270)), "Verified drag did not expose undo.");
        h.DpiByHandle[42] = new(96, true);
        h.Tick(280); h.Tick(360);
        Require(h.Session.Workspace.Windows.SequenceEqual(world), "Undo did not restore the original shared world window.");

        h.Session.BeginNativeDrag(42, press, 400);
        h.Session.FinishNativeDrag(42, press, 410, 0, h.Inspection.Inspect(), Now.AddMilliseconds(400), (release, 405));
        h.Tick(560);
        Require(h.Session.HasPending && h.LastBatch.Single().Target == new PixelRect(-1688, -20, -728, 700),
            "A late WinEvent pointer replaced the earlier mouse release or discarded the stationary drag outline.");
        h.DpiByHandle[42] = new(144, true);
        h.Tick(580); h.Tick(660);
        Require(h.Session.CanUndoArrangement, "A drop based on the recorded release was not published.");
    }

    private static void MixedDpiPan()
    {
        using var h = new Harness(multiple: true);
        h.DpiByHandle[42] = new(96, true);
        h.Begin();
        Require(h.Session.Pan(new(50, 0), Now) && !h.Session.AwaitingMixedDpiMove, "Within-screen movement entered the DPI handoff gate.");
        h.Tick();
        var id = h.Session.GetLayoutForeground(42)!.Value.Id;
        var world = h.Session.Workspace.Windows.ToArray();
        var camera = h.Session.Workspace.Camera;
        var plan = h.Session.PreviewDisplayMove(id, DisplayDirection.Left);
        h.Delayed = true;
        Require(plan is not null && h.Session.ApplyArrangement(plan, Now), "Could not issue the mixed display handoff.");
        var move = h.LastBatch.Single();
        Require(move.Kind == WindowMotionKind.Layout && h.Session.AwaitingMixedDpiMove && !h.Session.Pan(new(50, 0), Now),
            "Overlapping camera frames were accepted during cross-DPI movement.");
        h.Apply(h.LastBatch);
        h.DpiByHandle[42] = new(144, true);
        h.Tick(5);
        Require(h.Session.HasPending, "An exact but transient rectangle released the frame.");
        var scaled = new PixelRect(move.Target.Left, move.Target.Top, move.Target.Left + 1440, move.Target.Top + 1080);
        h.Native[42] = h.Native[42] with { Bounds = scaled.ToRectD() };
        h.Tick(20);
        h.Tick(95);
        Require(h.LastBatch.Single() == new WindowTranslation(move.RecoveryId, move.Target, WindowMotionKind.DpiCorrection, scaled, 144)
            && h.Session.HasPending, "The stable DPI adjustment did not carry the exact source and target DPI.");
        h.Apply(h.LastBatch);
        h.Tick(100); h.Tick(180);
        var result = h.Session.Workspace.Windows.Single(window => window.Id == id);
        Require(!h.Session.HasPending && result.Bounds.Size == world.Single(window => window.Id == id).Bounds.Size
            && h.Native[42].Bounds == move.Target.ToRectD() && h.Session.Workspace.Camera == camera,
            "DPI feedback changed logical window size or either camera.");
    }

    private static void MixedDpiArrangement()
    {
        using var h = new Harness(multiple: true);
        h.DpiByHandle[42] = new(96, true);
        h.Begin();
        var managed = h.Session.GetLayoutForeground(42)!.Value.Id;
        var before = h.Session.Workspace.Windows.ToArray();
        var plan = h.Session.PreviewDisplayMove(managed, DisplayDirection.Left);
        Require(plan is not null && h.Session.ApplyArrangement(plan, Now), "The trial adjacent move could not be submitted.");
        h.DpiByHandle[42] = new(144, true);
        h.Tick(5);
        Require(h.Session.Workspace.Windows.SequenceEqual(before) && !h.Session.CanUndoArrangement, "A transient crossing published a world layout.");
        h.Tick(80);
        Require(h.Session.CanUndoArrangement && !h.Session.Workspace.Windows.SequenceEqual(before), "Stable trial layout did not publish.");
        Require(h.Session.UndoArrangement(Now.AddMilliseconds(100)), "Undo on trial display was rejected.");
        h.DpiByHandle[42] = new(96, true);
        h.Tick(105); h.Tick(180);
        Require(!h.Session.HasPending && h.Session.Workspace.Windows.SequenceEqual(before), "Verified cross-DPI undo lost world position or size.");
    }

    private static void MixedDpiWrongPosition()
    {
        using var h = new Harness(multiple: true);
        h.DpiByHandle[42] = new(96, true);
        h.Begin();
        var original = h.Native[42].Bounds;
        var plan = h.Session.PreviewDisplayMove(h.Session.GetLayoutForeground(42)!.Value.Id, DisplayDirection.Left);
        Require(plan is not null && h.Session.ApplyArrangement(plan, Now), "The failure fixture could not start moving.");
        h.DpiByHandle[42] = new(144, true);
        h.Native[42] = h.Native[42] with { Bounds = Rect(-866, 140, 960, 720) };
        h.Tick(40);
        Require(h.Session.Status == CanvasSessionStatus.Paused && h.Restorations == 2 && h.Native[42].Bounds == original
            && h.Saved!.Entries.Count == 0, "An unexplained cross-DPI rectangle bypassed full recovery.");
    }

    private static void FixedDpiCrossing(bool expectedScale)
    {
        using var h = new Harness(multiple: true);
        h.DpiByHandle[42] = new(144, false);
        h.Begin();
        var world = h.Session.Workspace.Windows.ToArray();
        var original = h.Native[42].Bounds;
        h.Delayed = true;
        var id = h.Session.GetLayoutForeground(42)!.Value.Id;
        var plan = h.Session.PreviewDisplayMove(id, DisplayDirection.Left);
        Require(plan is not null && h.Session.ApplyArrangement(plan, Now), "Could not place the target on the other-DPI screen.");
        var move = h.LastBatch.Single();
        Require(move.Target.Left < 0 && move.Target.Width == 960, "Fixture lost destination scaling.");
        h.Apply(h.LastBatch);
        var scaled = new PixelRect(move.Target.Left, move.Target.Top, move.Target.Left + (expectedScale ? 1440 : 930), move.Target.Top + 1080);
        h.Native[42] = h.Native[42] with { Bounds = scaled.ToRectD() };
        h.Tick(15); h.Tick(80);
        if (!expectedScale)
        {
            Require(!h.Session.IsRunning && h.Restorations == 2 && h.Native[42].Bounds == original
                && h.LastBatch.All(item => item.Kind == WindowMotionKind.Layout), "An unrelated resize triggered a corrective write.");
            return;
        }
        Require(h.LastBatch.Single() == new WindowTranslation(move.RecoveryId, move.Target, WindowMotionKind.DpiCorrection, scaled, 144),
            "The physical anchor crossing did not emit a guarded size-only correction.");
        h.Apply(h.LastBatch);
        h.Tick(95); h.Tick(170);
        Require(h.Session.IsRunning && !h.Session.HasPending && h.Session.Workspace.Windows.Single(window => window.Id == id).Bounds.Size == world.Single(window => window.Id == id).Bounds.Size
            && h.Native[42].Bounds == move.Target.ToRectD(), "A fixed-DPI border movement changed world geometry.");
    }
}
