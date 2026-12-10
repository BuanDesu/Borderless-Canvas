using System.Diagnostics;
using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Windows.Recovery;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Windows.Bookmarks;

namespace BorderlessFlatWindow.Windows.Checks;

internal static partial class ManagedCanvasChecks
{
    internal static void Run(Action<string, Action> check)
    {
        check("Real managed batch preserves world layout, native size, foreground and shell positions", PanAndShell);
        check("Real parked windows focus by moving the whole camera and recover on pause/resume", FocusAndResume);
        check("A real native window refusing a deferred position recovers independently", RefusedMove);
        check("A real owned dialog pauses management and restores its parked owner", Popup);
        check("Cross-process stalled UI does not block batch submission and late requests cannot defeat recovery", HungChild);
        check("Persisted label jumps use native camera movement while rename and deletion leave windows unchanged", BookmarkNavigation);
        check("A real late window joins an active camera without moving existing windows and restores on pause", LateWindow);
        check("A late native window refusing its planned position recovers without moving managed windows", LateRefused);
        check("Native region arrangement and undo preserve other windows, camera history, foreground and recovery", Arrangement);
        check("Native refused arrangement restores the entire group and clears undo", ArrangementRefused);
        check("Native layouts resize and undo at the current camera; pause restores pre-ownership sizes", ResizeLayout);
        check("A native size constraint prevents publication and restores the whole layout batch", ResizeLayoutClamped);
        check("Native detachment releases only that journal entry, keeps a fixed screen position and rejoins without a jump", Detachment);
        check("Native wheel-cycle frames move the camera continuously without early activation and cancel on pause", CycleFrames);
        check("Native hide/destroy and last-window closure keep the camera running and admit a subsequent window", CloseWithoutPause);
        check("Closing the final native target before the next catalog refresh cannot turn a pending pan into a canvas pause", CloseBeforeRefresh);
        check("Incremental native minimize/restore/close events preserve an active canvas and automatic subsequent admission", MinimizedEvents);
        check("Selecting a minimized native target restores it and retains its world geometry", RestoreMinimizedForOverview);
        check("A maximized native target keeps its canvas bounds and rejoins after returning to ordinary state", MaximizeAndReturn);
    }
    private static void CloseBeforeRefresh()
    {
        using var h = new Harness(); h.B.Close();
        Require(h.Session.Pan(new(24, 16), DateTimeOffset.UtcNow), "A stale member close paused survivors: " + h.Session.Message); h.Settle();
        Require(h.Session.IsRunning && h.Session.ManagedIds.Count == 1 && h.A.Location == h.OriginalA.Location - new Size(24, 16), "A survivor did not finish its pending pan.");
        var camera = h.Session.Workspace.Camera.Position; h.A.Close();
        Require(h.Session.Pan(new(48, 32), DateTimeOffset.UtcNow), "A stale native close failed the next frame: " + h.Session.Message); h.Settle();
        Require(h.Session.IsRunning && h.Session.ManagedIds.Count == 0 && h.Session.Workspace.Camera.Position == camera + new PointD(48, 32), "Final stale close lost the empty camera.");
    }
    private static void MinimizedEvents()
    {
        using var h = new Harness(); var foreground = WindowEventListener.ForegroundWindow;
        var buffer = new WindowEventBuffer(); var handles = new HashSet<nint> { h.A.Handle, h.B.Handle };
        using var listener = new WindowEventListener((uint)Environment.ProcessId, includeOwnProcess: true);
        listener.EventReceived += change => { if (handles.Contains(change.Handle)) buffer.Add(change); };
        var tracker = new BorderlessFlatWindow.Application.Management.RuntimeAdmissionTracker(); tracker.Reset(h.Catalog.Current, includeExisting: true);
        void Drain()
        {
            if (buffer.Count != 0) h.Session.Observe(buffer.Drain(h.Catalog), foreground, DateTimeOffset.UtcNow);
            foreach (var handle in h.Session.PendingHandles) h.Catalog.RefreshWindow(handle);
            if (h.Session.HasPending) h.Session.Observe(h.Catalog.Current, foreground, DateTimeOffset.UtcNow);
            Require(h.Session.IsRunning, h.Session.Message);
        }
        h.B.Close(); PumpUntil(() => { Drain(); return h.Session.ManagedIds.Count == 1; });
        var world = h.Session.Workspace.Windows.Single(); var camera = h.Session.Workspace.Camera;
        ShowFixture(h.A.Handle, 7); // SW_SHOWMINNOACTIVE; only our transparent fixture.
        Require(h.Session.Pan(new(130, 80), DateTimeOffset.UtcNow), "A stale minimize failed the next frame: " + h.Session.Message);
        PumpUntil(() => { Drain(); return h.Catalog.Current.Entries.Any(entry => entry.Observation.Handle == h.A.Handle && entry.Observation.IsMinimized); });
        var minimized = h.Catalog.Current.Entries.Single(entry => entry.Observation.Handle == h.A.Handle).Observation.Bounds;
        Require(h.Session.Pan(new(50, 0), DateTimeOffset.UtcNow), h.Session.Message); h.Catalog.RefreshWindow(h.A.Handle); Drain();
        Require(h.Catalog.Current.Entries.Single(entry => entry.Observation.Handle == h.A.Handle).Observation.Bounds == minimized
            && h.Session.Workspace.Windows.Single() == world, "Minimize changed the world or moved the iconic window.");
        ShowFixture(h.A.Handle, 4); // Restore without activation.
        PumpUntil(() => { Drain(); return h.Catalog.Current.Entries.Any(entry => entry.Observation.Handle == h.A.Handle && !entry.Observation.IsMinimized) && !h.Session.HasPending; });
        Require(h.Session.Workspace.Windows.Single() == world, "Native restore rewrote its world location.");
        ShowFixture(h.A.Handle, 7); h.A.Close();
        PumpUntil(() => { Drain(); return h.Session.ManagedIds.Count == 0; });
        using var next = new Fixture("BFW automatic successor", 260); next.Show(); FixtureDesktop.PlaceOwnWindow(next.Handle); handles.Add(next.Handle);
        // WinEvent create may arrive before the handle is added to our fixture filter.
        buffer.Add(new(next.Handle, WindowChangeKind.Created)); Drain();
        var layout = new DesktopDisplayCatalog().ReadDisplays(); var now = DateTimeOffset.UtcNow;
        tracker.Observe(h.Catalog.Current, h.Session.ManagedIds.ToHashSet(), layout, now);
        tracker.Observe(h.Catalog.Current, h.Session.ManagedIds.ToHashSet(), layout, now.AddMilliseconds(250));
        var ready = tracker.Ready(now.AddMilliseconds(250)).Where(entry => entry.Observation.Handle == next.Handle).ToArray();
        Require(ready.Length == 1 && h.Session.AddWindows(ready, now), "An event-driven successor did not enter the canvas."); h.Settle();
        Require(h.Session.IsRunning && h.Session.Workspace.Camera.Position == camera.Position + new PointD(180, 80) && WindowEventListener.ForegroundWindow == foreground,
            "Automatic successor changed the camera, foreground or running state.");
    }
    [DllImport("user32.dll", EntryPoint = "ShowWindow")] private static extern bool ShowFixture(nint window, int command);
    private static void RestoreMinimizedForOverview()
    {
        using var h = new Harness();
        var before = h.Session.Workspace.Windows.ToArray();
        ShowFixture(h.A.Handle, 7);
        h.Tick();
        var entry = h.Catalog.Current.Entries.Single(item => item.Observation.Handle == h.A.Handle);
        Require(entry.Observation.IsMinimized && h.Session.IsOverviewTarget(entry), "Minimized native fixture disappeared from overview.");
        Require(h.Session.Focus(entry.Id!.Value, DateTimeOffset.UtcNow, activate: false), h.Session.Message);
        h.Settle();
        Require(h.Session.IsRunning && !h.Catalog.Current.Entries.Single(item => item.Observation.Handle == h.A.Handle).Observation.IsMinimized
            && h.Session.Workspace.Windows.SequenceEqual(before), "Native restore failed or rewrote world geometry.");
    }

    private static void MaximizeAndReturn()
    {
        using var h = new Harness();
        var before = h.Session.Workspace.Windows.ToArray();
        SetWindowLongPtr(h.A.Handle, -20, GetWindowLongPtr(h.A.Handle, -20) | 0x08000000);
        h.A.WindowState = FormWindowState.Maximized;
        h.Tick();
        var entry = h.Catalog.Current.Entries.Single(item => item.Observation.Handle == h.A.Handle);
        Require(entry.Observation.IsMaximized && !h.Session.IsOverviewTarget(entry) && h.Session.IsRunning, "Maximized fixture interrupted the canvas.");
        var maximized = h.A.Bounds;
        Require(h.Session.Pan(new(36, 12), DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(h.A.Bounds == maximized && h.Session.Workspace.Windows.SequenceEqual(before), "Canvas moved or rewrote the maximized window.");
        h.A.WindowState = FormWindowState.Normal;
        var returnedForeground = WindowEventListener.ForegroundWindow;
        h.Tick(); h.Settle();
        entry = h.Catalog.Current.Entries.Single(item => item.Observation.Handle == h.A.Handle);
        var target = h.Session.IsOverviewTarget(entry);
        var sameWorld = h.Session.Workspace.Windows.SequenceEqual(before);
        Require(!entry.Observation.IsMaximized && target && sameWorld && WindowEventListener.ForegroundWindow == returnedForeground,
            $"Return from maximized state failed: maximized={entry.Observation.IsMaximized}, overview target={target}, world retained={sameWorld}. {h.Session.Message}");
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    private static void CloseWithoutPause()
    {
        using var h = new Harness(); var foreground = WindowEventListener.ForegroundWindow;
        h.Session.Pan(new(220, 90), DateTimeOffset.UtcNow); h.Settle(); var camera = h.Session.Workspace.Camera;
        var survivor = h.B.Bounds;
        h.A.Hide(); h.Tick();
        if (!h.Session.IsRunning || h.B.Bounds != survivor) throw new InvalidOperationException("Native hide paused or restored a survivor.");
        h.A.Close(); h.Tick();
        if (!h.Session.IsRunning || h.Session.ManagedIds.Count != 1 || h.B.Bounds != survivor) throw new InvalidOperationException("Native destroy changed the active canvas.");
        h.B.Close(); h.Tick();
        if (!h.Session.IsRunning || h.Session.ManagedIds.Count != 0 || h.Session.Workspace.Camera != camera) throw new InvalidOperationException("Last native close ended the canvas.");
        using var next = new Fixture("BFW subsequent fixture", 260); next.Show(); FixtureDesktop.PlaceOwnWindow(next.Handle);
        var original = next.Bounds;
        var selection = h.Catalog.Inspect().Entries.Where(entry => entry.Observation.Handle == next.Handle).ToArray();
        if (!h.Session.AddWindows(selection, DateTimeOffset.UtcNow)) throw new InvalidOperationException(h.Session.Message);
        h.Settle();
        if (h.Session.Workspace.Camera != camera || WindowEventListener.ForegroundWindow != foreground) throw new InvalidOperationException("Subsequent admission reset the view or activated a window.");
        h.Session.Pause();
        if (next.Bounds != original) throw new InvalidOperationException("Subsequent window lost its independent recovery position.");
    }
    private static void CycleFrames()
    {
        using var h = new Harness(); var foreground = WindowEventListener.ForegroundWindow; var before = h.A.Bounds;
        var now = DateTimeOffset.UtcNow;
        Require(h.Session.CycleWindow(1, now, animate: true), h.Session.Message);
        h.Session.AdvanceCameraTransition(now.AddMilliseconds(65)); h.Settle(); var first = h.A.Bounds;
        h.Session.AdvanceCameraTransition(now.AddMilliseconds(100)); h.Settle();
        Require(first != before && h.A.Bounds != first && h.A.Size == h.OriginalA.Size && h.Session.HasCameraTransition
            && WindowEventListener.ForegroundWindow == foreground, "Native cycle skipped intermediate frames or activated early.");
        h.Session.Pause(); Require(!h.Session.HasCameraTransition && h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB, "Pause did not cancel the native camera transition and restore originals.");
    }
    private static void Detachment()
    {
        using var h = new Harness(); var foreground = WindowEventListener.ForegroundWindow;
        h.Session.Pan(new(120, 60), DateTimeOffset.UtcNow); h.Settle(); var pinnedBounds = h.A.Bounds;
        var entry = h.Catalog.Current.Entries.Single(item => item.Observation.Handle == h.A.Handle); var identity = entry.Observation.Identity!.Value;
        WindowPinMarker.Set(identity, true);
        try
        {
            Require(h.Session.DetachWindow(entry.Id!.Value), h.Session.Message);
            using (var journal = System.Text.Json.JsonDocument.Parse(File.ReadAllText(h.JournalPath)))
                Require(journal.RootElement.GetProperty("Entries").GetArrayLength() == 1, "Detached window retained durable recovery ownership.");
            h.Session.Pan(new(80, -20), DateTimeOffset.UtcNow); h.Settle();
            Require(h.A.Bounds == pinnedBounds && WindowPinMarker.IsPinned(identity), "Fixed window followed a later native pan.");
            WindowPinMarker.Set(identity, false); entry = h.Catalog.Inspect().Entries.Single(item => item.Observation.Handle == h.A.Handle);
            Require(h.Session.AddWindows([entry], DateTimeOffset.UtcNow, preservePhysicalPosition: true), h.Session.Message); h.Settle();
            Require(h.A.Bounds == pinnedBounds && WindowEventListener.ForegroundWindow == foreground, "Rejoin moved or activated the window.");
            h.Session.Pause(); Require(h.A.Bounds == pinnedBounds && h.B.Bounds == h.OriginalB, "Rejoined recovery did not use the new admission's original position.");
        }
        finally { WindowPinMarker.Set(identity, false); }
    }
    private sealed class Fixture : Form
    {
        internal volatile bool BlockNext;
        internal bool RejectMoves;
        internal int? ClampLayoutWidth;
        internal Fixture(string title, int x) { Text = title; Bounds = new(x, 180, 440, 310); StartPosition = FormStartPosition.Manual; Opacity = 0; }
        protected override bool ShowWithoutActivation => true;
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x46)
            {
                if (BlockNext) { BlockNext = false; Thread.Sleep(2200); }
                if (RejectMoves)
                {
                    var position = Marshal.PtrToStructure<WindowPosition>(message.LParam);
                    position.Flags |= 2; Marshal.StructureToPtr(position, message.LParam, false);
                }
                if (ClampLayoutWidth is { } width)
                {
                    var position = Marshal.PtrToStructure<WindowPosition>(message.LParam);
                    if ((position.Flags & 1) == 0 && position.Width == width)
                    {
                        position.Width += 30;
                        Marshal.StructureToPtr(position, message.LParam, false);
                    }
                }
            }
            base.WndProc(ref message);
        }
        [StructLayout(LayoutKind.Sequential)] private struct WindowPosition
        { internal nint Window; internal nint InsertAfter; internal int X; internal int Y; internal int Width; internal int Height; internal uint Flags; }
    }
    private sealed class Harness : IDisposable
    {
        internal readonly Fixture A = new("BFW managed A", 180);
        internal readonly Fixture B = new("BFW managed B", 800);
        internal readonly DesktopWindowCatalog Catalog = new(0);
        internal readonly ManagedCanvasSession Session;
        internal readonly Rectangle OriginalA;
        internal readonly Rectangle OriginalB;
        internal readonly string JournalPath;
        internal Harness(BookmarkCollection? bookmarks = null)
        {
            try
            {
                A.Show(); B.Show();
                FixtureReadiness.Wait(A.Handle);
                FixtureReadiness.Wait(B.Handle);
                OriginalA = A.Bounds; OriginalB = B.Bounds;
                JournalPath = StorageChecks.NewPath("managed");
                Session = new(() => new(new JsonRecoveryJournalStore(JournalPath), new WindowsRecoveryWindowPort(0)), new NativeWindowMotionPort(), new DesktopDisplayCatalog().ReadDisplays(), bookmarks);
                Begin();
            }
            catch { Session?.Dispose(); A.Dispose(); B.Dispose(); throw; }
        }
        internal void Begin()
        {
            var selection = Catalog.Inspect().Entries.Where(entry => entry.Observation.Handle == A.Handle || entry.Observation.Handle == B.Handle).ToArray();
            Require(Session.Start(selection, DateTimeOffset.UtcNow), Session.Message);
            Settle();
        }
        internal void Tick(DateTimeOffset? now = null, nint foreground = 0) =>
            Session.Observe(Catalog.Inspect(), foreground == 0 ? WindowEventListener.ForegroundWindow : foreground, now ?? DateTimeOffset.UtcNow);
        internal void Settle() => PumpUntil(() => { Tick(); return !Session.HasPending; });
        public void Dispose() { Session.Dispose(); A.Dispose(); B.Dispose(); }
    }
    private static Dictionary<nint, RectD?> Shell(DesktopWindowCatalog catalog) => catalog.Inspect().Entries
        .Where(entry => entry.Observation.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW")
        .ToDictionary(entry => entry.Observation.Handle, entry => entry.Observation.Bounds);
    private static void Arrangement()
    {
        using var h = new Harness(); h.Session.Pan(new(120, 80), DateTimeOffset.UtcNow); h.Settle();
        var before = h.Session.Workspace.Windows.ToArray(); var nativeB = h.B.Bounds;
        var aId = h.Catalog.Current.Entries.Single(e => e.Observation.Handle == h.A.Handle).Id!.Value;
        var foreground = WindowEventListener.ForegroundWindow; var shell = Shell(h.Catalog);
        var plan = h.Session.PreviewArrangement([aId], h.Session.Workspace.Camera.Bounds);
        Require(plan is not null && h.Session.ApplyArrangement(plan, DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(h.B.Bounds == nativeB && h.A.Size == h.OriginalA.Size && h.Session.CanUndoArrangement, "Arrangement changed unselected bounds or size.");
        Require(h.Session.Pan(new(150, -40), DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        var camera = h.Session.Workspace.Camera; var history = h.Session.Workspace.PreviousView; var label = h.Session.Workspace.AddBookmark("Synthetic arrangement");
        Require(h.Session.UndoArrangement(DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(h.Session.Workspace.Windows.SequenceEqual(before) && h.Session.Workspace.Camera == camera
            && h.Session.Workspace.PreviousView == history && h.Session.Workspace.Bookmarks.Single() == label
            && h.A.Bounds == new Rectangle(h.OriginalA.X - (int)camera.Position.X, h.OriginalA.Y - (int)camera.Position.Y, h.OriginalA.Width, h.OriginalA.Height)
            && WindowEventListener.ForegroundWindow == foreground && shell.OrderBy(p => p.Key).SequenceEqual(Shell(h.Catalog).OrderBy(p => p.Key)), "Undo changed navigation, foreground or shell.");
        h.Session.Pause();
        Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB && !h.Session.CanUndoArrangement, "Pause did not restore arrangement originals.");
        using var journal = System.Text.Json.JsonDocument.Parse(File.ReadAllText(h.JournalPath));
        Require(journal.RootElement.GetProperty("Entries").GetArrayLength() == 0, "Arrangement retained recovery records after pause.");
    }
    private static void ArrangementRefused()
    {
        using var h = new Harness(); var plan = h.Session.PreviewArrangement(h.Session.ManagedIds, h.Session.Workspace.Camera.Bounds);
        h.B.RejectMoves = true; var now = DateTimeOffset.UtcNow;
        Require(plan is not null && h.Session.ApplyArrangement(plan, now), h.Session.Message); h.Tick(now.AddMilliseconds(1700));
        Require(!h.Session.IsRunning && !h.Session.CanUndoArrangement && h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB,
            "Refused arrangement stranded a partial group.");
        using var journal = System.Text.Json.JsonDocument.Parse(File.ReadAllText(h.JournalPath));
        Require(journal.RootElement.GetProperty("Entries").GetArrayLength() == 0, "Refused arrangement retained recovery ownership.");
        h.B.RejectMoves = false;
    }
    private static void ResizeLayout()
    {
        using var h = new Harness();
        var monitor = new DesktopDisplayCatalog().ReadDisplays().Primary;
        var original = h.Session.Workspace.Windows.ToArray();
        var ids = new[] { h.A.Handle, h.B.Handle }.Select(handle => h.Catalog.Current.Entries.Single(entry => entry.Observation.Handle == handle).Id).ToArray();
        var plan = h.Session.PreviewLayout(monitor, WindowLayoutTemplate.EqualColumns, ids)!;
        Require(h.Session.ApplyArrangement(plan, DateTimeOffset.UtcNow) && h.Session.Workspace.Windows.SequenceEqual(original), h.Session.Message);
        h.Settle();
        var slots = WindowLayout.Slots(WindowLayoutTemplate.EqualColumns, monitor.WorkArea);
        Require(h.A.Width == slots[0].Width && h.B.Width == slots[1].Width && h.A.Height == slots[0].Height
            && h.Session.CanUndoArrangement, "Native resize did not reach both physical targets.");
        Require(h.Session.Pan(new(40, -40), DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        var camera = h.Session.Workspace.Camera;
        Require(h.Session.UndoArrangement(DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(h.Session.Workspace.Windows.SequenceEqual(original) && h.Session.Workspace.Camera == camera
            && h.A.Size == h.OriginalA.Size && h.B.Size == h.OriginalB.Size, "Undo did not restore original sizes at the panned camera.");
        var snap = h.Session.PreviewLayout(monitor, WindowLayoutTemplate.Snap, [null, null, ids[0], null, null, null])!;
        Require(h.Session.ApplyArrangement(snap, DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(h.A.Size != h.OriginalA.Size && h.Session.CanUndoArrangement,
            $"Native snap did not resize. State {h.Session.Status}, A {h.A.Size}, original {h.OriginalA.Size}, target {snap.Targets[0].Bounds.Size}. {h.Session.Message}");
        h.Session.Pause();
        Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB && !h.Session.CanUndoArrangement, "Pause did not restore pre-ownership bounds.");
    }
    private static void ResizeLayoutClamped()
    {
        using var h = new Harness();
        var monitor = new DesktopDisplayCatalog().ReadDisplays().Primary;
        var before = h.Session.Workspace.Windows.ToArray();
        var ids = new[] { h.A.Handle, h.B.Handle }.Select(handle => h.Catalog.Current.Entries.Single(entry => entry.Observation.Handle == handle).Id).ToArray();
        var plan = h.Session.PreviewLayout(monitor, WindowLayoutTemplate.EqualColumns, ids)!;
        var expected = WindowLayout.Slots(WindowLayoutTemplate.EqualColumns, monitor.WorkArea)[1].Width;
        Require(expected != h.OriginalB.Width, "Fixture needs a different target size.");
        h.B.ClampLayoutWidth = expected;
        Require(h.Session.ApplyArrangement(plan, DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(!h.Session.IsRunning && h.Session.Workspace.Windows.SequenceEqual(before)
            && h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB, "A clamped native size did not trigger full recovery.");
    }
    private static void PanAndShell()
    {
        using var h = new Harness(); var shell = Shell(h.Catalog); var foreground = WindowEventListener.ForegroundWindow;
        var world = h.Session.Workspace.Windows.ToArray();
        Require(h.Session.Pan(new(100, 80), DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(h.A.Left == h.OriginalA.Left - 100 && h.A.Top == h.OriginalA.Top - 80 && h.B.Left == h.OriginalB.Left - 100
            && h.A.Size == h.OriginalA.Size && h.B.Size == h.OriginalB.Size && h.Session.Workspace.Windows.SequenceEqual(world), "Native batch changed size or world layout.");
        Require(foreground == WindowEventListener.ForegroundWindow, "Pan stole focus.");
        var after = Shell(h.Catalog);
        Require(shell.All(item => after.TryGetValue(item.Key, out var bounds) && bounds == item.Value), "Background/taskbar geometry changed.");
    }
    private static void FocusAndResume()
    {
        using var h = new Harness(); var world = h.Session.Workspace.Windows.ToArray();
        h.Session.Navigate(new(10000, 0), DateTimeOffset.UtcNow); h.Settle();
        Require(h.Session.ParkedCount == 2, "Far camera did not park.");
        // Exercise the same foreground observation path used by taskbar/Alt+Tab activation.
        h.Tick(foreground: h.B.Handle); h.Settle();
        Require(h.Session.ParkedCount == 0 && h.Session.Workspace.Windows.SequenceEqual(world), "Foreground did not focus the whole view.");
        var camera = h.Session.Workspace.Camera.Position;
        h.Session.Pause(); Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB, "Pause did not recover originals.");
        h.Begin(); Require(h.Session.Workspace.Camera.Position == camera && h.Session.Workspace.Windows.SequenceEqual(world), "Resume lost layout.");
    }
    private static void BookmarkNavigation()
    {
        var path = Path.Combine(Path.GetDirectoryName(StorageChecks.NewPath("managed-bookmarks"))!, "bookmarks.json");
        using var labels = new BookmarkLibrary(() => new JsonBookmarkStore(path)); Require(labels.Reload(), labels.Message);
        var home = labels.Add("同名位置", PointD.Zero)!; var far = labels.Add("同名位置", new(6000, -5000))!;
        using var h = new Harness(labels.Collection); var windows = h.Session.Workspace.Windows.ToArray(); var foreground = WindowEventListener.ForegroundWindow;
        Require(h.Session.GoToBookmark(far.Id, DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(h.Session.ParkedCount == 2, "Label jump did not move the camera to its saved region.");
        var a = h.A.Bounds; var b = h.B.Bounds; var camera = h.Session.Workspace.Camera;
        Require(labels.Rename(far.Id, "重命名后") && labels.Reload(), labels.Message);
        Require(h.A.Bounds == a && h.B.Bounds == b && h.Session.Workspace.Camera == camera, "Rename/reload moved native windows.");
        Require(h.Session.GoToBookmark(home.Id, DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB && h.Session.Workspace.Windows.SequenceEqual(windows), "Label jump changed world layout.");
        Require(h.Session.Back(DateTimeOffset.UtcNow), "Label jump lost navigation history."); h.Settle();
        a = h.A.Bounds; b = h.B.Bounds; camera = h.Session.Workspace.Camera;
        Require(labels.Remove(far.Id) && !h.Session.GoToBookmark(far.Id, DateTimeOffset.UtcNow), "Removed label still navigated.");
        Require(h.A.Bounds == a && h.B.Bounds == b && h.Session.Workspace.Camera == camera && foreground == WindowEventListener.ForegroundWindow,
            "Deletion moved or activated native windows.");
        h.Session.Pause(); Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB, "Label navigation could not recover.");
    }
    private static void LateWindow()
    {
        using var h = new Harness(); h.Session.Navigate(new(300, -160), DateTimeOffset.UtcNow); h.Settle();
        var label = h.Session.Workspace.AddBookmark("接入前"); var camera = h.Session.Workspace.Camera; var history = h.Session.Workspace.PreviousView;
        var world = h.Session.Workspace.Windows.ToArray(); var a = h.A.Bounds; var b = h.B.Bounds; var foreground = WindowEventListener.ForegroundWindow;
        using var late = new Fixture("BFW runtime late C", 400); late.Show();
        PumpUntil(() => { h.Catalog.Inspect(); return h.Catalog.Current.AdmittedWindows.Any(window => window.Handle == late.Handle); });
        var original = late.Bounds; var entry = h.Catalog.Current.Entries.Single(item => item.Observation.Handle == late.Handle);
        Require(h.Session.AddWindows([entry], DateTimeOffset.UtcNow), h.Session.Message); h.Settle();
        var added = h.Session.Workspace.Windows.Single(window => window.Id == entry.Id);
        Require(h.Session.IsRunning && h.Session.Workspace.Windows.Count == 3 && h.A.Bounds == a && h.B.Bounds == b
            && h.Session.Workspace.Camera == camera && h.Session.Workspace.PreviousView == history && h.Session.Workspace.Bookmarks.Single() == label
            && world.All(old => h.Session.Workspace.Windows.Contains(old)) && late.Size == original.Size
            && world.All(old => !NearbyWindowPlacement.OverlapsWithGap(old.Bounds, added.Bounds))
            && foreground == WindowEventListener.ForegroundWindow, "Late native admission changed prior layout, navigation, size or foreground.");
        using (var journal = System.Text.Json.JsonDocument.Parse(File.ReadAllText(h.JournalPath)))
            Require(journal.RootElement.GetProperty("Entries").GetArrayLength() == 3, "Late ownership was not durable.");
        h.Session.Pause();
        Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB && late.Bounds == original, "Late native originals were not restored.");
    }
    private static void LateRefused()
    {
        using var h = new Harness();
        Require(h.Session.Pan(new(200, 100), DateTimeOffset.UtcNow), h.Session.Message);
        h.Settle();
        var managed = h.Session.ManagedIds.ToHashSet();
        var a = h.A.Bounds; var b = h.B.Bounds; var camera = h.Session.Workspace.Camera;
        using var late = new Fixture("BFW runtime refusing C", 200) { RejectMoves = true }; late.Show();
        PumpUntil(() => { h.Catalog.Inspect(); return h.Catalog.Current.AdmittedWindows.Any(window => window.Handle == late.Handle); });
        var original = late.Bounds; var now = DateTimeOffset.UtcNow;
        var entry = h.Catalog.Current.Entries.Single(item => item.Observation.Handle == late.Handle);
        Require(h.Session.AddWindows([entry], now), h.Session.Message);
        Require(h.Session.HasPending && h.Session.ManagedIds.Contains(entry.Id!.Value), "Refusing window never entered pending placement.");
        h.Tick(now.AddMilliseconds(1700));
        Require(h.Session.IsRunning && !h.Session.HasPending && managed.SetEquals(h.Session.ManagedIds)
            && h.Session.Workspace.Camera == camera && h.A.Bounds == a && h.B.Bounds == b && late.Bounds == original,
            "Late refusal failed to restore the refusing window independently.");
        CheckRecoveryEntries(h.JournalPath, 2);
        h.Session.Pause();
        Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB && late.Bounds == original, "Pause failed to restore existing members.");
        CheckRecoveryEntries(h.JournalPath, 0);
    }
    private static void RefusedMove()
    {
        using var h = new Harness(); h.B.RejectMoves = true;
        var a = h.Catalog.Current.Entries.Single(entry => entry.Observation.Handle == h.A.Handle).Id!.Value;
        var camera = h.Session.Workspace.Camera.Position;
        var now = DateTimeOffset.UtcNow;
        Require(h.Session.Pan(new(100, 40), now) && h.Session.HasPending, h.Session.Message);
        h.Tick(now.AddMilliseconds(1700));
        Require(h.Session.IsRunning && !h.Session.HasPending && h.Session.ManagedIds.SequenceEqual([a])
            && h.Session.Workspace.Camera.Position == camera + new PointD(100, 40)
            && h.A.Location == h.OriginalA.Location - new Size(100, 40) && h.A.Size == h.OriginalA.Size
            && h.B.Bounds == h.OriginalB, "Refused movement failed to restore the refusing window independently.");
        CheckRecoveryEntries(h.JournalPath, 1);
        h.Session.Pause();
        Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB, "Pause failed to restore the remaining member.");
        CheckRecoveryEntries(h.JournalPath, 0);
    }
    private static void CheckRecoveryEntries(string journalPath, int count)
    {
        using var journal = System.Text.Json.JsonDocument.Parse(File.ReadAllText(journalPath));
        Require(journal.RootElement.GetProperty("Entries").GetArrayLength() == count, "Unexpected durable recovery ownership.");
    }
    private static void Popup()
    {
        using var h = new Harness(); h.Session.Navigate(new(10000, 0), DateTimeOffset.UtcNow); h.Settle();
        using var popup = new Fixture("BFW managed dialog", 400); popup.Show(h.A);
        h.Tick();
        Require(h.Session.IsRunning, "Modeless popup interrupted the canvas.");
        h.A.Enabled = false; // Match the disabled owner of a Win32 modal dialog.
        PumpUntil(() => { h.Tick(); return !h.Session.IsRunning; });
        Require(h.A.Bounds == h.OriginalA && h.B.Bounds == h.OriginalB, "Popup owner stayed parked.");
    }
    private static void HungChild()
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "BorderlessFlatWindow.Windows.Checks.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        start.ArgumentList.Add("--serve-management-fixtures");
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Cannot start managed fixtures.");
        try
        {
            var line = ReadLine(child); var fields = line.Split(' ');
            Require(fields.Length == 3 && fields[0] == "READY", "Invalid child response: " + line);
            nint[] handles = [checked((nint)long.Parse(fields[1])), checked((nint)long.Parse(fields[2]))];
            var catalog = new DesktopWindowCatalog(0);
            PumpUntil(() => catalog.Inspect().AdmittedWindows.Count(window => handles.Contains(window.Handle)) == 2);
            var path = StorageChecks.NewPath("hung-managed");
            using var session = new ManagedCanvasSession(() => new(new JsonRecoveryJournalStore(path), new WindowsRecoveryWindowPort(0)),
                new NativeWindowMotionPort(), new DesktopDisplayCatalog().ReadDisplays());
            var selection = catalog.Current.Entries.Where(entry => handles.Contains(entry.Observation.Handle)).ToArray();
            Require(session.Start(selection, DateTimeOffset.UtcNow), session.Message);
            PumpUntil(() => { session.Observe(catalog.Inspect(), 0, DateTimeOffset.UtcNow); return !session.HasPending; });
            var originals = catalog.Current.Entries.Where(entry => handles.Contains(entry.Observation.Handle)).ToDictionary(entry => entry.Observation.Handle, entry => entry.Observation.Bounds);
            child.StandardInput.WriteLine("BLOCKNEXT"); child.StandardInput.Flush(); Require(ReadLine(child) == "ARMED", "Child did not arm stall.");
            var now = DateTimeOffset.UtcNow; var watch = Stopwatch.StartNew();
            session.Pan(new(300, 0), now);
            Require(watch.Elapsed < TimeSpan.FromMilliseconds(700), "Deferred batch blocked on the other process UI.");
            session.Observe(catalog.Inspect(), 0, now.AddMilliseconds(1700));
            Require(!session.IsRunning, "Stalled UI remained managed.");
            PumpFor(TimeSpan.FromMilliseconds(2400));
            using (var recovery = new RecoverySession(new JsonRecoveryJournalStore(path), new WindowsRecoveryWindowPort(0)))
                Require(recovery.RecoverAll().IsComplete, "Responsive child could not finish pending recovery.");
            var after = catalog.Inspect();
            Require(after.Entries.Where(entry => handles.Contains(entry.Observation.Handle))
                .All(entry => originals[entry.Observation.Handle] == entry.Observation.Bounds), "A late async move defeated recovery.");
        }
        finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(); } }
    }
    internal static int Serve()
    {
        ApplicationConfiguration.Initialize();
        using var a = new Fixture("BFW child managed A", 180); using var b = new Fixture("BFW child managed B", 800);
        a.Show(); b.Show();
        Console.WriteLine($"READY {a.Handle.ToInt64()} {b.Handle.ToInt64()}"); Console.Out.Flush();
        var commands = new Thread(() =>
        {
            while (Console.ReadLine() is { } command)
                if (command == "BLOCKNEXT") { a.BlockNext = true; Console.WriteLine("ARMED"); Console.Out.Flush(); }
        }) { IsBackground = true };
        commands.Start(); System.Windows.Forms.Application.Run(new ApplicationContext(a)); return 0;
    }
    private static string ReadLine(Process child)
    {
        var line = child.StandardOutput.ReadLineAsync(); PumpUntil(() => line.IsCompleted);
        return line.GetAwaiter().GetResult() ?? throw new InvalidOperationException("Child ended: " + child.StandardError.ReadToEnd());
    }
    private static void PumpUntil(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(6)) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
        Require(done(), "Managed fixture timed out.");
    }
    private static void PumpFor(TimeSpan duration)
    { var watch = Stopwatch.StartNew(); while (watch.Elapsed < duration) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
