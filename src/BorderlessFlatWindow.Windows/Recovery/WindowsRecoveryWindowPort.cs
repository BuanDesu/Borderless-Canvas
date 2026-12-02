using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows.Interop;

namespace BorderlessFlatWindow.Windows.Recovery;

public sealed class WindowsRecoveryWindowPort : IRecoveryWindowPort
{
    private static readonly TimeSpan DpiPlacementQuietPeriod = TimeSpan.FromMilliseconds(80);
    private readonly WindowAdmissionPolicy policy;
    private readonly WindowsWindowObservationSource source = new();
    public WindowsRecoveryWindowPort() : this((uint)Environment.ProcessId) { }
    public WindowsRecoveryWindowPort(uint ownProcessId) => policy = new(ownProcessId);

    public OriginalWindowState Capture(NativeWindowIdentity identity)
    {
        CheckThread();
        var observation = source.ReadWindow(identity.Handle);
        var admission = policy.Evaluate(observation);
        if (observation.Identity != identity || !admission.IsAdmitted && admission.Reason != WindowExclusionReason.Minimized)
            throw new InvalidOperationException($"Window is no longer eligible for management: {admission.Reason}; identityMatches={observation.Identity == identity}.");
        using var pixels = new PhysicalPixelScope();
        var placement = ReadPlacement(identity.Handle);
        var bounds = observation.Bounds!.Value;
        var physical = new PixelRect(checked((int)bounds.Position.X), checked((int)bounds.Position.Y),
            checked((int)bounds.Right), checked((int)bounds.Bottom));
        if (observation.IsMinimized)
        {
            var monitor = NativeMethods.MonitorFromWindow(identity.Handle, 2);
            var info = new NativeMethods.NativeMonitorInfo { Size = (uint)Marshal.SizeOf<NativeMethods.NativeMonitorInfo>(), DeviceName = "" };
            if (monitor == 0 || !NativeMethods.GetMonitorInfo(monitor, ref info)) throw new InvalidOperationException("Cannot capture minimized normal bounds.");
            var x = info.WorkArea.Left - info.Bounds.Left; var y = info.WorkArea.Top - info.Bounds.Top;
            physical = new(checked(placement.Left + x), checked(placement.Top + y), checked(placement.Right + x), checked(placement.Bottom + y));
        }
        if (!placement.IsValid || ReadIdentity(identity.Handle) != identity)
            throw new InvalidOperationException("Cannot capture a stable original window state.");
        return new(placement, physical);
    }

    public SavedWindowRegion CaptureWindowRegion(RecoveryEntry entry, string markerName)
    {
        if (!Matches(entry, markerName)) throw new InvalidOperationException("Window ownership changed before region capture.");
        using var pixels = new PhysicalPixelScope();
        var region = NativeWindowRegion.Capture(entry.Identity.Handle);
        if (!Matches(entry, markerName)) throw new InvalidOperationException("Window ownership changed during region capture.");
        return region;
    }

    public bool RestoreWindowRegion(RecoveryEntry entry, string markerName)
    {
        if (entry.Original.Region is not { } region) return true;
        var window = entry.Identity.Handle;
        var width = entry.Original.PhysicalBounds.Width;
        bool StillOwned() => Matches(entry, markerName);
        return NativeWindowRegion.Apply(window, region, null, width, StillOwned)
            && NativeWindowRegion.Apply(window, region, null, width, StillOwned, allowMutation: false);
    }

    public void Mark(RecoveryEntry entry, string markerName)
    {
        CheckThread(); CheckMarkerName(markerName);
        if (!entry.Identity.IsValid || entry.Marker <= 0 || ReadIdentity(entry.Identity.Handle) != entry.Identity)
            throw new InvalidOperationException("Window changed before ownership registration.");
        if (NativeMethods.GetPropW(entry.Identity.Handle, markerName) != 0)
            throw new InvalidOperationException("Recovery marker is already in use.");
        if (!NativeMethods.SetPropW(entry.Identity.Handle, markerName, entry.Marker))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Cannot mark this window; it must not be moved.");
        if (!Matches(entry, markerName)) throw new InvalidOperationException("Window changed while setting recovery marker.");
    }

    public bool Matches(RecoveryEntry entry, string markerName)
    {
        CheckThread(); CheckMarkerName(markerName);
        return entry.Identity.IsValid && entry.Marker > 0 && ReadIdentity(entry.Identity.Handle) == entry.Identity
            && NativeMethods.GetPropW(entry.Identity.Handle, markerName) == entry.Marker;
    }

    public void RemoveMarker(RecoveryEntry entry, string markerName)
    {
        CheckThread(); CheckMarkerName(markerName);
        if (NativeMethods.GetPropW(entry.Identity.Handle, markerName) != entry.Marker) return;
        if (NativeMethods.RemovePropW(entry.Identity.Handle, markerName) != entry.Marker)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Cannot release recovery marker.");
    }

    public RecoveryResult Restore(RecoveryEntry entry, string markerName)
    {
        CheckThread(); CheckMarkerName(markerName);
        if (!entry.Armed || !entry.Original.Placement.IsValid)
            return new(entry.Id, RecoveryOutcome.Failed, "Entry has no durable movement authorization.");
        var guard = Verify(entry, markerName);
        if (guard is not null) return guard;
        using var pixels = new PhysicalPixelScope();
        var saved = entry.Original.Placement;
        var originalBounds = ToNative(entry.Original.PhysicalBounds);
        var originalMonitor = NativeMethods.MonitorFromRect(in originalBounds, 0);
        RecoveryPlacementTarget? fallback = null; nint fallbackMonitor = 0;
        NativeMethods.NativeMonitorInfo fallbackInfo = default;
        if (originalMonitor == 0)
        {
            fallbackMonitor = NativeMethods.MonitorFromRect(in originalBounds, 2);
            fallbackInfo = new() { Size = (uint)Marshal.SizeOf<NativeMethods.NativeMonitorInfo>(), DeviceName = "" };
            if (fallbackMonitor == 0 || !NativeMethods.GetMonitorInfo(fallbackMonitor, ref fallbackInfo))
                return new(entry.Id, RecoveryOutcome.Failed, "Original display is unavailable and current work area could not be verified; journal retained.");
            fallback = RecoveryPlacementFallback.Plan(entry.Original, ToPixels(fallbackInfo.Bounds), ToPixels(fallbackInfo.WorkArea));
            if (fallback is null) return new(entry.Id, RecoveryOutcome.Failed, "Original display is unavailable; a safe normal-state placement could not be planned. Journal retained.");
            saved = fallback.Placement;
        }
        var placement = new NativeMethods.NativeWindowPlacement
        {
            Length = (uint)Marshal.SizeOf<NativeMethods.NativeWindowPlacement>(), Flags = saved.Flags | 4,
            ShowCommand = saved.ShowCommand switch { 1 => 4u, 2 => 7u, _ => saved.ShowCommand },
            MinPosition = new() { X = saved.MinX, Y = saved.MinY }, MaxPosition = new() { X = saved.MaxX, Y = saved.MaxY },
            NormalPosition = new() { Left = saved.Left, Top = saved.Top, Right = saved.Right, Bottom = saved.Bottom }
        };
        var window = entry.Identity.Handle;
        var targetMonitor = fallback is null ? originalMonitor : fallbackMonitor;
        var targetBounds = fallback?.PhysicalBounds ?? entry.Original.PhysicalBounds;
        var startDpi = NativeMethods.GetDpiForWindow(window);
        var startMonitor = NativeMethods.MonitorFromWindow(window, 2); // Nearest when the canvas left the window offscreen.
        var hasCrossMonitorPlacement = saved.ShowCommand == 1 && startDpi != 0 && startMonitor != 0 && startMonitor != targetMonitor;
        var canRetryDpiResize = hasCrossMonitorPlacement;
        // Repeat immediately before the operation. No stale catalog is used for recovery.
        guard = Verify(entry, markerName);
        if (guard is not null) return guard;
        if (SubmitPlacement(entry, in placement) is { } submitFailure) return submitFailure;
        var timeout = Stopwatch.StartNew();
        TimeSpan? exactSince = null;
        TimeSpan? resizeSince = null;
        uint lastDpi = 0;
        PixelRect? lastResize = null;
        do
        {
            guard = Verify(entry, markerName);
            if (guard is not null) return guard;
            var current = ReadPlacement(window);
            var exact = (!entry.Original.VisibilityManaged || NativeMethods.IsWindowVisible(window))
                && SamePlacement(current, saved) && (fallback is { } adjusted
                ? VerifyFallbackDisplay(originalBounds, fallbackMonitor, fallbackInfo) && SamePhysicalBounds(window, adjusted.PhysicalBounds)
                : saved.ShowCommand != 1 || SamePhysicalBounds(window, entry.Original.PhysicalBounds));
            var elapsed = timeout.Elapsed;
            var dpi = hasCrossMonitorPlacement ? NativeMethods.GetDpiForWindow(window) : 0;
            if (dpi != lastDpi) { exactSince = null; lastResize = null; lastDpi = dpi; }
            if (exact) exactSince ??= elapsed;
            else exactSince = null;
            if (exact && (!hasCrossMonitorPlacement || dpi != 0)
                && (!(hasCrossMonitorPlacement || entry.Original.VisibilityManaged) || elapsed - exactSince >= DpiPlacementQuietPeriod))
            {
                if (!RestoreWindowRegion(entry, markerName))
                    return new(entry.Id, RecoveryOutcome.Failed, "Original window region could not be restored; journal retained.");
                guard = Verify(entry, markerName);
                if (guard is not null) return guard;
                if (entry.Original.VisibilityManaged && !NativeMethods.IsWindowVisible(window))
                    return new(entry.Id, RecoveryOutcome.Failed, "Window visibility changed during recovery; journal retained.");
                if (entry.Original.Region is not null && (!SamePlacement(ReadPlacement(window), saved)
                    || saved.ShowCommand == 1 && !SamePhysicalBounds(window, targetBounds)))
                    return new(entry.Id, RecoveryOutcome.Failed, "Window placement changed during region restoration; journal retained.");
                RemoveMarker(entry, markerName);
                return new(entry.Id, RecoveryOutcome.Restored, fallback is null ? "Original placement and show state verified."
                    : "Original display unavailable; nearest work-area placement, native dimensions and show state verified.");
            }
            // A per-monitor-aware app may apply the OS's suggested size while entering the target screen.
            // Reapply the durable placement once, after the window reaches that screen, DPI and position.
            var dpiResize = canRetryDpiResize && dpi != 0 && dpi != startDpi && current.ShowCommand == saved.ShowCommand
                && (fallback is null || VerifyFallbackDisplay(originalBounds, fallbackMonitor, fallbackInfo))
                ? ReadDpiResizedTarget(window, targetMonitor, targetBounds) : null;
            if (dpiResize != lastResize)
            { lastResize = dpiResize; resizeSince = dpiResize is not null ? elapsed : null; }
            if (dpiResize is not null && elapsed - resizeSince >= DpiPlacementQuietPeriod)
            {
                canRetryDpiResize = false;
                guard = Verify(entry, markerName);
                if (guard is not null) return guard;
                exactSince = null;
                if (SubmitPlacement(entry, in placement) is { } retryFailure) return retryFailure;
            }
            Thread.Sleep(10);
        } while (timeout.Elapsed < TimeSpan.FromMilliseconds(1200));
        return new(entry.Id, RecoveryOutcome.Failed, "Placement or physical bounds not confirmed within 1200ms; journal retained for retry.");
    }

    private static RecoveryResult? SubmitPlacement(RecoveryEntry entry, in NativeMethods.NativeWindowPlacement placement)
    {
        var window = entry.Identity.Handle;
        if (!NativeMethods.SetWindowPlacement(window, in placement))
            return new(entry.Id, RecoveryOutcome.Failed, $"SetWindowPlacement failed: {Marshal.GetLastPInvokeError()}.");
        // Always queue a restore, even when bounds already match: older asynchronous moves may still be pending.
        return NativeMethods.SendMessageTimeout(window, 0, 0, 0, 1 | 2 | 0x20, 150, out _) == 0
            ? new(entry.Id, RecoveryOutcome.Failed, "Target did not respond; a restore was queued and the journal is retained.") : null;
    }

    private static PixelRect? ReadDpiResizedTarget(nint window, nint targetMonitor, PixelRect target)
    {
        var targetRect = ToNative(target);
        return NativeMethods.MonitorFromWindow(window, 0) == targetMonitor
            && NativeMethods.MonitorFromRect(in targetRect, 0) == targetMonitor && NativeMethods.GetWindowRect(window, out var actual)
            && actual.Left == target.Left && actual.Top == target.Top && actual.Right > actual.Left && actual.Bottom > actual.Top
            && (actual.Right != target.Right || actual.Bottom != target.Bottom)
            ? ToPixels(actual) : null;
    }

    private static bool SamePlacement(SavedWindowPlacement current, SavedWindowPlacement saved) =>
        current.ShowCommand == saved.ShowCommand && current.Left == saved.Left && current.Top == saved.Top
        && current.Right == saved.Right && current.Bottom == saved.Bottom;

    private static bool SamePhysicalBounds(nint window, PixelRect expected) => NativeMethods.GetWindowRect(window, out var actual)
        && actual.Left == expected.Left && actual.Top == expected.Top && actual.Right == expected.Right && actual.Bottom == expected.Bottom;

    private static bool VerifyFallbackDisplay(NativeMethods.NativeRect original, nint monitor, NativeMethods.NativeMonitorInfo prior)
    {
        var current = new NativeMethods.NativeMonitorInfo { Size = (uint)Marshal.SizeOf<NativeMethods.NativeMonitorInfo>(), DeviceName = "" };
        return NativeMethods.MonitorFromRect(in original, 0) == 0 && NativeMethods.MonitorFromRect(in original, 2) == monitor
            && NativeMethods.GetMonitorInfo(monitor, ref current) && current.DeviceName == prior.DeviceName
            && ToPixels(current.Bounds) == ToPixels(prior.Bounds) && ToPixels(current.WorkArea) == ToPixels(prior.WorkArea);
    }
    private static PixelRect ToPixels(NativeMethods.NativeRect rect) => new(rect.Left, rect.Top, rect.Right, rect.Bottom);
    private static NativeMethods.NativeRect ToNative(PixelRect rect) => new() { Left = rect.Left, Top = rect.Top, Right = rect.Right, Bottom = rect.Bottom };

    private static RecoveryResult? Verify(RecoveryEntry entry, string markerName)
    {
        if (!NativeMethods.IsWindow(entry.Identity.Handle))
            return new(entry.Id, RecoveryOutcome.SkippedClosedOrReused, "Window closed; no operation.");
        NativeMethods.GetWindowThreadProcessId(entry.Identity.Handle, out var pid);
        if (pid != entry.Identity.ProcessId)
            return new(entry.Id, RecoveryOutcome.SkippedClosedOrReused, "HWND now belongs to a different process; no operation.");
        var current = ReadIdentity(entry.Identity.Handle);
        if (current is null) return new(entry.Id, RecoveryOutcome.Failed, "Process identity unavailable; no operation.");
        if (current != entry.Identity || NativeMethods.GetPropW(entry.Identity.Handle, markerName) != entry.Marker)
            return new(entry.Id, RecoveryOutcome.SkippedClosedOrReused, "Instance identity or ownership marker differs; no operation.");
        return null;
    }

    private static NativeWindowIdentity? ReadIdentity(nint window)
    {
        if (!NativeMethods.IsWindow(window)) return null;
        NativeMethods.GetWindowThreadProcessId(window, out var pid);
        var created = WindowsWindowObservationSource.ReadCreationTime(pid);
        NativeMethods.GetWindowThreadProcessId(window, out var finalPid);
        return created is > 0 && pid != 0 && pid == finalPid && NativeMethods.IsWindow(window)
            ? new(window, pid, created.Value) : null;
    }

    private static SavedWindowPlacement ReadPlacement(nint window)
    {
        var placement = new NativeMethods.NativeWindowPlacement { Length = (uint)Marshal.SizeOf<NativeMethods.NativeWindowPlacement>() };
        if (!NativeMethods.GetWindowPlacement(window, ref placement))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Cannot read WINDOWPLACEMENT.");
        return new(placement.Flags, placement.ShowCommand, placement.MinPosition.X, placement.MinPosition.Y,
            placement.MaxPosition.X, placement.MaxPosition.Y, placement.NormalPosition.Left, placement.NormalPosition.Top,
            placement.NormalPosition.Right, placement.NormalPosition.Bottom);
    }

    private static void CheckThread()
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("Window recovery requires an STA thread.");
    }
    private static void CheckMarkerName(string name)
    {
        const string prefix = "BorderlessFlatWindow.Recovery.";
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(name[prefix.Length..], "N", out _))
            throw new ArgumentException("Invalid recovery property name.", nameof(name));
    }
}
