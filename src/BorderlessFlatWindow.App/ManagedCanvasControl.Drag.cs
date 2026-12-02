using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private readonly Queue<WindowChange> nativeDragEvents = new();
    private readonly System.Windows.Forms.Timer nativeDragTimer = new() { Interval = 16 };
    private DropOutlineOverlay? nativeDropOutline;
    private ThrowBadge? nativeDragBadge;
    private NativeWindowIdentity? nativeDragBadgeIdentity;
    private long presentedNativeDragRevision = -1;

    private WindowCatalogSnapshot ApplyNativeDragEvents(WindowCatalogSnapshot snapshot)
    {
        var owner = session;
        while (nativeDragEvents.TryDequeue(out var change))
        {
            if (owner?.IsRunning != true) continue;
            if (change.Kind == WindowChangeKind.MoveStarted
                && (globalInput?.PrimaryPressAt(change.Handle, change.EventTime) ?? change.Pointer) is { } pointer)
            {
                gestures?.End(DateTimeOffset.UtcNow);
                owner.BeginNativeDrag(change.Handle, pointer, change.EventTime);
            }
            else if (change.Kind == WindowChangeKind.MoveEnded && owner.NativeDragTarget?.Handle == change.Handle)
            {
                // The catalog may still contain the last coalesced intermediate location.
                catalog.RefreshWindow(change.Handle);
                snapshot = catalog.Current;
                owner.FinishNativeDrag(change.Handle, change.Pointer, change.EventTime, globalInput?.LastEscapeAt ?? 0,
                    snapshot, DateTimeOffset.UtcNow, globalInput?.PrimaryReleaseAt(change.Handle, change.EventTime));
            }
        }
        if (owner?.HasNativeDrag == true && !desktopTransitionPending && !HasOverviewWork)
        {
            if (!nativeDragTimer.Enabled) nativeDragTimer.Start();
            PresentDragOutline();
        }
        else HideDragOutline();
        return snapshot;
    }

    private void PresentDragOutline()
    {
        if (session is not { HasNativeDrag: true } owner || GlobalInputBlocked || HasOverviewWork || IsDisposed)
        { HideDragOutline(); return; }
        if (CompleteMissedNativeDragRelease(owner)) { HideDragOutline(); RefreshState(); return; }
        var pointer = Cursor.Position;
        var physical = new PointD(pointer.X, pointer.Y);
        var preview = owner.NativeDragPreview(physical, globalInput?.LastEscapeAt ?? 0);
        if (owner.NativeFoldedIdentity is { } folded)
        {
            nativeDragBadge ??= new();
            if (folded != nativeDragBadgeIdentity)
            {
                using var icon = ApplicationIcon(folded);
                nativeDragBadge.SetApplication(icon ?? SystemIcons.Application);
                nativeDragBadgeIdentity = folded;
            }
            nativeDragBadge.Follow(physical, owner.DisplayAt(physical)?.EffectiveDpi ?? 96);
        }
        else nativeDragBadge?.Hide();
        if (presentedNativeDragRevision != owner.NativeDragVisualRevision)
        {
            presentedNativeDragRevision = owner.NativeDragVisualRevision;
            RefreshMirrors();
        }
        if (preview is not { } destination)
        { nativeDropOutline?.Hide(); return; }
        nativeDropOutline ??= new();
        nativeDropOutline.Present(destination, "DROP // FLOAT");
    }

    private bool CompleteMissedNativeDragRelease(BorderlessFlatWindow.Application.Management.ManagedCanvasSession owner)
    {
        var clock = Environment.TickCount64;
        if (owner.NativeDragTarget is not { } drag || globalInput is null
            || globalInput.PrimaryReleaseAt(drag.Handle, clock) is not { } release || release.Time < drag.Started
            || clock - release.Time < 225 || !GlobalNavigationInput.CanTransferPointerWindow()) return false;
        catalog.RefreshWindow(drag.Handle);
        owner.FinishNativeDrag(drag.Handle, release.Pointer, clock, globalInput.LastEscapeAt, catalog.Current, DateTimeOffset.UtcNow, release);
        return !owner.HasNativeDrag;
    }

    private void HideDragOutline()
    {
        nativeDragTimer.Stop();
        nativeDropOutline?.Hide();
        nativeDragBadge?.Hide();
        nativeDragBadgeIdentity = null;
        presentedNativeDragRevision = -1;
    }

    private void DisposeNativeDragPresentation()
    {
        nativeDragBadge?.Dispose();
        nativeDragBadge = null;
    }
}
