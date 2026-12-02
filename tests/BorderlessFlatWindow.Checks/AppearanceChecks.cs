using BorderlessFlatWindow.Core.Appearance;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

internal static class AppearanceChecks
{
    internal static IEnumerable<(string Name, Action Run)> Cases()
    {
        yield return ("Monet matches upstream Tonal Spot roles for both review wallpapers", MonetRoles);
        yield return ("Celebi and Score choose a chromatic wallpaper seed or request system fallback", MonetSeeds);
        yield return ("Fill and fit samples account for cropping and letterboxes", Crop);
        yield return ("Wallpaper span, tile and stretch support negative monitor origins", MultiMonitor);
        yield return ("Overview motion reaches exact endpoints and clamps elapsed progress", Endpoints);
        yield return ("Overview motion shrinks monotonically without moving the world model", Motion);
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static void MonetRoles()
    {
        // @material/material-color-utilities 0.3.0, SchemeTonalSpot, contrast 0.
        foreach (var (seed, dark, primary, onPrimary, container, onContainer) in new[]
        {
            (0xff549a95u, false, 0xff006a65u, 0xffffffffu, 0xff9df1ebu, 0xff00504cu),
            (0xff549a95u, true, 0xff80d5cfu, 0xff003734u, 0xff00504cu, 0xff9df1ebu),
            (0xffc78267u, false, 0xff8e4d32u, 0xffffffffu, 0xffffdbceu, 0xff71361du),
            (0xffc78267u, true, 0xffffb599u, 0xff552009u, 0xff71361du, 0xffffdbceu)
        })
        {
            var palette = MonetPalette.FromSeed(seed, dark);
            Require(new[] { palette.Primary, palette.OnPrimary, palette.Container, palette.OnContainer }
                .Select(c => (uint)c.ToArgb()).SequenceEqual(new[] { primary, onPrimary, container, onContainer }), "Tonal Spot role mismatch.");
        }
    }

    private static void MonetSeeds()
    {
        Require(MonetPalette.SelectSeed([]) is null && MonetPalette.SelectSeed([0xff000000, 0xff888888, 0xffffffff]) is null,
            "Neutral wallpaper should use the system accent.");
        Require(MonetPalette.SelectSeed([0xff549a95, 0xff549a95, 0xffffffff]) == 0xff549a95,
            "Expected the chromatic sample to win.");
    }

    private static void Crop()
    {
        var monitor = new RectD(new(0, 0), new(200, 100));
        Require(WallpaperSampling.ToImage(new(0, 50), new(100, 100), monitor, monitor, WallpaperPlacement.Fill) == new PointD(0, 50), "Fill crop incorrect.");
        Require(WallpaperSampling.ToImage(new(10, 50), new(100, 100), monitor, monitor, WallpaperPlacement.Fit) is null
            && WallpaperSampling.ToImage(new(100, 50), new(100, 100), monitor, monitor, WallpaperPlacement.Fit) == new PointD(50, 50), "Fit letterbox incorrect.");
    }
    private static void MultiMonitor()
    {
        var desktop = new RectD(new(-200, 0), new(400, 100)); var monitor = new RectD(new(-200, 0), new(200, 100));
        Require(WallpaperSampling.ToImage(new(-100, 50), new(400, 100), monitor, desktop, WallpaperPlacement.Span) == new PointD(100, 50), "Span did not use desktop bounds.");
        Require(WallpaperSampling.ToImage(new(-190, 10), new(40, 40), monitor, desktop, WallpaperPlacement.Tile) == new PointD(10, 10), "Tile origin incorrect.");
        Require(WallpaperSampling.ToImage(new(-100, 50), new(80, 40), monitor, desktop, WallpaperPlacement.Stretch) == new PointD(40, 20), "Stretch incorrect.");
    }
    private static void Endpoints()
    {
        var a = new RectD(new(-300, 20), new(800, 600)); var b = new RectD(new(150, 90), new(200, 150));
        Require(OverviewMotion.Between(a, b, -1) == a && OverviewMotion.Between(a, b, 1) == b && OverviewMotion.Between(a, b, 2) == b, "Motion missed endpoints.");
        try { OverviewMotion.Ease(double.NaN); throw new InvalidOperationException("Invalid progress accepted."); } catch (ArgumentOutOfRangeException) { }
    }
    private static void Motion()
    {
        var a = new RectD(new(-300, 20), new(800, 600)); var b = new RectD(new(150, 90), new(200, 150)); var width = a.Size.Width;
        for (var i = 0; i <= 100; i++) { var r = OverviewMotion.Between(a, b, i / 100d); Require(r.Size.Width <= width && r.Size.IsPositive, "Motion overshot."); width = r.Size.Width; }
    }
}
