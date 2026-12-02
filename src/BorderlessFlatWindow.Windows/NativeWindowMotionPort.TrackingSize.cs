using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows.Interop;

namespace BorderlessFlatWindow.Windows;

public sealed partial class NativeWindowMotionPort
{
    public SizeD? ReadMinimumTrackingSize(RecoverySession recovery, Guid id, uint targetDpi)
    {
        if (targetDpi == 0 || !recovery.CanMove(id)) return null;
        var window = recovery.Journal.Entries.Single(entry => entry.Id == id).Identity.Handle;
        using var pixels = new PhysicalPixelScope();
        var dpi = NativeMethods.GetDpiForWindow(window);
        if (dpi == 0) return null;
        var style = NativeMethods.GetWindowStyle(window, -16).ToInt64();
        var request = new MinMaxInfo();
        if ((style & 0x00040000) != 0) // WS_THICKFRAME
            request.Minimum = new() { X = GetSystemMetricsForDpi(34, dpi), Y = GetSystemMetricsForDpi(35, dpi) };
        if (SendTrackingQuery(window, 0x24, 0, ref request, 0x23, 22, out _) == 0 || !recovery.CanMove(id)
            || request.Minimum.X <= 0 || request.Minimum.Y <= 0) return null;
        return new(Math.Ceiling(request.Minimum.X * ((double)targetDpi / dpi)), Math.Ceiling(request.Minimum.Y * ((double)targetDpi / dpi)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        internal NativeMethods.NativePoint Reserved, MaximizedSize, MaximizedPosition, Minimum, Maximum;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendTrackingQuery(nint window, uint message, nint wParam, ref MinMaxInfo info, uint flags, uint timeout, out nuint result);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
