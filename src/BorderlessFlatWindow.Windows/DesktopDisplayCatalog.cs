using System.ComponentModel;
using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Ports;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows.Interop;

namespace BorderlessFlatWindow.Windows;

public sealed class DesktopDisplayCatalog : IDesktopDisplayCatalog
{
    public DisplayLayout ReadDisplays()
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("Display inspection requires an STA thread.");
        using var pixels = new PhysicalPixelScope();
        var handles = ReadHandles();
        var monitors = new List<DisplayMonitor>();
        foreach (var handle in handles)
        {
            var info = ReadInfo(handle);
            monitors.Add(new(info.DeviceName, (info.Flags & 1) != 0, ToPixels(info.Bounds),
                ToPixels(info.WorkArea), ReadDpi(handle, info.Bounds), ReadMonitorInterface(info.DeviceName)));
        }
        // DPI can change without changing any monitor rectangles.
        if (!handles.Order().SequenceEqual(ReadHandles().Order()))
            throw new InvalidOperationException("Display topology changed during inspection; refresh again.");
        for (var i = 0; i < handles.Count; i++)
        {
            var current = ReadInfo(handles[i]);
            var prior = monitors[i];
            if (current.DeviceName != prior.DeviceName || ToPixels(current.Bounds) != prior.Bounds
                || ToPixels(current.WorkArea) != prior.WorkArea || ((current.Flags & 1) != 0) != prior.IsPrimary
                || (ReadMonitorInterface(current.DeviceName) ?? current.DeviceName) != prior.Identity
                || ReadDpi(handles[i], current.Bounds) != prior.EffectiveDpi)
                throw new InvalidOperationException("Display layout changed during inspection; refresh again.");
        }
        return new(monitors);
    }

    private static string? ReadMonitorInterface(string display)
    {
        string? match = null;
        for (uint index = 0; index < 16; index++)
        {
            var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(display, index, ref monitor, 1)) break; // EDD_GET_DEVICE_INTERFACE_NAME
            if ((monitor.Flags & 1) == 0 || string.IsNullOrWhiteSpace(monitor.DeviceId)) continue;
            if (match is not null) return null; // A cloned device name is only an alias.
            match = monitor.DeviceId;
        }
        return match;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        internal int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string DeviceString;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string DeviceKey;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice displayDevice, uint flags);

    private static List<nint> ReadHandles()
    {
        var handles = new List<nint>();
        if (!NativeMethods.EnumDisplayMonitors(0, 0, (monitor, _, _, _) => { handles.Add(monitor); return true; }, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Monitor enumeration failed.");
        return handles;
    }

    private static NativeMethods.NativeMonitorInfo ReadInfo(nint monitor)
    {
        var info = new NativeMethods.NativeMonitorInfo { Size = (uint)Marshal.SizeOf<NativeMethods.NativeMonitorInfo>(), DeviceName = "" };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Monitor information unavailable.");
        return info;
    }

    private static uint? ReadDpi(nint monitor, NativeMethods.NativeRect bounds)
    {
        // An unshown, non-activating popup on the target monitor gives GetDpiForWindow a PMv2 HWND.
        // No WS_VISIBLE, no ShowWindow, and no changes to user windows or desktop settings.
        var probe = NativeMethods.CreateWindowExW(0x08000080, "STATIC", "", 0x80000000,
            bounds.Left, bounds.Top, 1, 1, 0, 0, 0, 0); // NOACTIVATE | TOOLWINDOW; POPUP
        if (probe == 0) return null;
        try
        {
            if (NativeMethods.MonitorFromWindow(probe, 0) != monitor) return null;
            var dpi = NativeMethods.GetDpiForWindow(probe);
            return dpi == 0 ? null : dpi;
        }
        finally
        {
            if (!NativeMethods.DestroyWindow(probe))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Cannot release DPI probe window.");
        }
    }

    private static PixelRect ToPixels(NativeMethods.NativeRect rectangle) =>
        new(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
}
