using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows.Recovery;

namespace BorderlessFlatWindow.Windows.Checks;

internal static partial class ManagedCanvasChecks
{
    internal static void RunMixedDpi(Action<string, Action> check)
    {
        var displays = new DesktopDisplayCatalog().ReadDisplays();
        var pairs = (from origin in displays.Monitors
                     from direction in Enum.GetValues<DisplayDirection>()
                     let destination = displays.FindAdjacent(origin, direction)
                     where destination is not null && origin.EffectiveDpi != destination.EffectiveDpi
                     select (Origin: origin, Destination: destination, Direction: direction)).ToArray();
        if (!displays.HasKnownDpi || pairs.Length < 2)
        {
            check("Mixed-DPI canvas requires adjacent screens with different scaling",
                () => throw new InvalidOperationException("Connect extended screens with different DPI before running this fixture."));
            return;
        }
        foreach (var pair in pairs)
            check($"Physical {pair.Origin.EffectiveDpi} → {pair.Destination!.EffectiveDpi} pan, adjacent move, undo and pause",
                () => MixedDpiCanvas(displays, pair.Origin, pair.Destination!, pair.Direction));
    }

    private static void MixedDpiCanvas(DisplayLayout displays, DisplayMonitor from, DisplayMonitor to, DisplayDirection direction)
    {
        using var a = CreateWindow("BFW mixed-DPI first fixture", from);
        using var b = CreateWindow("BFW mixed-DPI second fixture", to);
        var catalog = new DesktopWindowCatalog(0);
        var originals = catalog.Inspect().Entries.Where(e => e.Observation.Handle == a.Handle || e.Observation.Handle == b.Handle).ToArray();
        Require(originals.Length == 2 && originals.All(e => e.Admission.IsAdmitted), "Expected only two ordinary fixture windows.");
        var aId = originals.Single(e => e.Observation.Handle == a.Handle).Id!.Value;
        var aBefore = ReadBounds(a);
        var bBefore = ReadBounds(b);
        var journal = StorageChecks.NewPath("mixed-canvas");
        using var session = new ManagedCanvasSession(() => new RecoverySession(new JsonRecoveryJournalStore(journal), new WindowsRecoveryWindowPort(0)),
            new NativeWindowMotionPort(), displays);
        Require(session.Start(originals, DateTimeOffset.UtcNow), session.Message);
        Settle();
        var world = session.Workspace.Windows.ToArray();
        var otherCamera = session.Workspace.CameraFor(to);
        Require(session.SelectDisplay(from.Identity) && session.Pan(new(15, 12), DateTimeOffset.UtcNow), session.Message);
        Settle();
        var pannedA = ReadBounds(a);
        Require(a.DeviceDpi == from.EffectiveDpi && pannedA.Position != aBefore.Position && pannedA.Size == aBefore.Size
            && ReadBounds(b) == bBefore && session.Workspace.CameraFor(to) == otherCamera
            && session.Workspace.Windows.SequenceEqual(world), "Within-screen pan moved the other screen or world layout.");
        Require(session.Back(DateTimeOffset.UtcNow), session.Message);
        Settle();
        Require(ReadBounds(a) == aBefore && ReadBounds(b) == bBefore, "Returning the view did not restore original positions.");

        var plan = session.PreviewDisplayMove(aId, direction);
        Require(plan is not null && session.ApplyArrangement(plan, DateTimeOffset.UtcNow), session.Message);
        Settle();
        var applied = ReadBounds(a);
        Require(a.DeviceDpi == to.EffectiveDpi && ReadBounds(b) == bBefore && plan is not null
            && session.Workspace.MapperFor(to).TryProjectWindow(plan.Targets.Single().Bounds, out var target)
            && applied == target.ToRectD() && plan.Targets.Single().Bounds.Size == world.Single(window => window.Id == aId).Bounds.Size,
            "Adjacent move lost the destination's physical dimensions, logical size, or changed the other window.");
        Require(session.Pan(new(31, -24), DateTimeOffset.UtcNow), session.Message);
        Settle();
        var camera = session.Workspace.Camera;
        Require(session.UndoArrangement(DateTimeOffset.UtcNow), session.Message);
        Settle();
        Require(a.DeviceDpi == from.EffectiveDpi && session.Workspace.Camera == camera && session.Workspace.Windows.SequenceEqual(world),
            "Undo lost the original world or current view.");
        session.Pause();
        using var store = new JsonRecoveryJournalStore(journal);
        Require(session.Status == CanvasSessionStatus.Paused && ReadBounds(a) == aBefore && ReadBounds(b) == bBefore
            && store.Load()!.Entries.Count == 0, "Pause did not exactly restore both original windows.");

        RectD ReadBounds(Fixture target)
        {
            catalog.RefreshWindow(target.Handle);
            return catalog.Current.Entries.Single(e => e.Observation.Handle == target.Handle).Observation.Bounds!.Value;
        }

        void Settle()
        {
            PumpUntil(() =>
            {
                foreach (var handle in session.PendingHandles) catalog.RefreshWindow(handle);
                session.Observe(catalog.Current, 0, DateTimeOffset.UtcNow);
                return !session.HasPending;
            });
            Require(session.IsRunning, session.Message);
        }
    }

    private static Fixture CreateWindow(string title, DisplayMonitor monitor)
    {
        var window = new Fixture(title, monitor.WorkArea.Left + 70)
        {
            AutoScaleMode = AutoScaleMode.Dpi,
            Location = new(monitor.WorkArea.Left + 70, monitor.WorkArea.Top + 65)
        };
        try { window.Show(); FixtureReadiness.Wait(window.Handle); return window; }
        catch { window.Dispose(); throw; }
    }
}
