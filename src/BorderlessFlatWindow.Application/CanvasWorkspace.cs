using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Application.Displays;

namespace BorderlessFlatWindow.Application;

/// <summary>In-memory navigation model. It never moves or activates a desktop window.</summary>
public sealed partial class CanvasWorkspace
{
    private readonly Dictionary<Guid, CanvasWindow> windows = [];
    private readonly BookmarkCollection bookmarks;
    private sealed class View(Camera2D camera, PointD origin)
    {
        internal Camera2D Camera = camera;
        internal readonly PointD Origin = origin;
        internal readonly Dictionary<string, List<PointD>> Histories = new(StringComparer.Ordinal);
    }
    private readonly Dictionary<string, View> views = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> connected = new(StringComparer.OrdinalIgnoreCase);
    private string active = "";
    private const int HistoryLimit = 64;

    public CanvasWorkspace(SizeD viewportSize, BookmarkCollection? bookmarks = null)
    {
        this.bookmarks = bookmarks ?? new();
        views.Add(active, new(new(PointD.Zero, viewportSize), PointD.Zero));
        connected.Add(active);
    }

    internal static CanvasWorkspace ForDisplays(DisplayLayout displays, BookmarkCollection? bookmarks)
    {
        var workspace = new CanvasWorkspace(displays.Primary.WorkArea.Size, bookmarks);
        workspace.ConfigureDisplays(displays);
        return workspace;
    }

    public Camera2D Camera => views[active].Camera;
    public string ActiveDisplay => active;
    public PointD HomePosition => views[active].Origin;
    public Camera2D CameraFor(DisplayMonitor monitor) => views[monitor.Identity].Camera;
    internal bool IsHomeView(DisplayMonitor monitor)
    {
        var view = views[monitor.Identity];
        return view.Camera.Position == view.Origin;
    }
    public DesktopCoordinateMapper MapperFor(DisplayMonitor monitor, PointD? position = null)
        => new(position ?? CameraFor(monitor).Position, monitor.WorkArea, monitor.EffectiveDpi ?? 96, IsPaged(monitor) ? PageSizeFor(monitor) : null);
    internal bool SelectDisplay(string identity)
    {
        if (!connected.Contains(identity)) return false;
        active = identity;
        return true;
    }

    internal void ConfigureDisplays(DisplayLayout displays)
    {
        ConfigurePageGeometry(displays);
        connected.Clear();
        var root = displays.CanvasWorkArea.Position;
        var referenceScale = (displays.Primary.EffectiveDpi ?? 96) / 96d;
        foreach (var monitor in displays.Monitors)
        {
            var identity = monitor.Identity;
            var offset = monitor.WorkArea.Position - root;
            var origin = new PointD(offset.X / referenceScale, offset.Y / referenceScale);
            if (!views.ContainsKey(identity))
                views.Add(identity, new(new DesktopCoordinateMapper(origin, monitor.WorkArea, monitor.EffectiveDpi ?? 96).Camera, origin));
            ConfigureCamera(monitor);
            connected.Add(identity);
        }
        if (!connected.Contains(active)) active = displays.Primary.Identity;
    }
    public IReadOnlyList<CanvasWindow> Windows => windows.Values.ToArray();
    public IReadOnlyList<LocationBookmark> Bookmarks => bookmarks.Items;
    internal CanvasWindow GetWindow(Guid id) => windows.TryGetValue(id, out var window) ? window
        : throw new InvalidOperationException("Managed window is missing from the canvas.");
    internal CanvasWindow? FindWindow(Guid id) => windows.GetValueOrDefault(id);

    public void UpsertWindow(CanvasWindow window) => UpsertWindow(window, rememberOwnershipChange: true);

    internal void UpsertWindow(CanvasWindow window, bool rememberOwnershipChange)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.Id == Guid.Empty || !window.Bounds.Size.IsPositive)
            throw new ArgumentException("A window needs a valid identity and bounds.", nameof(window));
        if (window.CanvasId != SharedCanvasId)
        {
            if (rememberOwnershipChange && (!windows.TryGetValue(window.Id, out var prior) || prior.CanvasId != window.CanvasId))
                preferredCanvases[window.Id] = window.CanvasId;
            else preferredCanvases.TryAdd(window.Id, window.CanvasId);
        }
        windows[window.Id] = window;
    }

    public bool RemoveWindow(Guid id)
    {
        preferredCanvases.Remove(id);
        foreach (var key in savedWindowBounds.Keys.Where(key => key.Window == id).ToArray()) savedWindowBounds.Remove(key);
        return windows.Remove(id);
    }

    public void SetViewportSize(SizeD size) => views[active].Camera = new(Camera.Position, size);

    public void ResetWindowsAndNavigation()
    {
        windows.Clear();
        savedWindowBounds.Clear();
        preferredCanvases.Clear();
        foreach (var (identity, view) in views)
        {
            view.Histories.Clear();
            view.Camera = view.Camera.At(Paging && freeViews.ContainsKey(identity) && rememberedPages.TryGetValue(SavedPageKey(identity), out var page)
                ? PageArea(page).Position : view.Origin);
        }
    }

    public void SetCameraPosition(PointD position)
    {
        SetCameraFramePosition(position);
        RememberPage(active, Camera);
    }

    internal void SetCameraFramePosition(PointD position) => views[active].Camera = Camera.At(position);

    public void RecordNavigationOrigin(PointD origin)
    {
        if (origin == Camera.Position) return;
        var history = ActiveHistory();
        history.Add(origin);
        if (history.Count > HistoryLimit) history.RemoveAt(0);
    }

    private List<PointD> ActiveHistory()
    {
        var key = Paging ? CanvasIdFor(active) : FreeHistory;
        var histories = views[active].Histories;
        if (!histories.TryGetValue(key, out var history)) histories.Add(key, history = []);
        return history;
    }

    public PointD? PreviousView => ActiveHistory() is { Count: > 0 } history ? history[^1] : null;

    public void NavigateTo(PointD position)
    {
        var origin = Camera.Position;
        SetCameraPosition(position);
        RecordNavigationOrigin(origin);
    }

    public void PanBy(PointD delta) => NavigateTo(Camera.Position + delta);
    public void ReturnHome() => NavigateTo(HomePosition);

    public bool ReturnToPreviousView()
    {
        var history = ActiveHistory();
        if (history.Count == 0)
            return false;
        var prior = history[^1];
        SetCameraPosition(Paging && freeViews.ContainsKey(active)
            ? PageArea(PageAt(prior + new PointD(Camera.ViewportSize.Width / 2, Camera.ViewportSize.Height / 2))).Position : prior);
        history.RemoveAt(history.Count - 1);
        return true;
    }

    public bool FocusWindow(Guid id)
    {
        if (!windows.TryGetValue(id, out var window))
            return false;
        NavigateTo(Camera.CenterOn(window.Bounds).Position);
        return true;
    }

    public LocationBookmark AddBookmark(string name)
    {
        return bookmarks.Add(name, Camera.Position);
    }

    public bool RemoveBookmark(Guid id) => bookmarks.Remove(id);

    public bool GoToBookmark(Guid id)
    {
        var bookmark = bookmarks.Items.FirstOrDefault(entry => entry.Id == id);
        if (bookmark is null)
            return false;
        NavigateTo(bookmark.CameraPosition);
        return true;
    }
}
