using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BorderlessFlatWindow.App;

/// <summary>A short-lived blurred desktop snapshot. Never written to disk or included in diagnostics.</summary>
internal static class FrostedBackdrop
{
    internal static bool DirectReadback { get; set; }
    internal static string LastReadback { get; private set; } = "None";
    internal static void FlushPresentation() => DwmFlush();
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    internal static Bitmap? Capture(Rectangle bounds)
    {
        using var source = CaptureRaw(bounds);
        return source is null ? null : BlurredCopy(source);
    }
    internal static Bitmap? CaptureRaw(Rectangle bounds)
    {
        LastReadback = "None";
        if (DirectReadback && DesktopReadback.Capture(bounds) is { } direct)
        { LastReadback = "DirectDib"; return direct; }
        Bitmap? bitmap = null;
        try
        {
            bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(bitmap); graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            LastReadback = "Graphics";
            return bitmap;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException or OutOfMemoryException or ExternalException) { bitmap?.Dispose(); return null; }
    }
    internal static Bitmap? BlurredCopy(Bitmap source)
    {
        Bitmap? result = null;
        try
        {
            // Downsample before a separable box blur; cost depends on overview size, not desktop pixel count.
            using var small = new Bitmap(Math.Max(1, source.Width / 8), Math.Max(1, source.Height / 8), PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(source, new Rectangle(Point.Empty, small.Size)); }
            Blur(small, 2);
            result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(small, new Rectangle(Point.Empty, result.Size));
                using var tint = new SolidBrush(Color.FromArgb(28, BorderlessFlatWindow.Presentation.DesignSystem.RhineTheme.Current.CanvasBackdropSolid)); g.FillRectangle(tint, 0, 0, result.Width, result.Height);
            }
            return result;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException or OutOfMemoryException or ExternalException) { result?.Dispose(); return null; }
    }
    private static void Blur(Bitmap bitmap, int radius)
    {
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[data.Stride * data.Height]; Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            var temp = new byte[pixels.Length];
            for (var pass = 0; pass < 3; pass++)
            {
                for (var y = 0; y < data.Height; y++) for (var x = 0; x < data.Width; x++) for (var c = 0; c < 4; c++)
                {
                    var total = 0;
                    for (var k = -radius; k <= radius; k++) total += pixels[y * data.Stride + Math.Clamp(x + k, 0, data.Width - 1) * 4 + c];
                    temp[y * data.Stride + x * 4 + c] = (byte)(total / (radius * 2 + 1));
                }
                for (var y = 0; y < data.Height; y++) for (var x = 0; x < data.Width; x++) for (var c = 0; c < 4; c++)
                {
                    var total = 0;
                    for (var k = -radius; k <= radius; k++) total += temp[Math.Clamp(y + k, 0, data.Height - 1) * data.Stride + x * 4 + c];
                    pixels[y * data.Stride + x * 4 + c] = (byte)(total / (radius * 2 + 1));
                }
            }
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally { bitmap.UnlockBits(data); }
    }
}
