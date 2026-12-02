using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Geometry;

internal static partial class ManagementChecks
{
    private static IEnumerable<(string Name, Action Run)> SpecialWindowsCases()
    {
        yield return ("A minimized window remains an overview target and focuses only after restore observation", RestoreOverviewTarget);
        yield return ("Denied, timed-out and closed restore requests leave the current camera and surviving windows usable", RestoreOverviewFailure);
        yield return ("Maximized and fullscreen windows retain world geometry and rejoin only in ordinary state", TemporarySpecialStates);
        yield return ("Saved page positions migrate to independent canvases when screen proportions differ", RestorePagePositions);
        yield return ("A page-owned fullscreen window hides and returns before focus, with durable visibility restoration", FullscreenPageRoundTrip);
        yield return ("Exclusive fullscreen and user-minimized targets retain native show state during page navigation", ExclusiveFullscreenPage);
        yield return ("Adjacent display transfer preserves native size, validates the source and undoes at the current camera", AdjacentDisplayTransfer);
    }

    private static void RestoreOverviewTarget()
    {
        using var h = new Harness(); h.Begin();
        var before = h.Session.Workspace.Windows.ToArray();
        h.Native[42] = h.Native[42] with { IsMinimized = true };
        h.Tick();
        var entry = h.Inspection.Inspect().Entries.Single(item => item.Observation.Handle == 42);
        Require(h.Session.IsOverviewTarget(entry) && h.Session.Focus(entry.Id!.Value, Now), h.Session.Message);
        Require(h.Session.PendingHandles.SequenceEqual(new nint[] { 42 }) && h.Activations == 0 && !h.Session.Pan(new(20, 0), Now),
            "Request changed the camera or activated before native observation.");
        h.Tick(250); h.Tick(500);
        Require(h.Session.IsRunning && !h.Session.HasPending && h.Activations == 1
            && h.Session.Workspace.Windows.SequenceEqual(before) && h.Session.Workspace.Camera.Position != PointD.Zero,
            "Verified restore did not focus the window while preserving world geometry.");
    }

    private static void RestoreOverviewFailure()
    {
        for (var mode = 0; mode < 3; mode++)
        {
            using var h = new Harness(); h.Begin();
            var id = h.Session.ManagedIds[0]; var camera = h.Session.Workspace.Camera;
            h.Native[42] = h.Native[42] with { IsMinimized = true }; h.Tick();
            h.DelayWindowRestore = true; h.DenyWindowRestore = mode == 0;
            Require(h.Session.Focus(id, Now) == (mode != 0), "Unexpected restore receipt.");
            if (mode == 2) h.Native.Remove(42);
            h.Tick(mode == 1 ? 1600 : 500);
            Require(h.Session.IsRunning && !h.Session.HasPending && h.Activations == 0 && camera == h.Session.Workspace.Camera
                && h.Session.Pan(new(30, -25), Now.AddSeconds(2)), "One failed restore interrupted the rest of the canvas.");
        }
    }

    private static void TemporarySpecialStates()
    {
        using var h = new Harness(); h.Begin();
        var original = h.Native[42];
        var before = h.Session.Workspace.Windows.ToArray();
        var id = before[0].Id;
        var full = h.Layout.Primary.Bounds.ToRectD();
        h.Native[42] = original with { IsMaximized = true, Bounds = full };
        h.Tick();
        Require(h.Session.IsRunning && !h.Session.IsOverviewTarget(h.Inspection.Inspect().Entries.First())
            && !h.Session.Focus(id, Now), "Maximized window was treated as an ordinary focus target.");
        Require(h.Session.Pan(new(40, 50), Now), h.Session.Message); h.Tick();
        Require(h.LastBatch.Count == 1 && h.Native[42].Bounds == full, "Canvas moved the maximized target.");
        h.Native[42] = original with { Bounds = full, IsTopMost = true }; h.Tick();
        Require(h.Session.Pan(new(30, -20), Now), h.Session.Message); h.Tick();
        Require(h.LastBatch.Count == 1 && h.Native[42].Bounds == full, "Canvas moved the fullscreen target.");
        h.Native[42] = original; h.Tick(150); h.Tick(220);
        Require(h.Session.IsRunning && h.Session.Workspace.Windows.SequenceEqual(before) && h.Native[42].Bounds == Rect(30, 110)
            && h.Session.IsOverviewTarget(h.Inspection.Inspect().Entries.First()), "Returning to ordinary state lost world placement.");
    }

    private static void AdjacentDisplayTransfer()
    {
        using var h = new Harness(multiple: true, sameDpi: true); h.Begin();
        var source = h.Session.Workspace.Windows.ToArray();
        var target = h.Layout.Monitors.Single(monitor => !monitor.IsPrimary);
        Require(h.Layout.FindAdjacent(h.Layout.Primary, DisplayDirection.Left) == target
            && h.Layout.FindAdjacent(h.Layout.Primary, DisplayDirection.Up) is null, "Adjacency ignored the primary-axis boundary.");
        var plan = h.Session.PreviewDisplayMove(source[0].Id, DisplayDirection.Left);
        Require(plan is not null && h.Session.ApplyArrangement(plan, Now) && h.Session.Workspace.Windows.SequenceEqual(source), h.Session.Message);
        var move = h.LastBatch.Single();
        Require(move.Kind == WindowMotionKind.Translation && move.ExpectedSource == new PixelRect(100, 140, 740, 620)
            && move.Target == new PixelRect(-1820, -100, -1180, 380), "Cross-screen movement resized or used the wrong work-area origin.");
        h.Tick();
        Require(h.Session.CanUndoArrangement && h.Session.Pan(new(20, -10), Now), h.Session.Message); h.Tick();
        var camera = h.Session.Workspace.Camera;
        Require(h.Session.UndoArrangement(Now), h.Session.Message); h.Tick();
        Require(h.Session.Workspace.Camera == camera && h.Session.Workspace.Windows.SequenceEqual(source), "Cross-screen undo changed the camera.");
    }
}
