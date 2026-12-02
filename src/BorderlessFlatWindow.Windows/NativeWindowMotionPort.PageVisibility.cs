using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows.Interop;

namespace BorderlessFlatWindow.Windows;

public sealed partial class NativeWindowMotionPort
{
    public bool CanCapturePageWindow(NativeWindowIdentity identity, bool maximized, PixelRect expected)
    {
        var window = identity.Handle;
        using var pixels = new PhysicalPixelScope();
        return expected.IsValid && NativeWindowIdentityGuard.IsCurrent(identity) && !NativeMethods.IsIconic(window)
            && NativeMethods.IsWindowVisible(window) && IsWindowEnabled(window)
            && MatchesPageWindow(window, maximized, expected) && (maximized || !IsExclusiveForeground(window));
    }

    public PageVisibilityResult RequestPageVisibility(RecoverySession recovery, Guid recoveryId, bool visible, bool maximized,
        PixelRect expected)
    {
        if (!expected.IsValid || !recovery.CanMove(recoveryId)) return PageVisibilityResult.Declined;
        var window = recovery.Journal.Entries.Single(entry => entry.Id == recoveryId).Identity.Handle;
        using var pixels = new PhysicalPixelScope();
        using var desktops = new VirtualDesktopQuery();
        if (desktops.IsOnCurrentDesktop(window) != true || NativeMethods.IsIconic(window) || !IsWindowEnabled(window))
            return PageVisibilityResult.Declined;
        if (NativeMethods.IsWindowVisible(window) == visible)
            return visible ? PageVisibilityResult.AlreadyInState : PageVisibilityResult.Declined;
        if (!visible)
        {
            // Windows exposes an exclusive Direct3D signal for the active app only.
            if (!maximized && IsExclusiveForeground(window))
                return PageVisibilityResult.ExclusiveFullscreen;
            if (!MatchesPageWindow(window, maximized, expected)) return PageVisibilityResult.Declined;
            if (!recovery.RecordVisibilityManagement(recoveryId)) return PageVisibilityResult.Declined;
        }
        if (!recovery.CanMove(recoveryId)) return PageVisibilityResult.Declined;
        // SW_SHOWNA retains the current maximize/size state with no foreground change.
        return ShowWindowAsync(window, visible ? 8 : 0) ? PageVisibilityResult.Submitted : PageVisibilityResult.Declined;
    }

    private static bool MatchesPageWindow(nint window, bool maximized, PixelRect expected)
    {
        if (NativeMethods.IsZoomed(window) != maximized || !NativeMethods.GetWindowRect(window, out var actual)
            || actual.Left != expected.Left || actual.Top != expected.Top || actual.Right != expected.Right || actual.Bottom != expected.Bottom)
            return false;
        if (maximized) return true;
        Marshal.SetLastPInvokeError(0);
        var style = NativeMethods.GetWindowStyle(window, -16).ToInt64();
        return (style != 0 || Marshal.GetLastPInvokeError() == 0) && (style & 0x00C00000L) != 0x00C00000L;
    }

    private static bool IsExclusiveForeground(nint window) => NativeMethods.GetForegroundWindow() == window
        && SHQueryUserNotificationState(out var state) == 0 && state == 3;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint window);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}
