using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Windows;

public sealed partial class GlobalNavigationInput
{
    private const nuint MirrorClickTag = 0x4246574D;
    public const int MirrorPressMessage = 0x8457;
    public sealed record MirrorPress(nint Token, nint Surface, CanvasMirror Projection, PointD Origin, nint Foreground, bool Right, int Modifiers);
    private sealed class BufferedMirrorPress(MirrorPress press, long deadline)
    {
        internal readonly MirrorPress Press = press;
        internal readonly long Deadline = deadline;
        internal readonly List<(Point Point, uint Message)> Tail = [];
        internal bool Released, Cancelled;
    }
    private sealed record MirrorSurfaces(nint Receiver, IReadOnlyDictionary<nint, CanvasMirror> Windows);
    private MirrorSurfaces mirrorSurfaces = new(0, new Dictionary<nint, CanvasMirror>());
    private MirrorPress? postedMirrorPress;
    private BufferedMirrorPress? bufferedMirrorPress;
    private nint mirrorPressSequence;
    private MirrorPress? queuedMirrorClick;
    private bool mirrorDownSeen;
    private bool mirrorDownPassed;
    private PrimaryPress? lastPrimaryPress;
    private PrimaryRelease? lastPrimaryRelease;
    private sealed record PrimaryPress(nint Window, PointD Pointer, long CapturedAt);
    private sealed record PrimaryRelease(nint Window, PointD Pointer, long CapturedAt);

    public void SetMirrorSurfaces(nint receiver, IReadOnlyDictionary<nint, CanvasMirror> surfaces)
        => Volatile.Write(ref mirrorSurfaces, new(receiver, surfaces));

    private bool IsCanvasMirrorAt(Point pointer)
    {
        var surfaces = Volatile.Read(ref mirrorSurfaces);
        return surfaces.Windows.Count > 0 && surfaces.Windows.TryGetValue(WindowFromPoint(pointer), out var projection)
            && Contains(projection.VisibleBounds, pointer);
    }

    public MirrorPress? ReadMirrorPress(nint token)
        => Volatile.Read(ref postedMirrorPress) is { } press && press.Token == token ? press : null;

    private bool RouteMirrorHardware(nuint message, MouseInput input)
    {
        if (bufferedMirrorPress is { Released: true } done && (done.Cancelled || InputTime > done.Deadline))
            CancelMirrorPress(done.Press.Token);
        if (bufferedMirrorPress is { } active)
        {
            if (InputTime > active.Deadline || !available || overviewOpen || crosshair || touchEnabled
                || ForegroundWindow != active.Press.Foreground || PointerModifiers() != active.Press.Modifiers)
                active.Cancelled = true;
            if (active.Cancelled) Volatile.Write(ref postedMirrorPress, null);
            if (message == (active.Press.Right ? 0x205u : 0x202u) && !active.Released)
            {
                active.Released = true;
                if (!active.Cancelled) active.Tail.Add((input.Point, (uint)message));
                else bufferedMirrorPress = null;
                return true;
            }
            if (message == 0x200 && !active.Cancelled && !active.Released)
            {
                // Reserve one slot for release and retain the most recent motion.
                if (active.Tail.Count == 32) active.Tail[^1] = (input.Point, 0x200);
                else active.Tail.Add((input.Point, 0x200));
            }
            if (message is 0x201 or 0x204 or 0x207 or 0x20B)
            {
                active.Cancelled = true;
                Volatile.Write(ref postedMirrorPress, null);
                if (active.Released) bufferedMirrorPress = null;
            }
            return false;
        }
        if (message is not (0x201 or 0x204) || !available || overviewOpen || crosshair || touchEnabled || gate.HasHeldButtons
            || Down(4) || Down(5) || Down(6)) return false;
        var surfaces = Volatile.Read(ref mirrorSurfaces);
        if (surfaces.Receiver == 0 || surfaces.Windows.Count == 0) return false;
        var hit = WindowFromPoint(input.Point);
        if (hit == 0 || !surfaces.Windows.TryGetValue(hit, out var projection) || !projection.AllowsHandoff
            || !Contains(projection.VisibleBounds, input.Point) || !NativeAllowsCanvasGesture()
            || Down(message == 0x201 ? 2 : 1)) return false;
        var press = new MirrorPress(++mirrorPressSequence, hit, projection, new(input.Point.X, input.Point.Y),
            ForegroundWindow, message == 0x204, PointerModifiers());
        bufferedMirrorPress = new(press, InputTime + 500);
        Volatile.Write(ref postedMirrorPress, press);
        if (PostMessage(surfaces.Receiver, MirrorPressMessage, unchecked((nuint)press.Token), 0)) return true;
        bufferedMirrorPress = null;
        Volatile.Write(ref postedMirrorPress, null);
        return false;
    }

    private static bool Contains(PixelRect bounds, Point point)
        => point.X >= bounds.Left && point.X < bounds.Right && point.Y >= bounds.Top && point.Y < bounds.Bottom;

    private int PointerModifiers() => (Down(0x10) ? 1 : 0) | (Down(0x11) ? 2 : 0) | (Down(0x12) ? 4 : 0)
        | (Down(0x5B) || Down(0x5C) ? 8 : 0);

    public PointD? PrimaryPressAt(nint window, long began)
    {
        var press = Volatile.Read(ref lastPrimaryPress);
        return press is not null && press.Window == window && began - press.CapturedAt is >= -20 and <= 5000
            ? press.Pointer : null;
    }

    public (PointD Pointer, long Time)? PrimaryReleaseAt(nint window, long ended)
    {
        var release = Volatile.Read(ref lastPrimaryRelease);
        if (release is null || release.Window != window) return null;
        // WinEvent delivery and the mouse hook run on different threads.
        return ended - release.CapturedAt is >= -20 and <= 500 ? (release.Pointer, release.CapturedAt) : null;
    }

    private void RememberPrimaryPress(Point point, nint root = 0)
    {
        if (!nativeInput) return;
        if (root == 0)
        {
            var hit = WindowFromPoint(point);
            if (hit != 0) root = GetAncestor(hit, 2);
        }
        Volatile.Write(ref lastPrimaryPress, root != 0 ? new(root, new(point.X, point.Y), Environment.TickCount64) : null);
    }

    private void RememberPrimaryRelease(Point point)
    {
        var press = Volatile.Read(ref lastPrimaryPress);
        if (press is not null)
            Volatile.Write(ref lastPrimaryRelease, new(press.Window, new(point.X, point.Y), Environment.TickCount64));
    }

    public static bool CanTransferPointerWindow() => NativeAllowsCanvasGesture()
        && (GetAsyncKeyState(1) & 0x8000) == 0 && (GetAsyncKeyState(2) & 0x8000) == 0
        && (GetAsyncKeyState(4) & 0x8000) == 0 && (GetAsyncKeyState(5) & 0x8000) == 0 && (GetAsyncKeyState(6) & 0x8000) == 0;

    public static bool IsPointerOver(nint window, PointD pointer)
    {
        var hit = WindowFromPoint(new Point { X = checked((int)pointer.X), Y = checked((int)pointer.Y) });
        return hit != 0 && GetAncestor(hit, 2) == window;
    }

    public void CompleteMirrorPress(nint token)
        => Post(() =>
        {
            if (bufferedMirrorPress is not { } captured || captured.Press.Token != token) return;
            var press = captured.Press;
            var atOrigin = new Point { X = (int)press.Origin.X, Y = (int)press.Origin.Y };
            if (captured.Cancelled || InputTime > captured.Deadline || !available || overviewOpen || crosshair || touchEnabled
                || !NativeAllowsCanvasGesture() || !GetPointer(out var current)
                || !MirrorTargetIsCurrent(press, atOrigin) || !NativeWindowIdentityGuard.IsCurrent(press.Projection.Identity))
            {
                CancelMirrorPress(token);
                return;
            }
            var desktop = platform.VirtualScreen;
            if (!desktop.IsValid || desktop.Width > 65536 || desktop.Height > 65536
                || !Contains(desktop, atOrigin) || !Contains(desktop, current)
                || captured.Tail.Any(sample => !Contains(desktop, sample.Point)))
            { CancelMirrorPress(token); return; }
            var up = ButtonInput(press.Right ? 0x10u : 0x04u);
            var inputs = new List<NativeInput> { MoveInput(atOrigin, desktop), ButtonInput(press.Right ? 0x08u : 0x02u) };
            foreach (var (point, message) in captured.Tail)
            {
                inputs.Add(MoveInput(point, desktop));
                if (message != 0x200) inputs.Add(up);
            }
            inputs.Add(MoveInput(current, desktop, finish: true));
            queuedMirrorClick = press;
            mirrorDownSeen = false;
            mirrorDownPassed = false;
            bufferedMirrorPress = null;
            Volatile.Write(ref postedMirrorPress, null);
            var sent = SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<NativeInput>());
            if (sent != inputs.Count && sent >= 2 && (!captured.Released || sent < inputs.Count - 1))
                SendInput(1, [up], Marshal.SizeOf<NativeInput>());
            if (sent != inputs.Count) SendInput(1, [MoveInput(current, desktop, finish: true)], Marshal.SizeOf<NativeInput>());
        });

    public void AbandonMirrorPress(nint token) => Post(() => CancelMirrorPress(token));

    private void CancelMirrorPress(nint token)
    {
        if (bufferedMirrorPress is not { } captured || captured.Press.Token != token) return;
        captured.Cancelled = true;
        Volatile.Write(ref postedMirrorPress, null);
        if (captured.Released) bufferedMirrorPress = null;
    }

    private static NativeInput ButtonInput(uint flags, nuint tag = MirrorClickTag) => new() { Mouse = new() { Flags = flags, Extra = tag } };

    private static NativeInput MoveInput(Point point, PixelRect desktop, bool finish = false, nuint? tag = null) => new()
    {
        Mouse = new()
        {
            X = (int)(((2L * Math.Clamp(point.X - (long)desktop.Left, 0, desktop.Width - 1) + 1) * 65536) / (2L * desktop.Width)),
            Y = (int)(((2L * Math.Clamp(point.Y - (long)desktop.Top, 0, desktop.Height - 1) + 1) * 65536) / (2L * desktop.Height)),
            Flags = 0xE001, // ABSOLUTE | VIRTUALDESK | MOVE_NOCOALESCE | MOVE
            Extra = tag ?? (finish ? MirrorClickEndTag : MirrorClickTag)
        }
    };

    private const nuint MirrorClickEndTag = MirrorClickTag + 1;
    private bool RouteMirrorReplay(nuint message, Point physical, bool finish)
    {
        if (queuedMirrorClick is not { } click) return true;
        if (finish)
        {
            queuedMirrorClick = null;
            return message != 0x200;
        }
        if (message == 0x200) return mirrorDownSeen && !mirrorDownPassed;
        if (message == (click.Right ? 0x205u : 0x202u))
        {
            if (mirrorDownPassed && !click.Right) RememberPrimaryRelease(physical);
            return !mirrorDownPassed;
        }
        if (message != (click.Right ? 0x204u : 0x201u) || mirrorDownSeen) return true;
        mirrorDownSeen = true;
        mirrorDownPassed = available && !overviewOpen && !crosshair && !touchEnabled && !MenuActive()
            && MirrorTargetIsCurrent(click, physical);
        if (mirrorDownPassed && !click.Right) RememberPrimaryPress(physical, click.Projection.Identity.Handle);
        return !mirrorDownPassed;
    }

    private bool MirrorTargetIsCurrent(MirrorPress click, Point physical)
    {
        if (ForegroundWindow != click.Foreground || click.Origin != new PointD(physical.X, physical.Y)
            || PointerModifiers() != click.Modifiers) return false;
        var identity = click.Projection.Identity;
        var hit = WindowFromPoint(physical);
        var root = hit == 0 ? 0 : GetAncestor(hit, 2);
        return root == identity.Handle && IsWindowEnabled(root)
            && GetWindowThreadProcessId(root, out var process) != 0 && process == identity.ProcessId;
    }
}
