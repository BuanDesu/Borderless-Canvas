using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using BorderlessFlatWindow.Core.Appearance;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

/// <summary>
/// Safely decodes an in-memory downscale of the active monitor wallpaper aligned 1:1 to the overview work area.
/// Never persists, logs, or returns the source filesystem path.
/// </summary>
internal static class WallpaperTextureLoader
{
    internal static Bitmap? TryCaptureMonitorThumbnail(PixelRect overviewBounds, int maxWidth = 960, int maxHeight = 540)
    {
        if (SystemInformation.HighContrast || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            return null;

        try
        {
            var info = DesktopWallpaperSource.Read(overviewBounds);
            if (info is null || string.IsNullOrWhiteSpace(info.ImagePath) || !File.Exists(info.ImagePath))
                return null;

            using var stream = new FileStream(info.ImagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var decoded = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
            if (decoded.Width <= 0 || decoded.Height <= 0)
                return null;

            var targetSize = ComputeBounds(Math.Max(1, overviewBounds.Width), Math.Max(1, overviewBounds.Height), maxWidth, maxHeight);
            var canvas = new Bitmap(targetSize.Width, targetSize.Height, PixelFormat.Format32bppPArgb);
            try
            {
                using var g = Graphics.FromImage(canvas);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.Clear(Color.FromArgb(255, info.Background.R, info.Background.G, info.Background.B));

                // Project full monitor wallpaper space onto the overview crop region so cutout windows
                // reveal the exact desktop wallpaper coordinates underneath.
                var scaleX = targetSize.Width / (double)Math.Max(1, overviewBounds.Width);
                var scaleY = targetSize.Height / (double)Math.Max(1, overviewBounds.Height);
                var monRectScaled = new RectangleF(
                    (float)((info.Monitor.Position.X - overviewBounds.Left) * scaleX),
                    (float)((info.Monitor.Position.Y - overviewBounds.Top) * scaleY),
                    (float)(Math.Max(1, info.Monitor.Size.Width) * scaleX),
                    (float)(Math.Max(1, info.Monitor.Size.Height) * scaleY));

                var dest = ComputeDestinationRect(decoded.Size, monRectScaled, info.Placement);
                g.DrawImage(decoded, dest);
                return canvas;
            }
            catch
            {
                canvas.Dispose();
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException or InvalidOperationException)
        {
            return null;
        }
    }

    private static Size ComputeBounds(int srcW, int srcH, int maxW, int maxH)
    {
        var aspect = Math.Max(0.25, Math.Min(4.0, srcW / (double)Math.Max(1, srcH)));
        var w = maxW;
        var h = (int)Math.Round(w / aspect);
        if (h > maxH)
        {
            h = maxH;
            w = (int)Math.Round(h * aspect);
        }
        return new Size(Math.Max(128, w), Math.Max(72, h));
    }

    private static RectangleF ComputeDestinationRect(Size image, RectangleF monitorArea, WallpaperPlacement placement)
    {
        if (placement == WallpaperPlacement.Stretch)
            return monitorArea;

        var sx = monitorArea.Width / image.Width;
        var sy = monitorArea.Height / image.Height;
        var scale = placement == WallpaperPlacement.Fit ? Math.Min(sx, sy) : Math.Max(sx, sy);
        var w = image.Width * scale;
        var h = image.Height * scale;
        return new RectangleF(
            monitorArea.Left + (monitorArea.Width - w) / 2f,
            monitorArea.Top + (monitorArea.Height - h) / 2f,
            w,
            h);
    }
}
