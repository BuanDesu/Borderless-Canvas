using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Core.Canvas;

internal static partial class ManagementChecks
{
    private static IEnumerable<(string Name, Action Run)> ArrangementCases()
    {
        yield return ("Arrangement preview is read-only and submission moves only chosen native identities", ArrangementSelection);
        yield return ("Arrangement undo restores world positions after navigation without changing camera history or labels", ArrangementUndo);
        yield return ("Stale or foreign arrangement previews cannot move windows", ArrangementStale);
        yield return ("Pending, suspended and paused sessions cannot submit arrangements or undo", ArrangementDeferred);
        yield return ("Partially rejected arrangements restore originals without publishing the proposed layout", ArrangementRejected);
        yield return ("Arrangement timeout restores all windows and clears undo", ArrangementTimeout);
        yield return ("External edits invalidate selected-window undo while title and unrelated moves preserve it", ArrangementExternal);
        yield return ("No-op arrangement does not consume the preceding undo", ArrangementNoop);
        yield return ("Closing during arrangement submission restores originals before disposing ownership", ArrangementDispose);
        yield return ("Pause/resume invalidates old previews even when the logical geometry is identical", ArrangementEpoch);
        yield return ("Multiscreen arrangement uses the primary work-area offset and preserves the other target", ArrangementMultipleScreens);
        yield return ("Resizing templates preserve exact negative pixels, wait for observation and undo at the current camera", ResizeLayouts);
        yield return ("Resize preview closure, partial rejection, clamp, destruction and timeout preserve recovery safety", ResizeLayoutFailure);
        yield return ("Saved groups match new window IDs, leave holes and apply with undo on a changed monitor", SavedGroupAcrossSessions);
    }
    private static RectD ArrangementRegion => new(new(300, 150), new(1000, 600));
    private static CanvasArrangementPlan Plan(Harness h, bool both = false) => h.Session.PreviewArrangement(
        h.Session.Workspace.Windows.Take(both ? 2 : 1).Select(w => w.Id).ToArray(), ArrangementRegion) ?? throw new InvalidOperationException(h.Session.Message);
    private static void ArrangementSelection()
    {
        using var h = new Harness(); h.Begin();
        var before = h.Session.Workspace.Windows.ToArray(); var batches = h.Batches; var journal = h.Saved;
        var plan = Plan(h);
        Require(h.Batches == batches && h.Session.Workspace.Windows.SequenceEqual(before) && ReferenceEquals(journal, h.Saved), "Preview changed authoritative state.");
        Require(h.Session.ApplyArrangement(plan, Now), h.Session.Message); h.Tick();
        Require(h.LastBatch.Count == 1 && h.Native[43].Bounds == Rect(900, 140) && h.Activations == 0
            && h.Session.Workspace.Windows[1] == before[1] && h.Session.Workspace.Windows[0].Bounds.Size == before[0].Bounds.Size
            && ReferenceEquals(journal, h.Saved) && h.Session.CanUndoArrangement, "Arrangement affected unselected/native size/recovery registration.");
        h.Session.Pause(); Require(h.Native[42].Bounds == Rect(100, 140) && h.Native[43].Bounds == Rect(900, 140), "Pause lost original placement.");
    }
    private static void ArrangementUndo()
    {
        using var h = new Harness(); h.Begin(); var before = h.Session.Workspace.Windows.ToArray();
        Require(h.Session.ApplyArrangement(Plan(h, true), Now), h.Session.Message); h.Tick();
        h.Session.Pan(new(150, -70), Now); h.Tick(); var camera = h.Session.Workspace.Camera; var history = h.Session.Workspace.PreviousView;
        var label = h.Session.Workspace.AddBookmark("Synthetic");
        Require(h.Session.UndoArrangement(Now), h.Session.Message); h.Tick();
        Require(h.Session.Workspace.Windows.SequenceEqual(before) && h.Session.Workspace.Camera == camera
            && h.Session.Workspace.PreviousView == history && h.Session.Workspace.Bookmarks.Single() == label
            && h.Native[42].Bounds == Rect(-50, 210) && !h.Session.CanUndoArrangement, "Undo changed camera, history, bookmarks or native size.");
    }
    private static void ArrangementStale()
    {
        using var h = new Harness(); h.Begin(); var plan = Plan(h); var batches = h.Batches;
        h.Native[43] = h.Native[43] with { Bounds = Rect(950, 180) }; h.Tick(); h.Tick(160);
        Require(!h.Session.ApplyArrangement(plan, Now) && h.Batches == batches, "Changed obstacle accepted stale preview.");
        using var other = new Harness(); other.Begin();
        Require(!other.Session.ApplyArrangement(plan, Now), "Foreign plan accepted.");
        plan = Plan(h); h.Native[44] = Window(44, Rect(1700, 700, 300, 200));
        var added = h.Selected().Single(e => e.Observation.Handle == 44);
        Require(h.Session.AddWindows([added], Now), h.Session.Message); h.Tick(); batches = h.Batches;
        Require(!h.Session.ApplyArrangement(plan, Now) && h.Batches == batches, "New obstacle accepted stale preview.");
    }
    private static void ArrangementDeferred()
    {
        using var h = new Harness(); h.Begin(); var plan = Plan(h); h.Session.SuspendNavigation(true); var batches = h.Batches;
        Require(!h.Session.ApplyArrangement(plan, Now) && h.Batches == batches, "Suspended arrangement moved.");
        h.Session.SuspendNavigation(false); h.Delayed = true;
        Require(h.Session.ApplyArrangement(plan, Now) && !h.Session.CanUndoArrangement && !h.Session.UndoArrangement(Now)
            && h.Session.PreviewArrangement(plan.Targets.Select(w => w.Id).ToArray(), ArrangementRegion) is null, "Pending movement allowed another command.");
        h.Apply(h.Pending.Single()); h.Tick(); h.Session.Pause(); batches = h.Batches;
        Require(!h.Session.ApplyArrangement(plan, Now) && !h.Session.UndoArrangement(Now) && h.Batches == batches, "Paused command moved.");
    }
    private static void ArrangementRejected()
    {
        using var h = new Harness(); h.Begin(); var before = h.Session.Workspace.Windows.ToArray(); h.RejectPartial = true;
        Require(!h.Session.ApplyArrangement(Plan(h, true), Now) && !h.Session.IsRunning && !h.Session.CanUndoArrangement
            && h.Session.Workspace.Windows.SequenceEqual(before) && h.Native[42].Bounds == Rect(100, 140)
            && h.Native[43].Bounds == Rect(900, 140) && h.Saved!.Entries.Count == 0, "Partial rejection leaked layout/recovery.");
    }
    private static void ArrangementTimeout()
    {
        using var h = new Harness(); h.Begin(); h.Delayed = true;
        Require(h.Session.ApplyArrangement(Plan(h, true), Now), h.Session.Message); h.Tick(1700);
        Require(!h.Session.IsRunning && !h.Session.CanUndoArrangement && h.Native[42].Bounds == Rect(100, 140)
            && h.Native[43].Bounds == Rect(900, 140) && h.Saved!.Entries.Count == 0, $"Timeout left a partial native group: {h.Session.Status}, pending={h.Session.HasPending}, remaining={h.Saved!.Entries.Count}, {h.Session.Message}");
    }
    private static void ArrangementExternal()
    {
        using var h = new Harness(); h.Begin(); Require(h.Session.ApplyArrangement(Plan(h), Now), h.Session.Message); h.Tick();
        h.Native[42] = h.Native[42] with { Title = "Changed synthetic title" }; h.Tick();
        h.Native[43] = h.Native[43] with { Bounds = Rect(1000, 140) }; h.Tick(); h.Tick(160);
        Require(h.Session.CanUndoArrangement, "Unrelated update invalidated undo.");
        h.Native[42] = h.Native[42] with { Bounds = Rect(200, 200) }; h.Tick(200); h.Tick(360); var batches = h.Batches;
        Require(!h.Session.CanUndoArrangement && !h.Session.UndoArrangement(Now.AddMilliseconds(360))
            && h.Batches == batches, "Undo overwrote a manual edit.");
    }
    private static void ArrangementNoop()
    {
        using var h = new Harness(); h.Begin(); Require(h.Session.ApplyArrangement(Plan(h), Now), h.Session.Message); h.Tick();
        var noop = Plan(h); var batches = h.Batches;
        Require(noop.ChangedCount == 0 && !h.Session.ApplyArrangement(noop, Now) && h.Batches == batches && h.Session.CanUndoArrangement, "No-op consumed undo.");
    }
    private static void ArrangementDispose()
    {
        using var h = new Harness(); h.Begin(); var before = h.Session.Workspace.Windows.ToArray();
        h.DuringBatch = () => h.Session.Dispose();
        Require(!h.Session.ApplyArrangement(Plan(h, true), Now) && !h.Session.IsRunning
            && h.Session.Workspace.Windows.SequenceEqual(before) && h.Native[42].Bounds == Rect(100, 140)
            && h.Native[43].Bounds == Rect(900, 140) && h.Saved!.Entries.Count == 0, "Reentrant disposal leaked pending ownership/layout.");
    }
    private static void ArrangementEpoch()
    {
        using var h = new Harness(); h.Begin(); var plan = Plan(h); h.Session.Pause(); h.Begin(); var batches = h.Batches;
        Require(!h.Session.ApplyArrangement(plan, Now) && h.Batches == batches, "Prior recovery epoch accepted an old preview.");
        plan = Plan(h); h.Native[42] = h.Native[42] with { Title = "Renamed before submit" }; h.Tick();
        Require(h.Session.ApplyArrangement(plan, Now), h.Session.Message); h.Tick();
        Require(h.Session.Workspace.Windows.First().Title == "Renamed before submit", "Frozen preview overwrote the current title.");
    }
    private static void ArrangementMultipleScreens()
    {
        using var h = new Harness(multiple: true, sameDpi: true); h.Begin();
        Require(h.Session.Pan(new(80, -20), Now), h.Session.Message); h.Tick();
        var before = h.Session.Workspace.Windows.ToArray(); var other = h.Native[43].Bounds;
        var primary = h.Layout.Primary.WorkArea;
        var area = h.Session.Workspace.MapperFor(h.Layout.Primary).PhysicalToWorld(primary);
        var plan = h.Session.PreviewArrangement([before[0].Id], area);
        Require(plan is not null && h.Session.ApplyArrangement(plan, Now), h.Session.Message); h.Tick();
        Require(h.Native[42].Bounds == Rect(16, 56) && h.Native[43].Bounds == other, $"Primary work-area offset or other window changed: {h.Native[42].Bounds}; {h.Native[43].Bounds}; target={plan!.Targets[0].Bounds}.");
        Require(h.Session.UndoArrangement(Now), h.Session.Message); h.Tick();
        Require(h.Session.Workspace.Windows.SequenceEqual(before) && h.Native[42].Bounds == Rect(20, 160), "Multiscreen undo drifted.");
    }

    private static void ResizeLayouts()
    {
        var samples = new (WindowLayoutTemplate Template, int Count)[]
        {
            (WindowLayoutTemplate.EqualColumns, 2), (WindowLayoutTemplate.MainAndStack, 3), (WindowLayoutTemplate.Quadrants, 4)
        };
        foreach (var (template, count) in samples)
        {
            using var h = new Harness(multiple: true, sameDpi: true);
            if (count > 2) h.Native[44] = Window(44, Rect(-500, -90, 240, 180));
            if (count > 3) h.Native[45] = Window(45, Rect(-800, 10, 220, 180));
            h.Begin();
            var before = h.Session.Workspace.Windows.ToArray();
            var monitor = h.Layout.Monitors.Single(m => !m.IsPrimary);
            if (count > 2) Require(h.Session.GetLayoutForeground(44)?.Monitor == monitor, "Foreground did not select the negative-coordinate monitor.");
            var assignments = before.Reverse().Select(w => (Guid?)w.Id).ToArray();
            var plan = h.Session.PreviewLayout(monitor, template, assignments)!;
            var batches = h.Batches;
            Require(plan is not null && h.Batches == batches && h.Session.Workspace.Windows.SequenceEqual(before), "Preview mutated its sources.");
            Require(h.Session.ApplyArrangement(plan!, Now) && h.Session.HasPending && !h.Session.CanUndoArrangement
                && h.Session.Workspace.Windows.SequenceEqual(before) && !h.Session.Pan(new(9, 5), Now), "Unverified layout leaked or the camera moved.");
            var nativeSlots = WindowLayout.Slots(template, monitor.WorkArea);
            Require(h.LastBatch.Select(m => m.Target).SequenceEqual(nativeSlots) && h.LastBatch.All(m => m.Kind == WindowMotionKind.Layout && m.ExpectedSource is not null),
                 $"Layout {template} targets {string.Join(", ", h.LastBatch.Select(m => m.Target))}; expected {string.Join(", ", nativeSlots)}.");
            h.Tick();
            Require(h.Session.CanUndoArrangement && plan!.Targets.All(t => h.Session.Workspace.Windows.Contains(t)), "Verified layout was not published.");
            Require(h.Session.SelectDisplay(monitor.Identity), "Could not select the monitor owning the layout.");
            var resized = h.Native.ToDictionary(pair => pair.Key, pair => pair.Value.Bounds!.Value.Size);
            var panBatches = h.Batches;
            Require(h.Session.Pan(new(80, -20), Now), h.Session.Message); h.Tick();
            Require(h.Batches > panBatches && h.LastBatch.All(m => m.Kind == WindowMotionKind.Translation)
                && h.Native.All(pair => pair.Value.Bounds!.Value.Size == resized[pair.Key]),
                "The camera pan resized a window or never submitted a new batch.");
            var camera = h.Session.Workspace.Camera;
            Require(h.Session.UndoArrangement(Now), h.Session.Message); h.Tick();
            Require(h.Session.Workspace.Windows.SequenceEqual(before) && h.Session.Workspace.Camera == camera && !h.Session.CanUndoArrangement,
                "Undo did not restore world positions and dimensions at the current camera.");
            h.Session.Pause();
            Require(h.Native[42].Bounds == Rect(100, 140) && h.Native[43].Bounds == Rect(900, 140), "Pause changed originals after size editing.");
        }
        var odd = new PixelRect(-999, -33, 0, 568);
        var quadrants = WindowLayout.Slots(WindowLayoutTemplate.Quadrants, odd);
        Require(quadrants.All(odd.Contains) && quadrants[0].Right == quadrants[1].Left && quadrants[0].Bottom == quadrants[2].Top
            && quadrants.Sum(r => (long)r.Width * r.Height) == (long)odd.Width * odd.Height, "Odd negative work-area division left a gap.");
    }

    private static void ResizeLayoutFailure()
    {
        for (var failure = 0; failure < 5; failure++)
        {
            using var h = new Harness(); h.Begin();
            var before = h.Session.Workspace.Windows.ToArray();
            var plan = h.Session.PreviewLayout(h.Layout.Primary, WindowLayoutTemplate.EqualColumns, before.Select(w => (Guid?)w.Id).ToArray())!;
            var batches = h.Batches;
            if (failure == 0)
            {
                h.Native.Remove(43); h.Tick();
                Require(!h.Session.ApplyArrangement(plan, Now) && h.Session.IsRunning && h.Batches == batches
                    && h.Native[42].Bounds == Rect(100, 140), "A closed preview target caused a stale submission.");
                continue;
            }
            h.Delayed = failure >= 2;
            h.RejectPartial = failure == 1;
            Require(h.Session.ApplyArrangement(plan, Now) == (failure != 1), "Unexpected layout submission result.");
            if (failure == 2) h.Native[42] = h.Native[42] with { Bounds = Rect(0, 40, 1000, 1040) }; // Native minimum-size override.
            if (failure == 3) h.Native.Remove(43);
            if (failure == 4) h.Apply(h.LastBatch.Take(1).ToArray());
            h.Tick(1600);
            Require(!h.Session.IsRunning && !h.Session.CanUndoArrangement && h.Session.Workspace.Windows.SequenceEqual(before)
                && h.Native[42].Bounds == Rect(100, 140) && (!h.Native.ContainsKey(43) || h.Native[43].Bounds == Rect(900, 140))
                && h.Saved!.Entries.Count == 0, "Resize failure leaked native or logical geometry.");
        }
    }

    private static void SavedGroupAcrossSessions()
    {
        var editor = new string('A', 64);
        var terminal = new string('B', 64);
        var browser = new string('C', 64);
        var group = new WindowGroup(Guid.NewGuid(), "Synthetic workspace", WindowLayoutTemplate.Quadrants, [editor, terminal, browser, null]);
        using var previous = new Harness();
        previous.Begin();
        var oldIds = previous.Session.ManagedIds;
        using var clean = new Harness(multiple: true, sameDpi: true);
        clean.Native[44] = Window(44, Rect(150, 370));
        clean.Begin();
        var fresh = clean.Session.ManagedIds;
        Require(!fresh.Intersect(oldIds).Any(), "Fixture did not create new session IDs.");
        var before = clean.Session.Workspace.Windows.ToArray();
        var initialBatches = clean.Batches;
        var initialCamera = clean.Session.Workspace.Camera.Position;
        var targets = group.Match(new Dictionary<Guid, string> { [fresh[0]] = editor, [fresh[1]] = browser, [fresh[2]] = browser });
        Require(targets[0].Default == fresh[0] && targets[1] is { SavedApplication: true, Candidates.Count: 0, Default: null }
            && targets[2] is { Candidates.Count: 2, Default: null } && targets[3] is { SavedApplication: false }, "Matching lost ambiguity or a missing slot.");
        var repeated = new WindowGroup(Guid.NewGuid(), "Two editors", WindowLayoutTemplate.EqualColumns, [editor, editor]);
        Require(repeated.Match(new Dictionary<Guid, string> { [fresh[0]] = editor }).All(slot => slot.Candidates.Count == 1 && slot.Default is null),
            "One repeated application window was assigned to multiple slots.");
        var monitor = clean.Layout.Monitors.Single(item => !item.IsPrimary);
        var chosen = clean.Session.PreviewLayout(monitor, group.Template, [targets[0].Default, null, fresh[2], null])!;
        Require(clean.Session.Workspace.Windows.SequenceEqual(before) && clean.Batches == initialBatches, "Reading the group moved a window.");
        Require(clean.Session.ApplyArrangement(chosen, Now) && clean.LastBatch.Count == 2, clean.Session.Message); clean.Tick();
        Require(clean.Session.UndoArrangement(Now), clean.Session.Message); clean.Tick();
        Require(clean.Session.Workspace.Windows.SequenceEqual(before) && clean.Session.Workspace.Camera.Position == initialCamera,
            "Undo of a saved group changed the camera or omitted a window original.");
    }
}
