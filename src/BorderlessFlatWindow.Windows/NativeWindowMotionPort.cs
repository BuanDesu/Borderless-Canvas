using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows.Interop;

namespace BorderlessFlatWindow.Windows;

/// <summary>Preflight the group, then submit native deferred positions; outcomes still require observation.</summary>
public sealed partial class NativeWindowMotionPort : IWindowMotionPort
{
    private readonly RegisteredWindowMover validator = new();
    public MotionBatchResult RequestBatch(RecoverySession recovery, IReadOnlyList<WindowTranslation> translations)
    {
        if (translations.Select(item => item.RecoveryId).Distinct().Count() != translations.Count)
            return new(false, "Duplicate window in movement batch.");
        if (translations.Any(item => item.ExpectedSource is not null || item.Kind != WindowMotionKind.Translation || item.Region is not null))
            return RequestActiveBatch(recovery, translations);
        // A window can close/minimize after the catalog snapshot but before this
        // frame. Leave it for the scheduled observation; do not fail survivors.
        var active = translations.Where(item => !AwaitingObservation(recovery, item)).ToArray();
        var result = RequestActiveBatch(recovery, active);
        if (result.Accepted) return result;
        var remaining = active.Where(item => !AwaitingObservation(recovery, item)).ToArray();
        return remaining.Length < active.Length ? RequestActiveBatch(recovery, remaining) : result;
    }
    private static bool AwaitingObservation(RecoverySession recovery, WindowTranslation item)
    {
        var entry = recovery.Journal.Entries.FirstOrDefault(entry => entry.Id == item.RecoveryId);
        return entry is not null && (!NativeMethods.IsWindow(entry.Identity.Handle)
            || (!NativeMethods.IsWindowVisible(entry.Identity.Handle) || NativeMethods.IsIconic(entry.Identity.Handle)
                || NativeMethods.IsZoomed(entry.Identity.Handle)) && recovery.CanMove(item.RecoveryId));
    }
    private MotionBatchResult RequestActiveBatch(RecoverySession recovery, IReadOnlyList<WindowTranslation> translations)
    {
        if (translations.Count == 0) return new(true, "No movable targets; await lifecycle observation.");
        foreach (var item in translations)
        {
            var reason = validator.Validate(recovery, item);
            if (reason is not null) return new(false, reason, item.RecoveryId);
        }
        foreach (var item in translations)
        {
            if (item.Region?.Clip is not { } clip) continue;
            var entry = recovery.CaptureWindowRegion(item.RecoveryId); // Durable before the first native write.
            var window = entry.Identity.Handle;
            using var regionPixels = new PhysicalPixelScope();
            if (!NativeMethods.GetWindowRect(window, out var source) || source.Right <= source.Left)
                return new(false, "Native bounds unavailable before applying the window region.");
            if (item.RegionOnly && (source.Left != item.Target.Left || source.Top != item.Target.Top
                || source.Right != item.Target.Right || source.Bottom != item.Target.Bottom))
                return new(false, "The stationary source moved before its region could be applied.");
            var width = source.Right - source.Left;
            var initial = item.Region.PreviousClip is { } previous ? ClipIntersection(previous, clip) : clip;
            bool OwnsSource() => recovery.CanMove(item.RecoveryId)
                && (!item.RegionOnly || NativeMethods.GetWindowRect(window, out var current)
                    && current.Left == source.Left && current.Top == source.Top && current.Right == source.Right && current.Bottom == source.Bottom);
            if (!NativeWindowRegion.Apply(window, entry.Original.Region!, initial, width, OwnsSource,
                empty: initial is null || width != item.Target.Width))
                return new(false, "The initial window region could not be applied.");
        }
        if (translations.Any(item => item.RegionOnly))
        {
            translations = translations.Where(item => !item.RegionOnly).ToArray();
            if (translations.Count == 0) return new(true, "Region request submitted without changing the native rectangle.");
        }
        var handles = recovery.Journal.Entries.ToDictionary(entry => entry.Id, entry => entry.Identity.Handle);
        if (translations.Any(item => NativeMethods.GetWindowThreadProcessId(handles[item.RecoveryId], out _) != NativeMethods.GetCurrentThreadId()))
        {
            // DeferWindowPos rejects ASYNCWINDOWPOS. Other threads must use documented nonblocking SetWindowPos requests.
            foreach (var item in translations)
            {
                var receipt = validator.RequestMove(recovery, item);
                if (!receipt.Accepted) return new(false, receipt.Detail);
            }
            return new(true, "Asynchronous cross-thread movement batch submitted.");
        }
        using var pixels = new PhysicalPixelScope();
        var batch = NativeMethods.BeginDeferWindowPos(translations.Count);
        if (batch == 0) return new(false, $"BeginDeferWindowPos failed: {Marshal.GetLastPInvokeError()}.");
        foreach (var item in translations)
        {
            var (width, height, flags) = RegisteredWindowMover.PositionArguments(item);
            batch = NativeMethods.DeferWindowPos(batch, handles[item.RecoveryId], 0, item.Target.Left, item.Target.Top,
                width, height, flags);
            if (batch == 0) return new(false, $"DeferWindowPos failed: {Marshal.GetLastPInvokeError()}.");
        }
        return NativeMethods.EndDeferWindowPos(batch) ? new(true, "Native movement batch submitted.")
            : new(false, $"EndDeferWindowPos failed: {Marshal.GetLastPInvokeError()}.");
    }

    public PixelRect? ReadOwnedBounds(RecoverySession recovery, Guid id)
    {
        if (!recovery.CanMove(id)) return null;
        var handle = recovery.Journal.Entries.Single(entry => entry.Id == id).Identity.Handle;
        using var pixels = new PhysicalPixelScope();
        return NativeMethods.GetWindowRect(handle, out var r) && r.Right > r.Left && r.Bottom > r.Top
            ? new(r.Left, r.Top, r.Right, r.Bottom) : null;
    }

    public bool SetDragRegion(RecoverySession recovery, Guid id, PixelRect actual, PixelRect? clip)
    {
        var entry = recovery.CaptureWindowRegion(id);
        return NativeWindowRegion.Apply(entry.Identity.Handle, entry.Original.Region!, clip, actual.Width,
            () => ReadOwnedBounds(recovery, id) == actual, empty: clip is { IsValid: false });
    }

    public bool ConfirmWindowRegion(RecoverySession recovery, Guid recoveryId, PixelRect target, PixelRect? clip, bool allowCorrection)
    {
        var entry = recovery.Journal.Entries.FirstOrDefault(item => item.Id == recoveryId);
        if (entry?.Original.Region is not { } region) return clip is null;
        var window = entry.Identity.Handle;
        using var pixels = new PhysicalPixelScope();
        bool OwnsTarget() => recovery.CanMove(recoveryId) && NativeMethods.GetWindowRect(window, out var actual)
            && actual.Left == target.Left && actual.Top == target.Top && actual.Right == target.Right && actual.Bottom == target.Bottom;
        var empty = clip is { IsValid: false };
        if (NativeWindowRegion.Apply(window, region, clip, target.Width, OwnsTarget, allowMutation: false, empty: empty)) return true;
        if (allowCorrection) NativeWindowRegion.Apply(window, region, clip, target.Width, OwnsTarget, empty: empty);
        return false;
    }

    private static PixelRect? ClipIntersection(PixelRect a, PixelRect b)
    {
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        return left < right && top < bottom ? new PixelRect(left, top, right, bottom) : null;
    }
    public bool RequestActivation(RecoverySession recovery, Guid recoveryId)
    {
        if (!recovery.CanMove(recoveryId)) return false;
        var window = recovery.Journal.Entries.Single(entry => entry.Id == recoveryId).Identity.Handle;
        return NativeMethods.SetForegroundWindow(window) && NativeMethods.GetForegroundWindow() == window;
    }
    public bool RequestRestore(RecoverySession recovery, Guid recoveryId)
    {
        if (!recovery.CanMove(recoveryId)) return false;
        var entry = recovery.Journal.Entries.Single(e => e.Id == recoveryId);
        var window = entry.Identity.Handle;
        if (!NativeWindowIdentityGuard.IsCurrent(entry.Identity) || !NativeMethods.IsWindowVisible(window)
            || !NativeMethods.IsIconic(window) || NativeMethods.IsZoomed(window) || (NativeMethods.GetWindowStyle(window, -20).ToInt64() & 8) != 0) return false;
        return recovery.CanMove(recoveryId) && NativeMethods.ShowWindowAsync(window, 4); // SW_SHOWNOACTIVATE
    }

    public WindowDpi? ReadWindowDpi(RecoverySession recovery, Guid recoveryId)
    {
        if (!recovery.CanMove(recoveryId)) return null;
        var window = recovery.Journal.Entries.Single(entry => entry.Id == recoveryId).Identity.Handle;
        var context = NativeMethods.GetWindowDpiAwarenessContext(window);
        var awareness = NativeMethods.GetAwarenessFromDpiAwarenessContext(context);
        if (awareness is < 0 or > 2) return null;
        var dpi = NativeMethods.GetDpiForWindow(window);
        return dpi != 0 && recovery.CanMove(recoveryId) ? new(dpi, awareness == 2) : null; // DPI_AWARENESS_PER_MONITOR_AWARE
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(nint window, int command);
}
