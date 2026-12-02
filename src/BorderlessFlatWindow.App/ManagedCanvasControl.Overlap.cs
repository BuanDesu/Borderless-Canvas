using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private readonly Dictionary<(Guid Window, string Display), MirrorSurface> mirrors = [];
    private GlobalNavigationInput.MirrorPress? pendingMirrorPress;
    private nint mirrorForeground;
    private bool updatingMirrors;

    private bool CanMirror => IsHandleCreated && !IsDisposed && !Disposing && !GlobalInputBlocked && overview is null && !openingOverview && !overviewRequested
        && touchNavigation is null && globalInput is { State.Crosshair: false }
        && session?.IsRunning == true && FindForm() is MainForm { IsTransparentFixture: false };

    private void RefreshMirrors()
    {
        if (updatingMirrors) return;
        RefreshTitleStacks();
        if (!CanMirror || session is not { } owner)
        { CloseMirrors(); return; }
        var projections = owner.MirrorProjections();
        var keys = projections.Select(projection => (projection.WindowId, projection.Display)).ToHashSet();
        var foreground = WindowEventListener.ForegroundWindow;
        var stackingChanged = foreground != mirrorForeground;
        mirrorForeground = foreground;
        updatingMirrors = true;
        try
        {
            foreach (var key in mirrors.Keys.Where(key => !keys.Contains(key)).ToArray())
            { mirrors[key].Dispose(); mirrors.Remove(key); }
            foreach (var projection in projections)
            {
                var key = (projection.WindowId, projection.Display);
                if (!mirrors.TryGetValue(key, out var surface))
                {
                    surface = new MirrorSurface();

                    mirrors.Add(key, surface);
                }
                if (!surface.TryPresent(projection, stackingChanged))
                { surface.Dispose(); mirrors.Remove(key); }
            }
        }
        finally { updatingMirrors = false; }
        globalInput?.SetMirrorSurfaces(Handle, mirrors.Values.Where(surface => surface.Visible && surface.Projection.AllowsHandoff)
            .ToDictionary(surface => surface.Handle, surface => surface.Projection));

        if (pendingMirrorPress is not { } press) return;
        if (globalInput?.ReadMirrorPress(press.Token) is null)
        { pendingMirrorPress = null; return; }
        if (!owner.IsMirrorOnDisplay(press.Projection)) return;
        pendingMirrorPress = null;
        owner.SelectDisplay(press.Projection.Display);
        globalInput.CompleteMirrorPress(press.Token);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == GlobalNavigationInput.MirrorPressMessage)
        {
            BeginMirrorPress(message.WParam);
            return;
        }
        base.WndProc(ref message);
    }

    private void BeginMirrorPress(nint token)
    {
        if (globalInput?.ReadMirrorPress(token) is not { } press) return;
        if (!CanMirror || session is not { } owner || press.Foreground != WindowEventListener.ForegroundWindow
            || !(owner.IsHandoffPending(press.Projection) || owner.IsMirrorOnDisplay(press.Projection)
                || mirrors.TryGetValue((press.Projection.WindowId, press.Projection.Display), out var surface)
                    && !surface.IsDisposed && surface.Visible && surface.Handle == press.Surface
                    && surface.Projection == press.Projection && owner.TryHandoffMirror(press.Projection, DateTimeOffset.UtcNow)))
        {
            globalInput.AbandonMirrorPress(token);
            return;
        }
        pendingMirrorPress = press;
        RefreshState();
    }

    private Guid? ThrowWindowAt(PointD physical)
    {
        var hit = WindowFromPoint(new Point(checked((int)physical.X), checked((int)physical.Y)));
        if (hit == 0 || session is null) return null;
        var root = GetAncestor(hit, 2);
        foreach (var surface in mirrors.Values)
            if (surface.IsHandleCreated && surface.Visible && surface.Handle == root)
                return surface.Projection.WindowId;
        return session.GetLayoutForeground(root)?.Id;
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    private void CloseMirrors()
    {
        if (pendingMirrorPress is { } press) globalInput?.AbandonMirrorPress(press.Token);
        pendingMirrorPress = null;
        globalInput?.SetMirrorSurfaces(0, new Dictionary<nint, CanvasMirror>());
        foreach (var surface in mirrors.Values) surface.Dispose();
        mirrors.Clear();
        mirrorForeground = 0;
    }

    private sealed class MirrorSurface : Form
    {
        private IOverviewPreview? thumbnail;
        internal CanvasMirror Projection { get; private set; } = null!;



        internal MirrorSurface()
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            BackColor = BorderlessFlatWindow.Presentation.DesignSystem.RhineTheme.Current.SurfaceElevated;
        }

        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000080; // NOACTIVATE | TOOLWINDOW
                return parameters;
            }
        }

        internal bool TryPresent(CanvasMirror projection, bool restack)
        {
            var recreate = thumbnail is null || Projection.Identity != projection.Identity;
            var moved = Projection != projection;
            if (recreate)
            {
                thumbnail?.Dispose();
                thumbnail = new DwmOverviewPreviewPort(Handle).Create(projection.Identity);
                if (thumbnail?.SourceSize is null) return false;
            }
            Projection = projection;
            var target = projection.VisibleBounds;
            Enabled = projection.AllowsHandoff;
            if (recreate || moved)
            {
                if (!thumbnail!.Update(new PixelRect(0, 0, target.Width, target.Height), projection.SourceFraction, 255)) return false;
            }
            if (!Visible)
            {
                Bounds = new(target.Left, target.Top, target.Width, target.Height);
                Show();
                restack = true;
            }
            return !(moved || restack) || SetWindowPos(Handle, projection.Identity.Handle, target.Left, target.Top,
                target.Width, target.Height, 0x0610); // NOACTIVATE | NOOWNERZORDER | NOSENDCHANGING
        }



        protected override void Dispose(bool disposing)
        {
            if (disposing) { thumbnail?.Dispose(); thumbnail = null; }
            base.Dispose(disposing);
        }
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    }
}
