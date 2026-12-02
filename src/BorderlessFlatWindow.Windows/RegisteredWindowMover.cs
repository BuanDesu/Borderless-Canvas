using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows.Interop;

namespace BorderlessFlatWindow.Windows;

public sealed record WindowMoveReceipt(bool Accepted, PixelRect? ObservedBounds, string Detail);

/// <summary>Accepts only IDs from a live recovery session. A queued request is not a verified placement.</summary>
public sealed class RegisteredWindowMover
{
    internal string? Validate(RecoverySession session, WindowTranslation move)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("Window movement requires an STA thread.");
        if (!Enum.IsDefined(move.Kind) || !WindowPlacementPlanner.WithinBudget(move.Target)) return "Invalid movement kind or geometry.";
        if (move.RegionOnly && (move.Kind != WindowMotionKind.Translation || move.Region is null || move.ExpectedSource != move.Target))
            return "A region-only operation requires an exact stationary source.";
        if (move.Region?.Clip is { } clip && (!clip.IsValid || clip.Left < 0 || clip.Top < 0
            || clip.Right > move.Target.Width || clip.Bottom > move.Target.Height))
            return "The window region is outside the target rectangle.";
        var entry = session.Journal.Entries.FirstOrDefault(item => item.Id == move.RecoveryId);
        if (entry is null || !session.CanMove(move.RecoveryId)) return "No current durable ownership.";
        var window = entry.Identity.Handle;
        using var pixels = new PhysicalPixelScope();
        Marshal.SetLastPInvokeError(0);
        var extendedStyle = NativeMethods.GetWindowStyle(window, -20).ToInt64();
        if (extendedStyle == 0 && Marshal.GetLastPInvokeError() != 0) return "Window style unavailable.";
        if (!NativeMethods.IsWindowVisible(window) || NativeMethods.IsIconic(window) || NativeMethods.IsZoomed(window)
            || NativeMethods.GetAncestor(window, 2) != window || (extendedStyle & 8) != 0)
            return "Only restored, visible, non-topmost top-level windows can be moved.";
        if (!NativeMethods.GetWindowRect(window, out var current)) return "Physical bounds unavailable.";
        if (move.Kind != WindowMotionKind.Translation && move.ExpectedSource is null
            || move.ExpectedSource is { } source && (current.Left != source.Left || current.Top != source.Top
                || current.Right != source.Right || current.Bottom != source.Bottom))
            return "Native bounds changed since the layout was checked.";
        if (move.Kind == WindowMotionKind.Translation && ((long)current.Right - current.Left != move.Target.Width || (long)current.Bottom - current.Top != move.Target.Height))
            return "Native size changed; movement must be reconciled before continuing.";
        if (move.ExpectedDpi is { } dpi && (dpi == 0 || NativeMethods.GetDpiForWindow(window) != dpi)
            || move.Kind == WindowMotionKind.DpiCorrection && (move.ExpectedDpi is null || current.Left != move.Target.Left || current.Top != move.Target.Top))
            return "DPI or position changed before restoring the requested dimensions.";
        if (!session.CanMove(move.RecoveryId)) return "Window ownership changed before positioning.";
        return null;
    }

    public WindowMoveReceipt RequestMove(RecoverySession session, Guid entryId, PixelRect target)
        => RequestMove(session, new(entryId, target));

    internal WindowMoveReceipt RequestMove(RecoverySession session, WindowTranslation move)
    {
        var error = Validate(session, move);
        if (error is not null) return new(false, null, error);
        var window = session.Journal.Entries.Single(entry => entry.Id == move.RecoveryId).Identity.Handle;
        using var pixels = new PhysicalPixelScope();
        var (width, height, flags) = PositionArguments(move);
        if (!NativeMethods.SetWindowPos(window, 0, move.Target.Left, move.Target.Top, width, height, flags | 0x4000))
            return new(false, null, $"SetWindowPos failed: {Marshal.GetLastPInvokeError()}.");
        PixelRect? observed = null;
        if (NativeMethods.GetWindowRect(window, out var actual) && actual.Right > actual.Left && actual.Bottom > actual.Top)
            observed = new(actual.Left, actual.Top, actual.Right, actual.Bottom);
        return new(true, observed, observed == move.Target ? "Placement observed." : "Request queued; await native observation.");
    }

    internal static (int Width, int Height, uint Flags) PositionArguments(WindowTranslation move)
    {
        const uint flags = 0x0200 | 0x0010 | 0x0004; // NOOWNERZORDER, NOACTIVATE, NOZORDER
        return move.Kind switch
        {
            WindowMotionKind.Layout => (move.Target.Width, move.Target.Height, flags),
            WindowMotionKind.DpiCorrection => (move.Target.Width, move.Target.Height, flags | 0x0002), // NOMOVE
            _ => (0, 0, flags | 0x0001) // NOSIZE
        };
    }
}
