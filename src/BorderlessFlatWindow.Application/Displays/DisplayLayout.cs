using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Displays;

public enum DisplayDirection { Left, Right, Up, Down }

public sealed record DisplayMonitor
{
    public DisplayMonitor(string deviceName, bool isPrimary, PixelRect bounds, PixelRect workArea, uint? effectiveDpi, string? monitorInterface = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceName);
        if (!bounds.Contains(workArea)) throw new ArgumentException("Work area must be inside monitor bounds.");
        if (effectiveDpi == 0) throw new ArgumentOutOfRangeException(nameof(effectiveDpi));
        DeviceName = deviceName; IsPrimary = isPrimary; Bounds = bounds; WorkArea = workArea; EffectiveDpi = effectiveDpi;
        Identity = string.IsNullOrWhiteSpace(monitorInterface) ? deviceName : monitorInterface;
    }

    public string DeviceName { get; }
    public string Identity { get; }
    public bool IsPrimary { get; }
    public PixelRect Bounds { get; }
    public PixelRect WorkArea { get; }
    public uint? EffectiveDpi { get; }
}

/// <summary>A read-only sample, not an atomic OS topology transaction or a movement permission.</summary>
public sealed class DisplayLayout
{
    public DisplayLayout(IEnumerable<DisplayMonitor> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        var copy = monitors.ToArray();
        if (copy.Length == 0 || copy.Any(monitor => monitor is null)
            || copy.Count(monitor => monitor.IsPrimary) != 1
            || copy.Select(monitor => monitor.DeviceName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != copy.Length
            || copy.Select(monitor => monitor.Identity).Distinct(StringComparer.OrdinalIgnoreCase).Count() != copy.Length)
            throw new ArgumentException("Need unique monitors and exactly one primary.", nameof(monitors));
        Monitors = Array.AsReadOnly(copy);
        Primary = copy.Single(monitor => monitor.IsPrimary);
        CapturedAt = DateTimeOffset.UtcNow;
    }

    public IReadOnlyList<DisplayMonitor> Monitors { get; }
    public DisplayMonitor Primary { get; }
    public DateTimeOffset CapturedAt { get; }
    public PixelRect CanvasWorkArea => new(Monitors.Min(m => m.WorkArea.Left), Monitors.Min(m => m.WorkArea.Top),
        Monitors.Max(m => m.WorkArea.Right), Monitors.Max(m => m.WorkArea.Bottom));
    public bool SupportsCanvas => HasKnownDpi;
    public bool HasKnownDpi => Monitors.All(m => m.EffectiveDpi is not null);
    public bool HasMixedDpi => HasKnownDpi && Monitors.Any(m => m.EffectiveDpi != Primary.EffectiveDpi);
    public bool IsSingleScreen100Percent => Monitors.Count == 1 && Primary.EffectiveDpi == 96;

    public DisplayMonitor? FindAdjacent(DisplayMonitor source, DisplayDirection direction)
    {
        if (!Monitors.Contains(source) || !Enum.IsDefined(direction)) return null;
        var from = source.Bounds;
        var horizontal = direction is DisplayDirection.Left or DisplayDirection.Right;
        return Monitors.Where(monitor => monitor != source).Select(monitor => (Monitor: monitor, Gap: direction switch
            {
                DisplayDirection.Left => (long)from.Left - monitor.Bounds.Right,
                DisplayDirection.Right => (long)monitor.Bounds.Left - from.Right,
                DisplayDirection.Up => (long)from.Top - monitor.Bounds.Bottom,
                _ => (long)monitor.Bounds.Top - from.Bottom
            },
            Overlap: horizontal ? Overlap(from.Top, from.Bottom, monitor.Bounds.Top, monitor.Bounds.Bottom)
                : Overlap(from.Left, from.Right, monitor.Bounds.Left, monitor.Bounds.Right)))
            .Where(item => item.Gap >= 0 && item.Overlap > 0)
            .OrderBy(item => item.Gap).ThenByDescending(item => item.Overlap).ThenByDescending(item => item.Monitor.IsPrimary)
            .Select(item => item.Monitor).FirstOrDefault();
    }

    private static long Overlap(int left, int right, int otherLeft, int otherRight)
        => (long)Math.Min(right, otherRight) - Math.Max(left, otherLeft);

    internal DisplayMonitor MonitorFor(PixelRect rectangle)
    {
        // Native monitor selection uses the largest intersection, or the nearest screen when offscreen.
        return Monitors.OrderByDescending(m => Math.Max(0, Overlap(rectangle.Left, rectangle.Right, m.Bounds.Left, m.Bounds.Right))
                * Math.Max(0, Overlap(rectangle.Top, rectangle.Bottom, m.Bounds.Top, m.Bounds.Bottom)))
            .ThenBy(m => DistanceSquared(rectangle, m.Bounds)).ThenByDescending(m => m.IsPrimary).First();
    }

    internal DisplayMonitor? MonitorAt(int x, int y) => Monitors.FirstOrDefault(m =>
        x >= m.Bounds.Left && x < m.Bounds.Right && y >= m.Bounds.Top && y < m.Bounds.Bottom);

    public DisplayMonitor? MonitorAt(PointD point) => Monitors.FirstOrDefault(m =>
        point.X >= m.Bounds.Left && point.X < m.Bounds.Right && point.Y >= m.Bounds.Top && point.Y < m.Bounds.Bottom);

    private static double DistanceSquared(PixelRect a, PixelRect b)
    {
        var x = (double)Math.Max(0, Math.Max((long)a.Left - b.Right, (long)b.Left - a.Right));
        var y = (double)Math.Max(0, Math.Max((long)a.Top - b.Bottom, (long)b.Top - a.Bottom));
        return x * x + y * y;
    }

    public string BaselineDescription => !SupportsCanvas ? "有显示器的有效 DPI 未知，画布接管暂停。"
        : HasMixedDpi ? "各屏按系统缩放使用独立相机。"
        : $"各屏使用独立相机 · 系统缩放 {Primary.EffectiveDpi / 96d:P0}";
}
