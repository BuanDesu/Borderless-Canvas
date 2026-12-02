using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private readonly Queue<WindowChange> nativeDragEvents = new();
    private readonly System.Windows.Forms.Timer nativeDragTimer = new() { Interval = 16 };
    private DropOutline? nativeDropOutline;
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
        nativeDropOutline.Present(destination);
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

    private sealed class DropOutline : Form
    {
        internal DropOutline()
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = TransparencyKey = Color.Magenta;
            DoubleBuffered = true;
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x080800A0; // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT
                return parameters;
            }
        }
        internal void Present(PixelRect target)
        {
            var rectangle = new Rectangle(target.Left, target.Top, target.Width, target.Height);
            if (Bounds != rectangle) Bounds = rectangle;
            if (!Visible) Show();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(SystemInformation.HighContrast ? SystemColors.Highlight : ChromeTheme.Purple, 4);
            if (ClientSize.Width > 5 && ClientSize.Height > 5)
                e.Graphics.DrawRectangle(pen, 2, 2, ClientSize.Width - 5, ClientSize.Height - 5);
        }
    }
}
