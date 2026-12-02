using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Core.Canvas;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private static readonly TimeSpan DpiMoveQuietPeriod = TimeSpan.FromMilliseconds(60);

    private sealed class DpiMove(WindowDpi expectedDpi, uint sourceDisplayDpi, uint destinationDisplayDpi, SizeD sourceSize,
        IReadOnlySet<uint>? compatibleDpis = null)
    {
        internal readonly WindowDpi ExpectedDpi = expectedDpi;
        internal readonly uint SourceDisplayDpi = sourceDisplayDpi;
        internal readonly uint DestinationDisplayDpi = destinationDisplayDpi;
        internal readonly SizeD SourceSize = sourceSize;
        internal readonly IReadOnlySet<uint>? CompatibleDpis = compatibleDpis;
        internal PixelRect? Sample;
        internal WindowDpi? SampleDpi;
        internal DateTimeOffset SampledAt;
        internal bool Corrected;
    }

    /// <summary>Serialize the DPI handoff while normal within-display pans can still coalesce.</summary>
    public bool AwaitingMixedDpiMove => mixedDpiActive && managed.Values.Any(window => window.Deadline is not null && window.Crossing is not null);

    private WindowTranslation PrepareMove(Managed state, PixelRect target, WindowMotionKind kind = WindowMotionKind.Translation,
        PixelRect? source = null, PixelRect? dragOrigin = null)
    {
        if (mixedDpiActive)
        {
            var lastNative = state.Observed;
            var start = dragOrigin ?? lastNative;
            var origin = layout.MonitorFor(start);
            var destination = layout.MonitorFor(target);
            var priorAnchor = layout.MonitorAt(start.Left, start.Top) ?? origin;
            var nextAnchor = layout.MonitorAt(target.Left, target.Top);
            state.Crossing = null;
            var targetDpi = destination.EffectiveDpi!.Value;
            var sourceDpi = origin.EffectiveDpi!.Value;
            var intersectsOtherDpi = layout.Monitors.Any(monitor => monitor.EffectiveDpi != targetDpi
                && WindowPlacementPlanner.Intersects(target, monitor.Bounds));
            var perMonitorRisk = sourceDpi != targetDpi || intersectsOtherDpi || kind == WindowMotionKind.Layout;
            var fixedSourceDpi = priorAnchor.EffectiveDpi!.Value;
            var fixedDpiCrossing = nextAnchor is not null && fixedSourceDpi != nextAnchor.EffectiveDpi;
            if ((perMonitorRisk || fixedDpiCrossing) && motion.ReadWindowDpi(recovery!, state.RecoveryId) is { } dpi)
            {
                // With no OS drag in progress, the DPI reported by the HWND is the reliable
                // source even when its visible clip, top-left and largest intersection disagree.
                var effectiveSource = dragOrigin is null ? dpi.Value : sourceDpi;
                if (dpi.IsPerMonitor && (effectiveSource != targetDpi || intersectsOtherDpi))
                {
                    var candidates = layout.Monitors.Where(monitor => WindowPlacementPlanner.Intersects(target, monitor.Bounds))
                        .Select(monitor => monitor.EffectiveDpi!.Value).ToHashSet();
                    // Windows may keep the previous DPI while the HWND is entirely parked.
                    if (candidates.Count == 0) candidates.Add(dpi.Value);
                    candidates.Add(targetDpi);
                    state.Crossing = new(new(targetDpi, true), effectiveSource, targetDpi, start.Size, candidates);
                }
                else if (!dpi.IsPerMonitor && fixedDpiCrossing)
                    state.Crossing = new(dpi, fixedSourceDpi, nextAnchor!.EffectiveDpi!.Value, start.Size);
            }
        }
        return new(state.RecoveryId, target, kind, source);
    }

    private bool ObserveDpiMove(Managed state, PixelRect actual, DateTimeOffset now)
    {
        var crossing = state.Crossing!;
        var target = state.Desired!.Value;
        var sampled = motion.ReadWindowDpi(recovery!, state.RecoveryId);
        var acceptableDpi = sampled == crossing.ExpectedDpi || sampled is { IsPerMonitor: true } reported
            && crossing.CompatibleDpis?.Contains(reported.Value) == true;
        var placed = actual.Position == target.Position;
        var suggested = !placed && acceptableDpi && sampled is { IsPerMonitor: true } native
            && IsSuggestedDpiBounds(actual, target, crossing, native.Value);
        if (acceptableDpi && (placed || suggested))
        {
            if (crossing.Sample != actual || crossing.SampleDpi != sampled)
            { crossing.Sample = actual; crossing.SampleDpi = sampled; crossing.SampledAt = now; }
            if (now - crossing.SampledAt >= DpiMoveQuietPeriod)
            {
                if (actual == target) return true;
                if (!crossing.Corrected)
                {
                    if (!crossing.ExpectedDpi.IsPerMonitor && actual.Size != crossing.SourceSize
                        && !IsDpiScaledSize(actual.Size, target.Size, crossing.SourceDisplayDpi, crossing.DestinationDisplayDpi)
                        && !IsDpiScaledSize(actual.Size, crossing.SourceSize, crossing.SourceDisplayDpi, crossing.DestinationDisplayDpi))
                        return FailDpiMove(state, now, "跨屏平移中窗口尺寸变化与显示器缩放不符。");
                    var adjustment = new WindowTranslation(state.RecoveryId, target,
                        placed ? WindowMotionKind.DpiCorrection : WindowMotionKind.Layout, actual, sampled!.Value.Value);
                    var result = motion.RequestBatch(recovery!, [adjustment]);
                    if (!result.Accepted) return FailDpiMove(state, now, $"窗口拒绝恢复跨屏矩形：{result.Detail}");
                    crossing.Corrected = true;
                    crossing.Sample = null;
                }
            }
        }
        else
        {
            crossing.Sample = null;
            // During WM_DPICHANGED, the size and location may be observed in
            // separate messages. Accept an in-flight size only at a known origin.
            if (!placed && !state.Expected.Any(expected => expected.Position == actual.Position))
                return FailDpiMove(state, now, "跨屏过程中窗口出现在预期位置以外。");
        }

        if (now >= state.Deadline) return FailDpiMove(state, now, "跨屏位置和尺寸未在期限内稳定。");
        return false;
    }

    private bool FailDpiMove(Managed state, DateTimeOffset now, string reason)
    {
        if (TryRollbackPendingLayout(now, reason)) return false;
        if (!RecoverProjectionWindow(state, reason)) PauseInternal($"{reason} 已暂停恢复。");
        return false;
    }

    private static bool IsSuggestedDpiBounds(PixelRect actual, PixelRect target, DpiMove crossing, uint nativeDpi)
        => (IsDpiScaledSize(actual.Size, crossing.SourceSize, crossing.SourceDisplayDpi, nativeDpi)
            || IsDpiScaledSize(actual.Size, target.Size, crossing.SourceDisplayDpi, nativeDpi))
        && Math.Abs((long)actual.Left - target.Left) <= Math.Abs(actual.Width - target.Width) + 1L
        && Math.Abs((long)actual.Top - target.Top) <= Math.Abs(actual.Height - target.Height) + 1L;

    private static bool IsDpiScaledSize(SizeD actual, SizeD source, uint from, uint to)
    {
        // Integer Win32 rectangles can round each scaled dimension by a physical pixel.
        return Math.Abs(actual.Width * from - source.Width * to) <= from
            && Math.Abs(actual.Height * from - source.Height * to) <= from;
    }
}
