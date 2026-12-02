using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application;

public readonly record struct CanvasPage
{
    // Keep adjacent page edges and cell centres distinguishable in double world coordinates.
    private const long LargestExactIndex = 1L << 48;
    private readonly string? canvasId;

    public CanvasPage(long column, long row, string? canvasId = null)
    {
        Column = column;
        Row = row;
        this.canvasId = canvasId == CanvasWorkspace.SharedCanvasId ? null : canvasId?.ToUpperInvariant();
    }

    public long Column { get; }
    public long Row { get; }
    public string CanvasId => canvasId ?? CanvasWorkspace.SharedCanvasId;
    public bool IsValid => Column is >= -LargestExactIndex and <= LargestExactIndex && Row is >= -LargestExactIndex and <= LargestExactIndex
        && (canvasId is null || canvasId is { Length: 64 } && canvasId.All(Uri.IsHexDigit));
    public string Key => canvasId is null ? FormattableString.Invariant($"page/{Column}/{Row}")
        : FormattableString.Invariant($"page/{canvasId}/{Column}/{Row}");
    public override string ToString() => $"({Column}, {Row})";

    public static bool TryParseKey(string key, out CanvasPage page)
    {
        page = default;
        var parts = key.Split('/');
        if (parts.Length is not (3 or 4) || parts[0] != "page"
            || !long.TryParse(parts[^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var column)
            || !long.TryParse(parts[^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var row)) return false;
        page = new(column, row, parts.Length == 4 ? parts[1] : null);
        return page.IsValid && key == page.Key;
    }
}

public sealed partial class CanvasWorkspace
{
    public const string SharedCanvasId = CanvasWindow.SharedCanvasId;
    private const string FreeHistory = "free";
    private readonly Dictionary<string, Camera2D> freeViews = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CanvasPage> rememberedPages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> monitorCanvases = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SizeD> canvasPageSizes = new(StringComparer.Ordinal);
    private bool independentPages;
    public bool Paging { get; private set; }
    public bool HasIndependentPages => Paging && independentPages;
    public string ActiveCanvasId => CanvasIdFor(active);
    public SizeD PageSize { get; private set; } = new(1, 1);
    public IReadOnlyDictionary<string, CanvasPage> SavedPages => new Dictionary<string, CanvasPage>(rememberedPages, StringComparer.OrdinalIgnoreCase);

    public bool IsPaged(DisplayMonitor monitor) => Paging && monitorCanvases.ContainsKey(monitor.Identity);
    public string CanvasIdFor(DisplayMonitor monitor) => CanvasIdFor(monitor.Identity);
    internal string CanvasIdFor(string identity) => HasIndependentPages && monitorCanvases.TryGetValue(identity, out var id) ? id : SharedCanvasId;
    public bool CanShowOn(CanvasWindow window, DisplayMonitor monitor) => window.CanvasId == CanvasIdFor(monitor);
    public SizeD PageSizeFor(DisplayMonitor monitor) => PageSizeForCanvas(CanvasIdFor(monitor));
    private SizeD PageSizeForCanvas(string id) => canvasPageSizes.GetValueOrDefault(id, PageSize);

    private void ConfigurePageGeometry(DisplayLayout displays)
    {
        var reference = displays.Primary.Bounds;
        independentPages = displays.Monitors.Any(monitor =>
        {
            var compared = (decimal)monitor.Bounds.Width * reference.Height;
            var ratio = (decimal)monitor.Bounds.Height * reference.Width;
            return 100m * Math.Abs(compared - ratio) > ratio;
        });
        PageSize = LogicalWorkSize(displays.Primary);
        monitorCanvases.Clear();
        foreach (var monitor in displays.Monitors)
        {
            // The display identity survives a reorder, DPI change and physical disconnection.
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(monitor.Identity.ToUpperInvariant())));
            monitorCanvases.Add(monitor.Identity, id);
            canvasPageSizes[id] = LogicalWorkSize(monitor);
        }
    }

    private static SizeD LogicalWorkSize(DisplayMonitor monitor)
        => new DesktopCoordinateMapper(PointD.Zero, monitor.WorkArea, monitor.EffectiveDpi ?? 96).Camera.ViewportSize;

    public CanvasPage PageAt(PointD world) => PageAt(CanvasIdFor(active), world);
    public CanvasPage PageAt(DisplayMonitor monitor, PointD world) => PageAt(CanvasIdFor(monitor), world);
    public CanvasPage PageAt(string canvasId, PointD world) => PageAt(canvasId, world, PageSizeForCanvas(canvasId));
    private static CanvasPage PageAt(string canvasId, PointD world, SizeD size)
        => new(checked((long)Math.Floor(world.X / size.Width)), checked((long)Math.Floor(world.Y / size.Height)), canvasId);

    public RectD PageArea(CanvasPage page)
    {
        if (!page.IsValid) throw new ArgumentOutOfRangeException(nameof(page), "页坐标超出画布可准确表示的范围。");
        return PageArea(page, PageSizeForCanvas(page.CanvasId));
    }

    private static RectD PageArea(CanvasPage page, SizeD size)
        => new(new(page.Column * size.Width, page.Row * size.Height), size);

    private string SavedPageKey(string identity) => CanvasIdFor(identity) == SharedCanvasId ? identity : $"canvas/{CanvasIdFor(identity)}";

    public CanvasPage PageFor(DisplayMonitor monitor) => IsPaged(monitor) && rememberedPages.TryGetValue(SavedPageKey(monitor.Identity), out var page)
        ? page : PageAt(monitor, CameraFor(monitor).Bounds.Center);

    internal bool RestorePaging(DisplayLayout displays, bool enabled, IReadOnlyDictionary<string, CanvasPage> pages)
    {
        if (pages.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || !pair.Value.IsValid
                || pair.Value.CanvasId != SharedCanvasId && pair.Key != $"canvas/{pair.Value.CanvasId}")
            || pages.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != pages.Count) return false;
        rememberedPages.Clear();
        foreach (var pair in pages) rememberedPages.Add(pair.Key, pair.Value);
        Paging = enabled;
        foreach (var monitor in displays.Monitors) ConfigureCamera(monitor);
        return true;
    }

    internal sealed record PagingSnapshot(bool Enabled, Dictionary<string, Camera2D> Cameras,
        Dictionary<string, Camera2D> FreeViews, Dictionary<string, CanvasPage> Pages, CanvasWindow[] Windows,
        Dictionary<(Guid Window, string Canvas), ScopedPlacement> SavedWindowBounds, Dictionary<Guid, string> PreferredCanvases);

    internal PagingSnapshot CapturePaging() => new(Paging,
        views.ToDictionary(pair => pair.Key, pair => pair.Value.Camera, StringComparer.OrdinalIgnoreCase),
        new(freeViews, StringComparer.OrdinalIgnoreCase), new(rememberedPages, StringComparer.OrdinalIgnoreCase),
        [.. windows.Values], new(savedWindowBounds), new(preferredCanvases));

    internal void RollbackPaging(PagingSnapshot snapshot)
    {
        Paging = snapshot.Enabled;
        foreach (var pair in snapshot.Cameras) views[pair.Key].Camera = pair.Value;
        freeViews.Clear();
        foreach (var pair in snapshot.FreeViews) freeViews.Add(pair.Key, pair.Value);
        rememberedPages.Clear();
        foreach (var pair in snapshot.Pages) rememberedPages.Add(pair.Key, pair.Value);
        windows.Clear();
        foreach (var window in snapshot.Windows) windows.Add(window.Id, window);
        savedWindowBounds = snapshot.SavedWindowBounds;
        preferredCanvases = snapshot.PreferredCanvases;
    }

    internal void ChangePaging(DisplayLayout displays, bool enabled)
    {
        if (Paging == enabled) return;
        Paging = enabled;
        foreach (var monitor in displays.Monitors) ConfigureCamera(monitor);
    }

    private void ConfigureCamera(DisplayMonitor monitor)
    {
        var view = views[monitor.Identity];
        if (IsPaged(monitor))
        {
            freeViews.TryAdd(monitor.Identity, view.Camera);
            var key = SavedPageKey(monitor.Identity);
            var id = CanvasIdFor(monitor);
            CanvasPage page;
            if (!rememberedPages.TryGetValue(key, out page))
            {
                // Carry shared coordinates forward on first split. A fresh independent screen starts at (0, 0).
                page = rememberedPages.TryGetValue(monitor.Identity, out var shared) ? new(shared.Column, shared.Row, id)
                    : id == SharedCanvasId ? PageAt(monitor, view.Camera.Bounds.Center) : new(0, 0, id);
            }
            if (!page.IsValid) page = new(0, 0, id);
            rememberedPages[key] = page;
            var area = PageArea(page);
            view.Camera = new(area.Position, area.Size);
        }
        else
        {
            var position = freeViews.Remove(monitor.Identity, out var saved) ? saved.Position : view.Camera.Position;
            view.Camera = new DesktopCoordinateMapper(position, monitor.WorkArea, monitor.EffectiveDpi ?? 96).Camera;
        }
    }

    private void RememberPage(string identity, Camera2D camera)
    {
        if (!Paging || !freeViews.ContainsKey(identity)) return;
        rememberedPages[SavedPageKey(identity)] = PageAt(CanvasIdFor(identity), camera.Bounds.Center);
    }
}
