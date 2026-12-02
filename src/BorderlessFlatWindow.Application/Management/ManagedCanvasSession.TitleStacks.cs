using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    public event Func<Guid, bool, bool>? StackActivationRequested;

    public bool IsTitleStackParked(Guid id) => managed.TryGetValue(id, out var state) && state.ParkedInStack;

    public SizeD? ReadTilingMinimum(Guid id, DisplayMonitor? reference = null)
    {
        if (!IsRunning || !managed.TryGetValue(id, out var state) || state.Suspended) return null;
        reference ??= layout.Monitors.FirstOrDefault(monitor => SameDisplay(monitor.Identity, state.DisplayIdentity)) ?? layout.Primary;
        if (reference.EffectiveDpi is not { } dpi || ReadTrackingMinimum(state, dpi) is not { } pixels) return null;
        var mapper = Workspace.MapperFor(reference);
        var extent = mapper.PhysicalToViewport(new(pixels.Width, pixels.Height)) - mapper.PhysicalToViewport(PointD.Zero);
        return new(extent.X, extent.Y);
    }

    private SizeD? ReadTrackingMinimum(Managed state, uint dpi)
    {
        if (recovery is null) return null;
        var key = (state.RecoveryId, dpi);
        var now = DateTimeOffset.UtcNow;
        if (!trackingSizes.TryGetValue(key, out var cached) || cached.Expires <= now)
        {
            if (trackingSizes.Count >= 2048) trackingSizes.Clear();
            cached = (motion.ReadMinimumTrackingSize(recovery, state.RecoveryId, dpi), now.AddSeconds(5));
            trackingSizes[key] = cached;
        }
        return cached.Minimum;
    }

    // Focus and shell activation must select the tab before moving or activating its HWND.
    private bool RequestStackActivation(Guid id, bool activate) => StackActivationRequested?.Invoke(id, activate) == true;

    public string? RevealTilingWindow(Guid id, string? preferredDisplay, DateTimeOffset now)
    {
        if (!CanAcceptCameraNavigation || busy || HasPending || !managed.TryGetValue(id, out var state) || state.Suspended) return null;
        var window = Workspace.GetWindow(id);
        var matching = layout.Monitors.Where(monitor => Workspace.CanShowOn(window, monitor)).ToArray();
        var destination = matching.FirstOrDefault(monitor => SameDisplay(monitor.Identity, preferredDisplay))
            ?? matching.Where(monitor => AreasOverlap(window.Bounds, Workspace.CameraFor(monitor).Bounds))
                .OrderByDescending(monitor => monitor == ActiveDisplay).FirstOrDefault()
            ?? matching.FirstOrDefault(monitor => SameDisplay(monitor.Identity, state.DisplayIdentity))
            ?? matching.FirstOrDefault();
        if (destination is null || !SelectDisplay(destination.Identity)) return null;
        return AreasOverlap(window.Bounds, Workspace.CameraFor(destination).Bounds)
            || Navigate(FocusPosition(window.Bounds), now) ? destination.Identity : null;
    }

    public bool ActivateVisibleTilingWindow(Guid id)
    {
        if (!IsRunning || busy || HasPending || NavigationSuspended || !managed.TryGetValue(id, out var state)
            || state.Suspended || state.Parked || state.ParkedInStack) return false;
        activation = id;
        return CompleteActivation();
    }
}
