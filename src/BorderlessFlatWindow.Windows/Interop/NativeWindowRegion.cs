using System.ComponentModel;
using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Windows.Interop;

internal static class NativeWindowRegion
{
    internal static SavedWindowRegion Capture(nint window)
    {
        var region = CreateRectangle(0, 0, 0, 0);
        try
        {
            if (!Read(window, region)) return new(null);
            var size = GetRegionData(region, 0, null);
            if (size is < 32 or > SavedWindowRegion.MaximumBytes)
                throw new InvalidOperationException("Could not capture a bounded native window region.");
            var bytes = new byte[size];
            if (GetRegionData(region, size, bytes) != size || !SavedWindowRegion.IsValidData(bytes))
                throw new InvalidOperationException("Could not capture the native window region.");
            return new(Convert.ToBase64String(bytes));
        }
        finally { DeleteObject(region); }
    }

    internal static bool Apply(nint window, SavedWindowRegion region, PixelRect? clip, int windowWidth,
        Func<bool> stillOwned, bool allowMutation = true, bool empty = false)
    {
        using var pixels = new PhysicalPixelScope();
        var target = empty ? CreateRectangle(0, 0, 0, 0) : CreateOriginal(region);
        var current = nint.Zero;
        try
        {
            if (!empty && clip is { } rect)
            {
                var rtl = (NativeMethods.GetWindowStyle(window, -20).ToInt64() & 0x00400000) != 0;
                var clippingRegion = CreateRectangle(rtl ? windowWidth - rect.Right : rect.Left, rect.Top,
                    rtl ? windowWidth - rect.Left : rect.Right, rect.Bottom);
                if (target == 0) target = clippingRegion;
                else
                {
                    try
                    {
                        if (CombineRgn(target, target, clippingRegion, 1) == 0)
                            throw new InvalidOperationException("Could not intersect the native window region.");
                    }
                    finally { DeleteObject(clippingRegion); }
                }
            }
            current = CreateRectangle(0, 0, 0, 0);
            if (!stillOwned()) return false;
            var shaped = Read(window, current);
            if (target == 0 ? !shaped : shaped && EqualRgn(current, target)) return stillOwned();
            if (!allowMutation) return false;
            if (NativeMethods.SendMessageTimeout(window, 0, 0, 0, 1 | 2 | 0x20, 100, out _) == 0 || !stillOwned())
                return false;
            if (SetWindowRgn(window, target, true) == 0) return false;
            target = 0; // The window system owns the successful write.
            // Require a later independent read after an attempted write.
            return stillOwned();
        }
        finally
        {
            if (target != 0) DeleteObject(target);
            if (current != 0) DeleteObject(current);
        }
    }

    private static bool Read(nint window, nint region)
    {
        var type = GetWindowRgn(window, region);
        var error = Marshal.GetLastPInvokeError();
        if (type is >= 1 and <= 3) return true;
        if (type == 0 && error == 0 && NativeMethods.IsWindow(window)) return false;
        throw new Win32Exception(error, "Could not read the native window region.");
    }

    private static nint CreateOriginal(SavedWindowRegion region)
    {
        if (region.Data is null) return 0;
        var bytes = Convert.FromBase64String(region.Data);
        if (!SavedWindowRegion.IsValidData(bytes)) throw new InvalidOperationException("Invalid saved window region.");
        if (bytes.Length == 32) return CreateRectangle(0, 0, 0, 0);
        var result = ExtCreateRegion(0, (uint)bytes.Length, bytes);
        return result != 0 ? result : throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not recreate the saved window region.");
    }

    private static nint CreateRectangle(int left, int top, int right, int bottom)
    {
        var region = CreateRectRgn(left, top, right, bottom);
        return region != 0 ? region : throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not allocate a native window region.");
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowRgn(nint window, nint region);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern uint GetRegionData(nint region, uint size, [Out] byte[]? data);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint ExtCreateRegion(nint transform, uint size, byte[] data);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(nint destination, nint first, nint second, int mode);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool EqualRgn(nint first, nint second);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint handle);
}
