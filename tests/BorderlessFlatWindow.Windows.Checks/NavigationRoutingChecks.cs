using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Application.Navigation;

namespace BorderlessFlatWindow.Windows.Checks;

internal static class NavigationRoutingChecks
{
    internal static int RunStandalone()
    {
        var errors = 0; var count = 0;
        Run((name, action) =>
        {
            count++;
            try { action(); Console.WriteLine("PASS " + name); }
            catch (Exception error) { errors++; Console.WriteLine("FAIL " + name + ": " + error.Message); }
        });
        Console.WriteLine($"{count - errors}/{count} isolated input-worker checks passed (no hooks or desktop input).");
        return errors == 0 ? 0 : 1;
    }
    internal static void Run(Action<string, Action> check)
    {
        check("Desktop worker consumes only Ctrl+Alt wheel and complete Tab pairs", Desktop);
        check("The first desktop button down starts a complete two-button gesture despite async button timing", Chord);
        check("Crosshair is independent of desktop navigation and continuously consumes relative motion and clicks", Crosshair);
        check("Crosshair Escape and toggle restore cursor ownership and drain held button releases", Exit);
        check("Crosshair pause, focus, menu and input-source changes release only its own capture", Boundaries);
        check("Hook liveness requires sustained raw movement without callbacks and defers across unsafe boundaries", HookLiveness);
        check("Crosshair menu entry waits for closure and cannot outlive cancellation, pause or timeout", MenuEntry);
        check("A temporarily unavailable UI wake does not strand startup input until a settings drain", StartupWake);
        check("Absolute remote mouse samples keep crosshair active and accumulate normalized motion at the center", RemoteAbsolute);
        check("Legacy remote movement falls back without exit, skips baseline and duplicate positions, and restores ownership", RemoteLegacy);
        check("Pointer source handovers rebaseline instead of double-counting or jumping the camera", SourceHandover);
        check("Precision desktop wheel routes both axes and reserves Ctrl-wheel for the application", PrecisionWheel);
        check("Delivered input wakes retry after a stopped UI timer without a settings drain or additional input", DeliveredWake);
        check("Low-frequency UI health preserves idle desktop/touch input while a truly blocked UI still faults", IdleHealth);
        check("A new canvas input session clears an earlier suspension without bypassing Escape in the current session", SessionReentry);
        check("Application Ctrl+Alt wheel routes only while accepted and preserves native scrolling on rejection", ApplicationWheel);
        check("Ctrl+middle pairs both releases and preserves the crosshair entry screen", MiddleCrosshair);
        check("Global page and window commands preserve direction and physical screen", ScopedCommands);
        check("Explicit throw preserves its press anchor, pairs cancellation and returns one short click", ExplicitThrow);
        check("Blocked UI drain coalesces consecutive crosshair samples without losing the exit boundary", BufferedCrosshair);
        check("Relative motion alone cannot pan at an edge", NoEdgeMotion);
        check("Touch wheel mode routes both axes over applications while taps and complete left drags pass through", TouchWheelMode);
        check("Touch mode preserves menus and application keys, exits on Escape/pause, and switches cleanly to crosshair", TouchBoundaries);
        check("Custom context keys match all modifiers and reconfiguration cannot retain old key capture", CustomContextKeys);
        check("Touch mode consumes direct target-window wheel messages after desktop mouse navigation and respects exit", DirectTouchWheel);
        check("A touch exit publishes inactive state and its reason before notifying the UI", TouchExitPublication);
        check("A solitary touch desktop context tap is handed off once while application right clicks pass through", TouchDesktopContext);
        check("Touch desktop handoff cancels across menu, target and pause changes and pairs the withheld release", TouchDesktopContextBoundaries);
    }
    private static void TouchDesktopContext()
    {
        using var h = new Harness(); h.Input.SetTouchNavigation(true); h.Input.Drain();
        Require(h.Input.MouseRoutingCheck(0x204, h.Desktop.Pointer, before: () => h.Desktop.Keys.Add(2)), "Desktop context down reached the wheel surface before handoff.");
        Require(h.Input.MouseRoutingCheck(0x205, h.Desktop.Pointer, before: () => h.Desktop.Keys.Remove(2)), "Desktop context up was not paired.");
        Require(h.Input.TouchContextValidatedForCheck() == 1 && h.Input.State.Touch && h.Input.Drain().Count == 0, "Desktop context tap was lost, duplicated or exited touch mode.");
        h.Desktop.Desktop = false;
        Require(!h.Input.MouseRoutingCheck(0x204, h.Desktop.Pointer, before: () => h.Desktop.Keys.Add(2))
            && !h.Input.MouseRoutingCheck(0x205, h.Desktop.Pointer, before: () => h.Desktop.Keys.Remove(2)), "Application context input was intercepted.");
        Require(h.Input.TouchContextValidatedForCheck() == 1, "Application context input was replayed.");
    }
    private static void TouchDesktopContextBoundaries()
    {
        using var h = new Harness(); h.Input.SetTouchNavigation(true); h.Input.Drain();
        void Down() => Require(h.Input.MouseRoutingCheck(0x204, h.Desktop.Pointer, before: () => h.Desktop.Keys.Add(2)), "Desktop down was not captured.");
        void Up() => Require(h.Input.MouseRoutingCheck(0x205, h.Desktop.Pointer, before: () => h.Desktop.Keys.Remove(2)), "A withheld release escaped.");
        Down(); h.Desktop.MenuActive = true; Up(); h.Desktop.MenuActive = false;
        Down(); h.Desktop.Desktop = false; Up(); h.Desktop.Desktop = true;
        Down(); h.Input.MouseRoutingCheck(0x201, h.Desktop.Pointer, before: () => h.Desktop.Keys.Add(1)); Up();
        h.Input.MouseRoutingCheck(0x202, h.Desktop.Pointer, before: () => h.Desktop.Keys.Remove(1));
        Require(h.Input.TouchContextValidatedForCheck() == 0, "A cancelled chord was handed off.");
        Down(); Up(); Require(h.Input.TouchContextValidatedForCheck() == 1, "A completed left chord poisoned the following context tap.");
        Down(); h.Input.SetAvailable(false); h.Input.SynchronizeRoutingCheck(); h.Input.Drain(); Up();
        Require(h.Input.TouchContextValidatedForCheck() == 1 && !h.Input.State.Touch, "An invalidated context tap was handed to another target.");
        Require(!h.Input.MouseRoutingCheck(0x205, h.Desktop.Pointer), "An already paired release stayed captured.");
    }
    private static void TouchExitPublication()
    {
        var platform = new Platform(); GlobalNavigationInput? observed = null; var armed = false;
        NavigationMode? notifiedMode = null; string? notifiedReason = null;
        using var input = new GlobalNavigationInput(() =>
        {
            if (armed) { notifiedMode ??= observed!.State.Mode; notifiedReason ??= observed!.LastExitReason; }
        }, null, null, platform);
        observed = input; input.SetAvailable(true); input.SynchronizeRoutingCheck();
        Require(input.SetTouchNavigation(true), "Touch did not start."); input.Drain(); armed = true;
        input.SetTouchNavigation(false);
        Require(notifiedMode == NavigationMode.Inactive, "The UI was notified of exit while the published mode still said Touch.");
        Require(notifiedReason == "触控导航已退出。", "A touch exit left an unrelated previous exit reason.");
        Require(input.Drain().Single().Input.Kind == NavigationInputKind.Exit, "Touch exit lost its notification packet.");
    }
    private static void DirectTouchWheel()
    {
        using var h = new Harness();
        h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120); h.Input.Drain();
        h.Input.SetTouchNavigation(true); h.Input.Drain();
        h.Input.TouchWheelMessageRoutingCheck(0x20A, 1);
        h.Input.SynchronizeRoutingCheck(() => h.Desktop.Keys.Add(0x11));
        h.Input.TouchWheelMessageRoutingCheck(0x20A, 1, control: true);
        Require(h.Input.Drain().Count == 0, "Plain or Ctrl-only direct touch wheel reached navigation.");
        h.Input.SynchronizeRoutingCheck(() => h.Desktop.Keys.Add(0x12));
        h.Input.TouchWheelMessageRoutingCheck(0x20A, 1); h.Input.TouchWheelMessageRoutingCheck(0x20E, -40, shift: true);
        var events = h.Input.Drain();
        Require(h.Input.State.Touch && events.Count == 2 && events[0].Input.WheelDelta == 1 && events[1].Input.Kind == NavigationInputKind.HorizontalWheel
            && events[1].Input.WheelDelta == -40, "Direct messages disappeared after mouse navigation.");
        h.Input.SetTouchNavigation(false); h.Input.Drain(); h.Input.TouchWheelMessageRoutingCheck(0x20A, 120);
        Require(h.Input.Drain().Count == 0, "A queued direct message survived mode exit.");
    }
    private static void TouchWheelMode()
    {
        using var h = new Harness(desktop: false); h.Input.SetTouchNavigation(true); h.Input.SynchronizeRoutingCheck(); h.Input.Drain();
        for (var repeat = 0; repeat < 3; repeat++)
        {
            Require(!h.Input.MouseRoutingCheck(0x201, new(200, 200), before: () => h.Desktop.Keys.Add(1)), "Touch mode captured a click down.");
            Require(!h.Input.MouseRoutingCheck(0x200, new(250, 240)), "Touch mode captured app dragging.");
            Require(!h.Input.MouseRoutingCheck(0x202, new(250, 240), before: () => h.Desktop.Keys.Remove(1)), "Touch mode captured a click up.");
        }
        Require(!h.Input.MouseRoutingCheck(0x204, new(250, 240), before: () => h.Desktop.Keys.Add(2))
            && !h.Input.MouseRoutingCheck(0x205, new(250, 240), before: () => h.Desktop.Keys.Remove(2)), "A two-finger right tap became a canvas button gesture.");
        Require(h.Input.Drain().Count == 0 && h.Input.State.Touch, "Touch clicks queued navigation or exited the mode.");
        Require(!h.Input.MouseRoutingCheck(0x20A, new(250, 240), 1), "Unmodified touchpad scroll was captured.");
        Require(h.Input.MouseRoutingCheck(0x20A, new(250, 240), 1, () => h.Desktop.Keys.UnionWith([0x11, 0x12]))
            && h.Input.MouseRoutingCheck(0x20E, new(250, 240), -40, () => h.Desktop.Keys.Add(0x10)), "Touchpad axes escaped.");
        var inputs = h.Input.Drain();
        Require(inputs.Count == 2 && inputs[0].Input.WheelDelta == 1 && inputs[1].Input.WheelDelta == -40 && h.Input.State.Touch && h.Desktop.Clip is null, "Clicks became canvas gestures or precision was lost.");
    }
    private static void TouchBoundaries()
    {
        using var h = new Harness(desktop: false); h.Input.SetTouchNavigation(true); h.Input.SynchronizeRoutingCheck(); h.Input.Drain();
        Require(!h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120, () => h.Desktop.MenuActive = true), "Touch mode stole menu scrolling.");
        h.Input.SynchronizeRoutingCheck(() => h.Desktop.MenuActive = false);
        Require(!h.Input.KeyRoutingCheck(0x24) && !h.Input.KeyRoutingCheck(0x24, true), "Touch mode stole application Home.");
        Require(h.Input.KeyRoutingCheck(0x1B) && h.Input.KeyRoutingCheck(0x1B, true) && !h.Input.State.Touch, "Escape failed to leave touch.");
        h.Input.SetTouchNavigation(true); h.Input.SynchronizeRoutingCheck(); h.Crosshair();
        Require(h.Input.State.Crosshair && !h.Input.State.Touch, "Crosshair retained touch mode.");
        h.Input.SetTouchNavigation(false); h.Input.SynchronizeRoutingCheck(); Require(h.Input.State.Crosshair, "Closing old touch tools exited newer crosshair.");
        Require(h.Input.MouseRoutingCheck(0x201, h.Desktop.Pointer, before: () => h.Desktop.Keys.Add(1)), "Crosshair down was not captured.");
        h.Input.SetTouchNavigation(true);
        Require(h.Input.MouseRoutingCheck(0x202, h.Desktop.Pointer, before: () => h.Desktop.Keys.Remove(1)), "Switching to touch leaked a formerly captured release.");
        h.Input.SetTouchNavigation(true); h.Input.SetAvailable(false); h.Input.SynchronizeRoutingCheck();
        Require(!h.Input.State.Touch && !h.Input.State.Crosshair && h.Desktop.Clip is null && !h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120), "Pause retained touch capture.");
    }
    private static void CustomContextKeys()
    {
        using var h = new Harness();
        var keys = NavigationKeyBindings.Default with { Touch = new(7, 0x54), Home = new(3, 0x48), Back = new(3, 0x42) };
        Require(h.Input.TryChangeBindings(keys, out _), "Valid bindings were rejected.");
        h.Input.MouseRoutingCheck(0x200, h.Desktop.Pointer); h.Input.Drain();
        Require(!h.Input.KeyRoutingCheck(0x24) && !h.Input.KeyRoutingCheck(0x24, true), "The old Home key stayed captured.");
        h.Input.SynchronizeRoutingCheck(() => { h.Desktop.Keys.Add(0x11); h.Desktop.Keys.Add(0x12); });
        Require(h.Input.KeyRoutingCheck(0x48) && h.Input.KeyRoutingCheck(0x48, true) && h.Input.Drain().Single().Input.Kind == NavigationInputKind.Home, "Custom Home modifiers did not route.");
        Require(h.Input.KeyRoutingCheck(0x42) && h.Input.KeyRoutingCheck(0x42, true) && h.Input.Drain().Single().Input.Kind == NavigationInputKind.Back, "Custom Back did not route.");
        h.Input.SynchronizeRoutingCheck(() => h.Desktop.Keys.Clear());
        Require(!h.Input.KeyRoutingCheck(0x48) && !h.Input.KeyRoutingCheck(0x48, true), "Unmodified application key was captured.");
    }
    private static void ApplicationWheel()
    {
        using var h = new Harness(desktop: false);
        h.Input.SetApplicationWheelAvailable(true);
        var point = h.Desktop.Pointer;
        Require(!h.Input.MouseRoutingCheck(0x20A, point, 120), "Plain application wheel was captured.");
        Require(!h.Input.MouseRoutingCheck(0x20A, point, 120, () => h.Desktop.Keys.Add(0x11)), "Application Ctrl+wheel was captured.");
        Require(h.Input.MouseRoutingCheck(0x20A, point, 1, () => h.Desktop.Keys.Add(0x12)), "Canvas rejected a precision application chord.");
        var vertical = h.Input.Drain().Single().Input;
        Require(vertical.Kind == NavigationInputKind.Wheel && vertical.WheelDelta == 1 && !vertical.Shift && vertical.ScreenAnchor == point,
            "Application chord lost its precision, screen or vertical axis.");
        Require(h.Input.MouseRoutingCheck(0x20A, point, -120, () => h.Desktop.Keys.Add(0x10)), "Canvas rejected the horizontal chord.");
        var horizontal = h.Input.Drain().Single().Input;
        Require(horizontal.Kind == NavigationInputKind.Wheel && horizontal.WheelDelta == -120 && horizontal.Shift, "Shift did not switch application chord axes.");
        Require(!h.Input.MouseRoutingCheck(0x20A, point, 120, () => h.Desktop.MenuActive = true), "An open menu lost native wheel input.");
        h.Input.Configure(new(horizontalWheel: false)); h.Input.SynchronizeRoutingCheck(() => h.Desktop.MenuActive = false);
        Require(!h.Input.MouseRoutingCheck(0x20A, point, 120), "A disabled axis lost native wheel input.");
        h.Input.SetApplicationWheelAvailable(false);
        Require(!h.Input.MouseRoutingCheck(0x20A, point, 120, () => h.Desktop.Keys.Remove(0x10)), "Unavailable canvas lost native wheel input.");
        Require(h.Input.Drain().All(item => item.Input.Kind != NavigationInputKind.Wheel), "A rejected scroll reached the canvas.");
    }
    private static void MiddleCrosshair()
    {
        using var h = new Harness(desktop: false);
        var point = h.Desktop.Pointer;
        Require(!h.Input.MouseRoutingCheck(0x207, point) && !h.Input.MouseRoutingCheck(0x208, point), "Ordinary middle click was consumed.");
        Require(!h.Input.MouseRoutingCheck(0x207, point, before: () => h.Desktop.Keys.Add(0x12)), "Legacy Alt+middle was consumed.");
        Require(h.Input.MouseRoutingCheck(0x207, point, before: () => { h.Desktop.Keys.Remove(0x12); h.Desktop.Keys.Add(0x11); h.Desktop.Keys.Add(4); })
            && h.Input.State.Crosshair, "Ctrl+middle did not enter when the hook arrived after the button state.");
        Require(h.Input.MouseRoutingCheck(0x208, h.Desktop.Pointer, before: () => h.Desktop.Keys.Remove(4)), "Entry leaked a middle-button release.");
        h.Input.RelativeRoutingCheck(new(12, -7));
        var translation = h.Input.Drain().Single(item => item.Input.Kind == NavigationInputKind.CameraDelta).Input;
        Require(translation.ScreenAnchor == point, "Crosshair input lost the entry screen when the pointer was centered.");
        Require(h.Input.MouseRoutingCheck(0x207, h.Desktop.Pointer) && !h.Input.State.Crosshair && h.Desktop.Pointer == point
            && h.Input.MouseRoutingCheck(0x208, point), "Second Ctrl+middle did not restore the cursor or leaked its release.");
        Require(!h.Input.MouseRoutingCheck(0x207, point, before: () => h.Desktop.MenuActive = true), "The gesture was captured over an active menu.");
    }
    private static void ScopedCommands()
    {
        using var h = new Harness(desktop: false);
        var kinds = new[] { NavigationInputKind.PageLeft, NavigationInputKind.PageRight, NavigationInputKind.PageUp, NavigationInputKind.PageDown };
        foreach (var kind in kinds) Require(h.Input.CanvasHotkeyRoutingCheck(kind), "Page hotkey was not routed.");
        h.Input.CanvasHotkeyRoutingCheck(NavigationInputKind.CycleWindow, previous: true);
        h.Input.CanvasHotkeyRoutingCheck(NavigationInputKind.CycleWindow);
        var routed = h.Input.Drain().Select(packet => packet.Input).ToArray();
        Require(routed.Take(4).Select(action => action.Kind).SequenceEqual(kinds)
            && routed.All(action => action.ScreenAnchor == h.Desktop.Pointer)
            && routed[4].WheelDelta == 120 && routed[5].WheelDelta == -120, "Page direction, cycle direction or screen anchor changed.");
        h.Input.SetAvailable(false); h.Input.SynchronizeRoutingCheck();
        h.Input.CanvasHotkeyRoutingCheck(NavigationInputKind.PageLeft);
        Require(h.Input.Drain().All(item => item.Input.Kind != NavigationInputKind.PageLeft), "A paused shortcut reached the canvas.");
    }
    private static void ExplicitThrow()
    {
        using var h = new Harness(desktop: false);
        var origin = h.Desktop.Pointer;
        var identity = new BorderlessFlatWindow.Application.Discovery.NativeWindowIdentity(h.Desktop.Foreground, 42, 12345);
        h.Input.SetThrowTargets([identity]);
        h.Input.SynchronizeRoutingCheck(() => h.Desktop.Keys.UnionWith([0x11, 0x12]));
        void Down() => Require(h.Input.MouseRoutingCheck(0x201, origin, before: () => h.Desktop.Keys.Add(1)), "Eligible press went to the app before classification.");
        void Up(PointD at) => Require(h.Input.MouseRoutingCheck(0x202, at, before: () => h.Desktop.Keys.Remove(1)), "Withheld down leaked a physical up.");
        Down(); h.Input.MouseRoutingCheck(0x200, origin + new PointD(1, 1)); Up(origin);
        Require(h.Input.ShortThrowClicksForCheck() == 1 && h.Input.Drain().Count == 0, "A short click was duplicated or started a throw.");
        Down();
        var moved = new PointD(-450, 530);
        h.Input.MouseRoutingCheck(0x200, origin + new PointD(4, 0));
        h.Input.MouseRoutingCheck(0x200, moved);
        Up(moved);
        var events = h.Input.Drain().Select(packet => packet.Input).ToArray();
        Require(events.Select(action => action.Kind).SequenceEqual([NavigationInputKind.ThrowStart, NavigationInputKind.ThrowMove, NavigationInputKind.ThrowEnd])
            && events[0].Position == origin && events[1].Position == moved && events[2].Position == moved
            && events.All(action => action.ScreenAnchor == origin && action.TargetIdentity == identity), "Throw trajectory or identity changed.");
        Down(); h.Input.MouseRoutingCheck(0x200, moved);
        Require(h.Input.KeyRoutingCheck(0x1B) && h.Input.KeyRoutingCheck(0x1B, up: true), "Escape did not own and pair the cancellation.");
        Up(moved);
        var cancelled = h.Input.Drain().Select(eventPacket => eventPacket.Input.Kind).ToArray();
        Require(cancelled.Contains(NavigationInputKind.ThrowCancel) && !cancelled.Contains(NavigationInputKind.ThrowEnd)
            && h.Input.ShortThrowClicksForCheck() == 1, "Cancellation committed or replayed a second click.");
        Down(); h.Input.MouseRoutingCheck(0x200, moved);
        h.Input.SampleRoutingCheck(new(PointD.Zero, Buttons: 0x0002), () => h.Desktop.Keys.Remove(1));
        h.Input.TimerRoutingCheck(() => h.Desktop.TickCount += 150);
        Require(h.Input.Drain().Last().Input.Kind == NavigationInputKind.ThrowCancel
            && h.Input.MouseRoutingCheck(0x202, moved), "A missing hooked release stranded the fold or leaked a late up.");
        h.Input.SetThrowTargets([]);
        Require(!h.Input.MouseRoutingCheck(0x201, origin) && !h.Input.MouseRoutingCheck(0x202, origin), "An unowned app lost its click.");
    }
    private static void NoEdgeMotion()
    {
        using var h = new Harness();
        h.Input.RelativeRoutingCheck(new(100, 0), () => h.Desktop.Pointer = new(1919, 500));
        for (var i = 0; i < 65; i++) h.Input.RelativeRoutingCheck(new(1, 0), () => h.Desktop.TickCount += 20);
        Require(h.Input.Drain().All(item => item.Input.Kind != NavigationInputKind.CameraDelta), "Outer-edge movement still advanced the camera.");
    }
    private static void BufferedCrosshair()
    {
        using var h = new Harness(desktop: false);
        h.Crosshair();
        h.Input.Drain();
        for (var index = 0; index < 600; index++) h.Input.RelativeRoutingCheck(new(1, -2));
        h.Input.ToggleCrosshair();
        h.Input.SynchronizeRoutingCheck();
        var drained = h.Input.Drain().Select(packet => packet.Input).ToArray();
        Require(drained.Count(input => input.Kind == NavigationInputKind.CameraDelta) == 1
            && drained[0].Position == new PointD(600, -1200)
            && drained.Length == 2 && drained[1].Kind == NavigationInputKind.Exit
            && !h.Input.State.Crosshair, "High-rate pointer input overflowed, reordered, or dropped the exit boundary.");
    }

    private static void DeliveredWake()
    {
        var platform = new Platform(); var delivered = 0;
        using var input = new GlobalNavigationInput(() => Interlocked.Increment(ref delivered), null, null, platform);
        input.SetAvailable(true); input.SynchronizeRoutingCheck();
        var before = Volatile.Read(ref delivered);
        // The callback ran, but startup/recovery stopped the timer before Drain.
        input.AcknowledgeUiWake();
        for (var i = 0; i < 100; i++) input.Configure(new());
        input.SynchronizeRoutingCheck();
        Require(Volatile.Read(ref delivered) == before, "Acknowledging delivery expanded a raw-rate notification burst before Drain.");
        input.TimerRoutingCheck(() => platform.TickCount += 100);
        Require(Volatile.Read(ref delivered) > before, "A successful UI post stayed coalesced after its consumer timer stopped.");
        var retried = Volatile.Read(ref delivered);
        input.TimerRoutingCheck(); input.TimerRoutingCheck();
        Require(Volatile.Read(ref delivered) == retried, "Unacknowledged UI callbacks accumulated.");
        input.Drain(); input.TimerRoutingCheck();
        Require(!input.HasPendingUiNotification && Volatile.Read(ref delivered) == retried, "Drained state kept waking the UI.");
    }
    private static void SessionReentry()
    {
        using var h = new Harness();
        h.Input.Exit(); h.Input.SynchronizeRoutingCheck(); h.Input.Drain();
        Require(!h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120), "Explicit suspension immediately reentered.");
        h.Input.SetAvailable(false); h.Input.SetAvailable(true); h.Input.SynchronizeRoutingCheck(); h.Input.Drain();
        Require(h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120, () => h.Desktop.Keys.UnionWith([0x11, 0x12])), "A fresh session lost the explicit wheel chord.");
        Require(h.Input.Drain().Any(item => item.Input.Kind == NavigationInputKind.Wheel), "Fresh session input failed to reach its consumer.");
    }
    private static void IdleHealth()
    {
        foreach (var touch in new[] { false, true })
        {
            using var h = new Harness();
            if (touch) Require(h.Input.SetTouchNavigation(true), "Touch health fixture failed to enter.");
            else h.Input.MouseRoutingCheck(0x200, h.Desktop.Pointer);
            h.Input.Drain();
            for (var i = 0; i < 16; i++)
            {
                h.Input.TimerRoutingCheck(() => { h.Desktop.TickCount += 250; h.Input.Heartbeat(); });
                Require(h.Input.State.Available && h.Input.State.Active && !h.Input.HasPendingUiNotification, "Idle health timed out or generated repeated UI notifications.");
            }
            Require(h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120, () => h.Desktop.Keys.UnionWith([0x11, 0x12])), "First idle wheel was not captured.");
            Require(h.Input.Drain().Single().Input.Kind == NavigationInputKind.Wheel, "First idle wheel was lost.");
            h.Input.TimerRoutingCheck(() => h.Desktop.TickCount += 1801);
            Require(!h.Input.State.Available && !h.Input.State.Active && h.Input.Drain().Any(item => item.Input.Kind == NavigationInputKind.Fault), "Blocked UI did not release capture and fault.");
        }
    }
    private static void PrecisionWheel()
    {
        using var h = new Harness();
        Require(!h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 1, () => h.Desktop.Keys.Add(0x11)), "Ctrl-wheel was captured.");
        Require(h.Input.MouseRoutingCheck(0x20E, h.Desktop.Pointer, 1, () => h.Desktop.Keys.UnionWith([0x12, 0x10]))
            && h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, -1, () => h.Desktop.Keys.Remove(0x10)), "Precision pan leaked.");
        var pans = h.Input.Drain();
        Require(pans.Count == 2 && pans[0].Input.Kind == NavigationInputKind.HorizontalWheel && pans[0].Input.WheelDelta == 1
            && pans[1].Input.Kind == NavigationInputKind.Wheel && pans[1].Input.WheelDelta == -1, "Precision pan changed direction or magnitude.");
    }
    private sealed class Platform : INavigationInputPlatform
    {
        public long TickCount { get; set; } = 10000;
        public nint Foreground { get; set; } = 123;
        public bool MenuActive { get; set; }
        public bool Desktop = true;
        public HashSet<int> Keys = [];
        public PointD Pointer = new(200, 180);
        public PixelRect VirtualScreen => new(0, 0, 1920, 1080);
        public PixelRect PrimaryScreen => VirtualScreen;
        public PixelRect? Clip;
        public bool Down(int key) => Keys.Contains(key);
        public bool IsDesktop(PointD point) => Desktop;
        public bool GetPointer(out PointD point) { point = Pointer; return true; }
        public bool ReadClip(out PixelRect rectangle) { rectangle = Clip ?? VirtualScreen; return true; }
        public bool WriteClip(PixelRect? rectangle) { Clip = rectangle; return true; }
        public bool SetPointer(PointD point) { Pointer = point; return true; }
    }
    private sealed class Harness : IDisposable
    {
        internal readonly Platform Desktop = new();
        internal readonly GlobalNavigationInput Input;
        internal Harness(bool desktop = true)
        {
            Desktop.Desktop = desktop;
            Input = new(() => { }, null, null, Desktop);
            Input.SetApplicationWheelAvailable(true);
            Input.ConfigureScreens([Desktop.VirtualScreen]); Input.SetAvailable(true); Input.SynchronizeRoutingCheck(); Input.Drain();
        }
        internal void Crosshair() { Input.ToggleCrosshair(); Input.SynchronizeRoutingCheck(); Input.Drain(); }
        public void Dispose() => Input.Dispose();
    }
    private static void Desktop()
    {
        using var h = new Harness();
        Require(!h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120, () => h.Desktop.Keys.Add(0x11)), "Ctrl-wheel was intercepted on the desktop.");
        Require(h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120, () => h.Desktop.Keys.Add(0x12))
            && h.Input.Drain().Single().Input.Kind == NavigationInputKind.Wheel, "Desktop Ctrl+Alt-wheel did not reach the canvas.");
        h.Desktop.Keys.Remove(0x12);
        Require(!h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120, () => h.Desktop.Desktop = false) && h.Input.Drain().All(item => item.Input.Kind != NavigationInputKind.CycleWindow), "An application lost its Ctrl-wheel.");
        h.Input.SynchronizeRoutingCheck(() => { h.Desktop.Desktop = true; h.Desktop.Keys.Clear(); });
        Require(h.Input.KeyRoutingCheck(9) && h.Input.KeyRoutingCheck(9, true) && h.Input.Drain().Count(item => item.Input.Kind == NavigationInputKind.Overview) == 1, "Tab leaked or repeated.");
        h.Input.EndOverview(long.MaxValue); // Cannot close a different generation.
        h.Input.SetAvailable(false); h.Input.SynchronizeRoutingCheck(); h.Input.Drain();
        Require(!h.Input.KeyRoutingCheck(9) && !h.Input.KeyRoutingCheck(9, true) && !h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120), "Paused input remained captured.");
        h.Input.SetAvailable(true); h.Input.SynchronizeRoutingCheck();
        Require(h.Input.State.Available && h.Input.MouseRoutingCheck(0x20A, h.Desktop.Pointer, 120, () => h.Desktop.Keys.UnionWith([0x11, 0x12])), "Restart did not restore capture.");
    }
    private static void Chord()
    {
        foreach (var reverse in new[] { false, true })
        {
            using var h = new Harness(desktop: false);
            var first = reverse ? 2 : 1; var second = reverse ? 1 : 2;
            var down = reverse ? 0x204u : 0x201u; var other = reverse ? 0x201u : 0x204u;
            Require(h.Input.MouseRoutingCheck(down, h.Desktop.Pointer, before: () => { h.Desktop.Desktop = true; h.Desktop.Keys.Add(first); })
                && h.Input.MouseRoutingCheck(other, h.Desktop.Pointer, before: () => h.Desktop.Keys.Add(second)), "First down was mistaken for a foreign drag.");
            h.Input.MouseRoutingCheck(0x200, new(250, 210));
            Require(h.Input.MouseRoutingCheck(0x202, new(250, 210), before: () => h.Desktop.Keys.Remove(1))
                && h.Input.MouseRoutingCheck(0x205, new(250, 210), before: () => h.Desktop.Keys.Remove(2)), "Button releases escaped.");
            Require(h.Input.Drain().Any(item => item.Input.Kind == NavigationInputKind.Move), "Chord did not move the canvas.");
        }
    }
    private static void Crosshair()
    {
        using var h = new Harness(); h.Crosshair();
        Require(h.Input.State is { Crosshair: true, Touch: false, Active: true } && h.Desktop.Pointer == new PointD(960, 540), "Crosshair reused another navigation mode.");
        for (var i = 0; i < 20; i++)
        {
            h.Input.RelativeRoutingCheck(new(8, -5), () => h.Desktop.TickCount += 16);
            h.Input.MouseRoutingCheck(0x200, h.Desktop.Pointer);
        }
        Require(h.Input.Drain().Where(item => item.Input.Kind == NavigationInputKind.CameraDelta).Select(item => item.Input.Position).Aggregate(PointD.Zero, (sum, delta) => sum + delta) == new PointD(160, -100)
            && h.Input.State.Crosshair && h.Desktop.Pointer == new PointD(960, 540), "Relative movement stopped or moved the centered cursor.");
        Require(h.Input.MouseRoutingCheck(0x201, h.Desktop.Pointer, before: () => h.Desktop.Keys.Add(1)), "Crosshair click reached an underlying app.");
        h.Input.RelativeRoutingCheck(new(12, 3));
        Require(h.Input.MouseRoutingCheck(0x202, h.Desktop.Pointer, before: () => h.Desktop.Keys.Remove(1)) && h.Input.State.Crosshair
            && h.Input.Drain().Any(item => item.Input.Kind == NavigationInputKind.CameraDelta && item.Input.Position == new PointD(12, 3)), "Click exited or blocked relative movement.");
        foreach (var (down, up, button) in new[] { (0x204u, 0x205u, 0), (0x207u, 0x208u, 0), (0x20Bu, 0x20Cu, 1) })
            Require(h.Input.MouseRoutingCheck(down, h.Desktop.Pointer, button) && h.Input.MouseRoutingCheck(up, h.Desktop.Pointer, button) && h.Input.State.Crosshair,
                "A right/middle/auxiliary click escaped or exited crosshair.");
    }
    private static void HookLiveness()
    {
        var monitor = new InputHookLiveness(); monitor.Callback(1000);
        Require(!monitor.ObserveRawMovement(1500, true) && !monitor.ObserveRawMovement(1700, true)
            && !monitor.ObserveRawMovement(1900, true) && monitor.ObserveRawMovement(1950, true), "Hook loss was not bounded or fired too early.");
        monitor.Callback(2000);
        Require(!monitor.ObserveRawMovement(2650, true) && !monitor.ObserveRawMovement(2900, false)
            && !monitor.ObserveRawMovement(3000, true) && !monitor.ObserveRawMovement(3249, true)
            && monitor.ObserveRawMovement(3250, true), "A callback or unsafe boundary failed to reset hook-loss evidence.");
    }
    private static void MenuEntry()
    {
        foreach (var outcome in new[] { "close", "cancel", "pause", "timeout" })
        {
            using var h = new Harness(desktop: false);
            h.Input.SynchronizeRoutingCheck(() => h.Desktop.MenuActive = true);
            h.Input.ToggleCrosshair(afterMenu: true); h.Input.SynchronizeRoutingCheck();
            Require(!h.Input.State.Crosshair && h.Desktop.Clip is null, "Menu entry captured before menu closure.");
            if (outcome == "cancel") { h.Input.ToggleCrosshair(); h.Input.SynchronizeRoutingCheck(); }
            if (outcome == "pause") { h.Input.SetAvailable(false); h.Input.SynchronizeRoutingCheck(); }
            if (outcome == "timeout") h.Input.TimerRoutingCheck(() => h.Desktop.TickCount += 1300);
            h.Input.TimerRoutingCheck(() => h.Desktop.MenuActive = false);
            Require(h.Input.State.Crosshair == (outcome == "close") && (h.Desktop.Clip is not null) == (outcome == "close"), "Deferred menu request survived an invalid boundary: " + outcome);
        }
    }
    private static void StartupWake()
    {
        var platform = new Platform(); var uiReady = false; var delivered = 0;
        using var input = new GlobalNavigationInput(() =>
        {
            if (!Volatile.Read(ref uiReady)) throw new InvalidOperationException("Synthetic owner handle is not ready.");
            Interlocked.Increment(ref delivered);
        }, null, null, platform);
        input.ConfigureScreens([platform.VirtualScreen]); input.SetApplicationWheelAvailable(true);
        input.SetAvailable(true); input.SynchronizeRoutingCheck();
        Volatile.Write(ref uiReady, true);
        input.TimerRoutingCheck();
        Require(Volatile.Read(ref delivered) > 0, "Failed startup delivery was not retried while idle.");
        Require(input.MouseRoutingCheck(0x20A, platform.Pointer, 120, () => platform.Keys.UnionWith([0x11, 0x12])), "Worker did not accept startup wheel.");
        Require(Volatile.Read(ref delivered) > 0, "A failed initial wake stayed coalesced until an explicit Drain (as on settings close).");
        Require(input.Drain().Any(item => item.Input.Kind == NavigationInputKind.Wheel), "Initial settings were not usable before opening settings.");
    }
    private static void RemoteAbsolute()
    {
        using var h = new Harness(); h.Crosshair();
        h.Input.SampleRoutingCheck(new(new(10000, 20000), Absolute: true, Device: 44));
        h.Input.SampleRoutingCheck(new(PointD.Zero, Absolute: true, Device: 44, Buttons: 1));
        h.Input.SampleRoutingCheck(new(new(11000, 20500), Absolute: true, Device: 44), () => h.Desktop.TickCount += 16);
        var delta = h.Input.Drain().Where(item => item.Input.Kind == NavigationInputKind.CameraDelta).Single().Input.Position;
        Require(h.Input.State.Crosshair && h.Input.PointerSourceMessage.Contains("绝对") && Math.Abs(delta.X - 1000 * 1920 / 65535d) < .00001
            && Math.Abs(delta.Y - 500 * 1080 / 65535d) < .00001 && h.Desktop.Pointer == new PointD(960, 540), "Absolute remote input exited or changed scale/center.");
    }
    private static void RemoteLegacy()
    {
        using var h = new Harness(); var before = h.Desktop.Pointer; h.Crosshair();
        h.Input.RelativeRoutingCheck(new(1, 0)); h.Input.Drain();
        h.Input.MouseRoutingCheck(0x200, h.Desktop.Pointer, before: () => h.Desktop.TickCount += 700); h.Input.TimerRoutingCheck();
        Require(h.Input.State.Crosshair && h.Input.PointerSourceMessage.Contains("普通") && h.Desktop.Clip == h.Desktop.VirtualScreen, "Legacy remote movement exited instead of adapting its capture.");
        foreach (var position in new[] { new PointD(1100, 600), new(1110, 606), new(1110, 606), new(960, 540), new(1115, 610) })
            Require(h.Input.MouseRoutingCheck(0x200, position, before: () => h.Desktop.TickCount += 16), "Legacy movement escaped to the application.");
        var total = h.Input.Drain().Where(item => item.Input.Kind == NavigationInputKind.CameraDelta).Select(item => item.Input.Position).Aggregate(PointD.Zero, (sum, delta) => sum + delta);
        Require(total == new PointD(15, 10) && h.Input.State.Crosshair && h.Desktop.Pointer == new PointD(960, 540), "Legacy baseline, duplicate or center echo became camera movement.");
        h.Input.KeyRoutingCheck(0x1B); h.Input.KeyRoutingCheck(0x1B, true);
        Require(h.Desktop.Clip is null && h.Desktop.Pointer == before && !h.Input.State.Crosshair, "Legacy capture did not restore after Escape.");
    }
    private static void SourceHandover()
    {
        using var h = new Harness(); h.Crosshair();
        h.Input.SampleRoutingCheck(new(new(10000, 20000), Absolute: true, Device: 44));
        h.Input.RelativeRoutingCheck(new(50, 20));
        Require(h.Input.Drain().All(item => item.Input.Kind != NavigationInputKind.CameraDelta), "Source handover double-counted a sample.");
        h.Input.RelativeRoutingCheck(new(7, -2));
        Require(h.Input.Drain().Single(item => item.Input.Kind == NavigationInputKind.CameraDelta).Input.Position == new PointD(7, -2), "Relative motion did not resume after a handover.");
        h.Input.SampleRoutingCheck(new(new(60000, 50000), Absolute: true, VirtualDesktop: true, Device: 66));
        Require(h.Input.Drain().All(item => item.Input.Kind != NavigationInputKind.CameraDelta) && h.Input.State.Crosshair, "A different absolute source jumped or exited.");
    }
    private static void Exit()
    {
        using var h = new Harness(); var before = h.Desktop.Pointer; h.Crosshair();
        h.Input.MouseRoutingCheck(0x201, h.Desktop.Pointer, before: () => h.Desktop.Keys.Add(1));
        Require(h.Input.KeyRoutingCheck(0x1B) && h.Input.KeyRoutingCheck(0x1B, true) && !h.Input.State.Crosshair && h.Desktop.Clip is null && h.Desktop.Pointer == before
            && h.Input.LastExitReason.Contains("退出准星"), "Escape did not release cursor ownership or retain its cause.");
        Require(h.Input.MouseRoutingCheck(0x202, before, before: () => h.Desktop.Keys.Remove(1)), "A captured button release escaped after Escape.");
        h.Crosshair(); Require(h.Input.State.Crosshair, "Crosshair did not reenter.");
        h.Input.ToggleCrosshair(); h.Input.SynchronizeRoutingCheck();
        Require(!h.Input.State.Crosshair && h.Desktop.Clip is null && h.Desktop.Pointer == before, "Toggle did not release crosshair.");
        h.Input.MouseRoutingCheck(0x200, before); h.Input.SynchronizeRoutingCheck();
        Require(!h.Input.State.Crosshair && h.Desktop.Clip is null, "Desktop navigation inherited crosshair ownership.");
    }
    private static void Boundaries()
    {
        foreach (var reason in new[] { "pause", "focus", "menu", "external" })
        {
            using var h = new Harness(); var before = h.Desktop.Pointer; h.Crosshair();
            h.Input.RelativeRoutingCheck(new(1, 1)); h.Input.Drain();
            h.Input.TimerRoutingCheck(() =>
            {
                if (reason == "focus") h.Desktop.Foreground++;
                if (reason == "menu") h.Desktop.MenuActive = true;
            });
            if (reason == "pause") { h.Input.SetAvailable(false); h.Input.SynchronizeRoutingCheck(); }
            if (reason == "external")
                h.Input.RelativeRoutingCheck(new(1, 1), () => h.Desktop.Clip = new(50, 50, 100, 100));
            Require(!h.Input.State.Crosshair && (reason == "external" ? h.Desktop.Clip == new PixelRect(50, 50, 100, 100) : h.Desktop.Clip is null && h.Desktop.Pointer == before), "Boundary failed to safely release: " + reason);
        }
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
