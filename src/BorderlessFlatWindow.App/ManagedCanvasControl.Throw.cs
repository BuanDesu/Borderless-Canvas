using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private sealed record ThrowGesture(Guid Window, NativeWindowIdentity Identity, PointD Origin);
    private ThrowGesture? throwGesture;
    private NavigationInput? deferredThrowEnd;
    private ThrowBadge? throwBadge;
    private DropOutlineOverlay? throwOutline;
    private NavigationHud? throwHud;
    private string? compositionFeedback;
    private DisplayMonitor? compositionFeedbackDisplay;

    private void HandleThrowInput(NavigationInput input, DateTimeOffset now)
    {
        if (session is not { IsRunning: true } owner || GlobalInputBlocked || HasOverviewWork)
        { CancelThrowGesture(); return; }
        if (input.Kind == NavigationInputKind.ThrowStart && input.TargetIdentity is { } identity)
        {
            CancelThrowGesture();
            var source = owner.DisplayAt(input.Position);
            if (source is null) return;
            SelectInputDisplay(input.ScreenAnchor, now);
            gestures?.End(now);
            using var icon = ApplicationIcon(identity);
            if (!owner.BeginExplicitThrow(identity, input.Position, out var id, input.TargetId)) return;
            throwGesture = new(id, identity, input.Position);
            throwBadge ??= new();
            throwBadge.SetApplication(icon ?? SystemIcons.Application);
            PresentThrow(input.Position, source, new(null, null, "将窗口拖到目标屏幕或槽位"));
            RefreshMirrors();
            return;
        }
        if (input.Kind == NavigationInputKind.ThrowCancel)
        { CancelThrowGesture(); return; }
        if (throwGesture is not { } active || input.TargetIdentity != active.Identity || !owner.HasExplicitThrow) return;
        if (owner.HasPending || owner.HasPageTransition)
        {
            if (input.Kind == NavigationInputKind.ThrowEnd) deferredThrowEnd = input;
            PresentThrow(input.Position, owner.DisplayAt(input.Position), new(null, null, "正在确认目标页"));
            return;
        }
        var target = PreviewExplicitTarget(owner, active.Window, active.Origin, input.Position);
        if (input.Kind == NavigationInputKind.ThrowMove)
        {
            PresentThrow(input.Position, owner.DisplayAt(input.Position), target);
            return;
        }
        if (input.Kind != NavigationInputKind.ThrowEnd) return;
        HideThrowPresentation();
        if (target.Edit is { Plan: { } plan } edit)
        {
            pendingTiling = edit;
            if (owner.CompleteExplicitThrow(plan, now))
            {
                if (owner.DisplayAt(input.Position) is { } display) ShowCompositionFeedback("已投放，等待窗口确认", display);
                return;
            }
            pendingTiling = null;
        }
        owner.CancelExplicitThrow(now);
        notice = "投放已取消，原布局保留。";
    }

    private void PresentThrow(PointD point, DisplayMonitor? display, TileDropPreview target)
    {
        if (display is null)
        {
            throwOutline?.Hide();
            throwHud?.Hide();
            throwBadge?.Follow(point, 96);
            return;
        }
        throwBadge?.Follow(point, display.EffectiveDpi ?? 96);
        if (target is { Edit: not null, Area: { } bounds })
        {
            throwOutline ??= new();
            throwOutline.Present(bounds, "THROW // TARGET", phosphor: true);
        }
        else throwOutline?.Hide();
        throwHud ??= new();
        var page = session is { } owner && owner.Workspace.IsPaged(display) ? PageCaption(owner, display) + " · " : "";
        var area = display.WorkArea;
        throwHud.Present(caption: page + target.Description, workArea: new(area.Left, area.Top, area.Width, area.Height),
            effectiveDpi: display.EffectiveDpi);
    }

    private void CancelThrowGesture()
    {
        HideThrowPresentation();
        if (session?.HasExplicitThrow == true) session.CancelExplicitThrow(DateTimeOffset.UtcNow);
    }

    private void HideThrowPresentation()
    {
        throwGesture = null;
        deferredThrowEnd = null;
        throwBadge?.Hide();
        throwOutline?.Hide();
        throwHud?.Hide();
    }

    private void DisposeThrowPresentation()
    {
        throwBadge?.Dispose(); throwBadge = null;
        throwOutline?.Dispose(); throwOutline = null;
        throwHud?.Dispose(); throwHud = null;
    }

    private void ShowCompositionFeedback(string caption, DisplayMonitor display)
    {
        compositionFeedback = caption;
        compositionFeedbackDisplay = display;
        lastNavigationFeedback = System.Diagnostics.Stopwatch.GetTimestamp();
        UpdateNavigationFeedback();
    }

    private static Icon? ApplicationIcon(NativeWindowIdentity identity)
    {
        if (!NativeWindowIdentityGuard.IsCurrent(identity)) return null;
        var hwnd = identity.Handle;
        foreach (var size in new nuint[] { 2, 0, 1 })
        {
            if (SendIconQuery(hwnd, 0x7F, size, 0, 0x23, 22, out var handle) != 0 && handle != 0
                && NativeWindowIdentityGuard.IsCurrent(identity))
            {
                try { return (Icon)Icon.FromHandle((nint)handle).Clone(); }
                catch (ArgumentException) { }
            }
        }
        try { return NativeWindowIdentityGuard.Executable(identity) is { } executable ? Icon.ExtractAssociatedIcon(executable) : null; }
        catch (Exception error) when (Expected(error)) { return null; }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendIconQuery(nint window, uint msg, nuint wParam, nint lParam, uint flags, uint timeout, out nuint result);

    private sealed class ThrowBadge() : LayeredOverlayForm(mouseTransparent: true)
    {
        private Icon? application;
        internal void SetApplication(Icon icon)
        {
            application?.Dispose();
            application = (Icon)icon.Clone();
            InvalidateLayer();
        }
        internal void Follow(PointD point, uint dpi)
        {
            var size = Math.Max(40, (int)Math.Round(52 * dpi / 96d));
            Bounds = new((int)point.X + 10, (int)point.Y + 10, size, size);
            if (!Visible) Show();
        }
        protected override void PaintOverlay(Graphics graphics, Size size)
        {
            var theme = Palette;
            var rect = new RectangleF(1f, 1f, size.Width - 2f, size.Height - 2f);
            RhineGdiPrimitives.DrawChamferedSurface(graphics, rect, theme.SurfaceGlass, theme.SignalAmberBright,
                Math.Max(4f, size.Width * 0.14f), 1.4f, theme.SignalAmberBright);
            if (application is null) return;
            var inset = Math.Max(7, size.Width / 5);
            graphics.DrawIcon(application, new(inset, inset, size.Width - 2 * inset, size.Height - 2 * inset));
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) application?.Dispose();
            base.Dispose(disposing);
        }
    }
}
