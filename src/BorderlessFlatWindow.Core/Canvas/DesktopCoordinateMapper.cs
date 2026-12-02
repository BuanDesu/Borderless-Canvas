using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Core.Canvas;

/// <summary>Projects viewport units into the physical work area at the requested monitor scale.</summary>
public sealed class DesktopCoordinateMapper
{
    private const double LogicalDpi = 96;
    private readonly double scale;
    private readonly PointD projectionOrigin;

    public DesktopCoordinateMapper(PointD cameraPosition, PixelRect workArea, uint effectiveDpi = 96, SizeD? pageSize = null)
    {
        if (!workArea.IsValid) throw new ArgumentOutOfRangeException(nameof(workArea));
        if (effectiveDpi == 0) throw new ArgumentOutOfRangeException(nameof(effectiveDpi));
        WorkArea = workArea;
        if (pageSize is { IsPositive: false }) throw new ArgumentOutOfRangeException(nameof(pageSize));
        scale = pageSize is { } page ? Math.Min(workArea.Width / page.Width, workArea.Height / page.Height) : effectiveDpi / LogicalDpi;
        projectionOrigin = pageSize is { } sheet ? new(workArea.Left + (workArea.Width - sheet.Width * scale) / 2,
            workArea.Top + (workArea.Height - sheet.Height * scale) / 2) : workArea.Position;
        Camera = new(cameraPosition, pageSize ?? ToLogicalSize(workArea.Size));
    }

    public PixelRect WorkArea { get; }
    public Camera2D Camera { get; }
    public PointD WorldToPhysical(PointD world) => ViewportToPhysical(Camera.WorldToViewport(world));
    public PointD PhysicalToWorld(PointD physical) => Camera.ViewportToWorld(PhysicalToViewport(physical));
    public PointD ViewportToPhysical(PointD viewport) => new(
        viewport.X * scale + projectionOrigin.X,
        viewport.Y * scale + projectionOrigin.Y);
    public PointD PhysicalToViewport(PointD physical) => new(
        (physical.X - projectionOrigin.X) / scale,
        (physical.Y - projectionOrigin.Y) / scale);
    public RectD PhysicalToWorld(PixelRect physical)
    {
        if (!physical.IsValid) throw new ArgumentOutOfRangeException(nameof(physical));
        return new(PhysicalToWorld(physical.Position), ToLogicalSize(physical.Size));
    }

    /// <summary>Round position and size independently, away from zero at ties. Never clamp or wrap.</summary>
    public bool TryProjectWindow(RectD world, out PixelRect physical)
    {
        physical = default;
        if (!world.Size.IsPositive
            || !TryRound((world.Position.X - Camera.Position.X) * scale + projectionOrigin.X, out var x)
            || !TryRound((world.Position.Y - Camera.Position.Y) * scale + projectionOrigin.Y, out var y)
            || !TryRound(world.Size.Width * scale, out var width) || width <= 0
            || !TryRound(world.Size.Height * scale, out var height) || height <= 0
            || (long)x + width > int.MaxValue || (long)y + height > int.MaxValue)
            return false;
        physical = new(x, y, x + width, y + height);
        return true;
    }

    private SizeD ToLogicalSize(SizeD physical) => new(physical.Width / scale, physical.Height / scale);

    private static bool TryRound(double value, out int result)
    {
        result = 0;
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(rounded) || rounded < int.MinValue || rounded > int.MaxValue) return false;
        result = checked((int)rounded);
        return true;
    }
}
