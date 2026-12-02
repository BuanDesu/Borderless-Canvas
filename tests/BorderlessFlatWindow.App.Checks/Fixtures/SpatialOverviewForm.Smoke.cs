using System.Drawing.Imaging;
using BorderlessFlatWindow.Presentation;

namespace BorderlessFlatWindow.App;

internal sealed partial class SpatialOverviewForm
{
    internal void SetSmokeQuery(string text) => scene?.SetQuery(text);

    internal Bitmap RenderSmokeBitmap()
    {
        if (!showWithoutActivation || scene is null) throw new InvalidOperationException("Synthetic rendering only.");
        scene.EnsureLayout();
        using var stream = new MemoryStream(scene.RenderSyntheticPng());
        using var decoded = new Bitmap(stream);
        return new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppPArgb)
            .Also(copy => { using var g = Graphics.FromImage(copy); g.DrawImageUnscaled(decoded, 0, 0); });
    }
}

file static class BitmapExtensions
{
    internal static Bitmap Also(this Bitmap bitmap, Action<Bitmap> paint) { paint(bitmap); return bitmap; }
}
