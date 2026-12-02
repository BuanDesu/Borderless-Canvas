using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Navigation;

public static class PointerNavigation
{
    public static PointD CrosshairDelta(PointD relative, NavigationInputOptions options)
        => new(relative.X * options.PointerSpeed, relative.Y * options.PointerSpeed);
}
