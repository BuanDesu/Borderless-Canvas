using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Windows;

public sealed partial class GlobalNavigationInput
{
    private const nuint ThrowClickTag = 0x42465754;
    private sealed record ThrowPress(NativeWindowIdentity Window, nint Hit, nint Foreground, PointD Origin, int Width, int Height, CanvasMirror? Mirror)
    {
        internal PointD Last = Origin;
        internal long? ReleaseSeenAt;
        internal bool Started;
        internal bool Cancelled;
    }
    private IReadOnlyDictionary<nint, NativeWindowIdentity> throwTargets = new Dictionary<nint, NativeWindowIdentity>();
    private ThrowPress? throwPress, replayingThrowClick;
    private bool suppressLateThrowRelease;
    private bool replayThrowDownSeen, replayThrowDownAllowed;
    private bool HasActiveThrow => throwPress is { Started: true, Cancelled: false };
    private int routingShortThrowClicks;

    /// <summary>Publish the currently eligible real application windows before enabling throw input.</summary>
    public void SetThrowTargets(IEnumerable<NativeWindowIdentity> targets)
        => Volatile.Write(ref throwTargets, targets.Where(target => target.IsValid).GroupBy(target => target.Handle)
            .Where(group => group.Distinct().Count() == 1).ToDictionary(group => group.Key, group => group.First()));

    private bool ThrowChord => Down(0x11) && Down(0x12) && (HasActiveThrow || !Down(0x10) && !Down(0x5B) && !Down(0x5C));

    private bool CanRouteThrow => available && !overviewOpen && !crosshair && !touchEnabled
        && !gate.HasHeldButtons && !Down(2) && !Down(4) && !Down(5) && !Down(6) && !MenuActive()
        && InputTime - Volatile.Read(ref heartbeat) <= 1800 && (!nativeInput || NativeAllowsCanvasGesture());

    private bool RouteThrowHardware(nuint message, Point position)
    {
        if (message is not (0x200 or 0x201 or 0x202)) return false;
        if (suppressLateThrowRelease && message is 0x201 or 0x202)
        {
            suppressLateThrowRelease = false;
            if (message == 0x202) return true;
        }
        if (throwPress is null && message != 0x201) return false;
        if (message == 0x201 && throwPress is not null)
        {
            // A fresh physical down means the old release was missed while the hook was inactive.
            CancelThrow();
            throwPress = null;
        }
        var point = new PointD(position.X, position.Y);
        if (throwPress is { } press)
        {
            press.Last = point;
            var valid = ThrowChord && CanRouteThrow && ForegroundWindow == press.Foreground
                && Volatile.Read(ref throwTargets).TryGetValue(press.Window.Handle, out var target) && target == press.Window;
            if (!valid) CancelThrow();
            var crossed = Math.Abs(point.X - press.Origin.X) >= press.Width || Math.Abs(point.Y - press.Origin.Y) >= press.Height;
            if (valid && !press.Cancelled && !press.Started && crossed)
                press.Started = QueueThrow(press, NavigationInputKind.ThrowStart, press.Origin, passThroughWhenFull: true);
            if (message == 0x202)
            {
                throwPress = null;
                if (press is { Started: true, Cancelled: false }) QueueThrow(press, NavigationInputKind.ThrowEnd, point);
                else if (!press.Started && !crossed) ReplayShortThrowClick(press, position);
                return true;
            }
            if (!valid || press.Cancelled) return false;
            if (press.Started) QueueThrow(press, NavigationInputKind.ThrowMove, point);
            // Motion remains native so the system pointer can cross physical screens.
            return false;
        }
        if (message != 0x201 || !ThrowChord || !CanRouteThrow || Volatile.Read(ref applicationWheelAllowed) == 0
            || bufferedMirrorPress is not null) return false;
        var hit = nativeInput ? WindowFromPoint(position) : ForegroundWindow;
        var root = hit == 0 ? 0 : nativeInput ? GetAncestor(hit, 2) : hit;
        var surfaces = Volatile.Read(ref mirrorSurfaces);
        var mirror = surfaces.Windows.TryGetValue(root, out var projection) && projection.AllowsHandoff
            && Contains(projection.VisibleBounds, position) ? projection : null;
        var targetWindow = mirror?.Identity.Handle ?? root;
        if (!Volatile.Read(ref throwTargets).TryGetValue(targetWindow, out var identity) || mirror is not null && mirror.Identity != identity
            || nativeInput && (!IsWindowEnabled(targetWindow) || GetWindowThreadProcessId(targetWindow, out var process) == 0 || process != identity.ProcessId))
            return false;
        throwPress = new(identity, hit, ForegroundWindow, point, nativeInput ? Math.Max(1, GetSystemMetrics(68)) : 4,
            nativeInput ? Math.Max(1, GetSystemMetrics(69)) : 4, mirror);
        return true;
    }

    private bool QueueThrow(ThrowPress press, NavigationInputKind kind, PointD point, bool passThroughWhenFull = false)
        => Queue(new(kind, point, TargetWindow: press.Window.Handle, TargetIdentity: press.Window, TargetId: press.Mirror?.WindowId ?? default,
            ScreenAnchor: press.Origin), passThroughWhenFull);

    private void CancelThrow()
    {
        if (throwPress is not { Cancelled: false } press) return;
        press.Cancelled = true;
        if (press.Started) QueueThrow(press, NavigationInputKind.ThrowCancel, press.Last);
    }

    private void CheckThrow()
    {
        if (throwPress is not { } press) return;
        if (!ThrowChord || !CanRouteThrow || ForegroundWindow != press.Foreground
            || !Volatile.Read(ref throwTargets).TryGetValue(press.Window.Handle, out var target) || target != press.Window)
            CancelThrow();
        if (press.ReleaseSeenAt is not { } released || InputTime - released < 120) return;
        // Raw input is independent of the release hook. A missing hooked up cancels
        // the edit, while a late copy of that same up still belongs to the withheld down.
        CancelThrow();
        throwPress = null;
        suppressLateThrowRelease = true;
    }

    private void ObserveThrowRelease(RawPointerSample sample)
    {
        if ((sample.Buttons & 0x0002) != 0 && throwPress is { } press) press.ReleaseSeenAt ??= InputTime;
    }

    private void ReplayShortThrowClick(ThrowPress press, Point release)
    {
        if (!nativeInput) { routingShortThrowClicks++; return; }
        if (press.Mirror is { } mirror)
        {
            var surfaces = Volatile.Read(ref mirrorSurfaces);
            if (bufferedMirrorPress is not null || surfaces.Receiver == 0 || ForegroundWindow != press.Foreground
                || !surfaces.Windows.TryGetValue(press.Hit, out var current) || current != mirror) return;
            var click = new MirrorPress(++mirrorPressSequence, press.Hit, mirror, press.Origin, press.Foreground, false, PointerModifiers());
            var buffered = new BufferedMirrorPress(click, InputTime + 500) { Released = true };
            buffered.Tail.Add((release, 0x202));
            bufferedMirrorPress = buffered;
            Volatile.Write(ref postedMirrorPress, click);
            if (!PostMessage(surfaces.Receiver, MirrorPressMessage, unchecked((nuint)click.Token), 0)) CancelMirrorPress(click.Token);
            return;
        }
        Post(() =>
        {
            var origin = new Point { X = (int)press.Origin.X, Y = (int)press.Origin.Y };
            var screen = platform.VirtualScreen;
            if (!screen.IsValid || screen.Width > 65536 || screen.Height > 65536 || !GetPointer(out var current)
                || !Contains(screen, origin) || !Contains(screen, release) || !Contains(screen, current)
                || Down(1) || !IsThrowClickTarget(press, origin) || !NativeWindowIdentityGuard.IsCurrent(press.Window)) return;
            var up = ButtonInput(0x04, ThrowClickTag);
            var final = MoveInput(current, screen, tag: ThrowClickTag + 1);
            NativeInput[] inputs = [MoveInput(origin, screen, tag: ThrowClickTag), ButtonInput(0x02, ThrowClickTag),
                MoveInput(release, screen, tag: ThrowClickTag), up, final];
            replayingThrowClick = press; replayThrowDownSeen = replayThrowDownAllowed = false;
            var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeInput>());
            if (sent is 2 or 3) SendInput(1, [up], Marshal.SizeOf<NativeInput>());
            if (sent < inputs.Length) SendInput(1, [final], Marshal.SizeOf<NativeInput>());
        });
    }

    private bool RouteThrowClickReplay(nuint message, MouseInput input)
    {
        if (replayingThrowClick is not { } press) return true;
        if (input.Extra == ThrowClickTag + 1)
        {
            replayingThrowClick = null;
            return message != 0x200;
        }
        if (message == 0x200) return replayThrowDownSeen && !replayThrowDownAllowed;
        if (message == 0x202)
        {
            if (replayThrowDownAllowed) RememberPrimaryRelease(input.Point);
            return !replayThrowDownAllowed;
        }
        if (message != 0x201 || replayThrowDownSeen) return true;
        replayThrowDownSeen = true;
        replayThrowDownAllowed = IsThrowClickTarget(press, input.Point);
        if (replayThrowDownAllowed) RememberPrimaryPress(input.Point, press.Window.Handle);
        return !replayThrowDownAllowed;
    }

    private bool IsThrowClickTarget(ThrowPress press, Point point)
        => ForegroundWindow == press.Foreground && !MenuActive() && WindowFromPoint(point) == press.Hit
            && GetAncestor(press.Hit, 2) == press.Window.Handle && IsWindowEnabled(press.Window.Handle)
            && GetWindowThreadProcessId(press.Window.Handle, out var process) != 0 && process == press.Window.ProcessId;
}
