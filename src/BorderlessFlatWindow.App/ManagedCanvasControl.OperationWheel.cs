using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Audio;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private sealed record WheelContext(WindowSwapTarget Source, PointD Origin, DisplayMonitor Display);
    private sealed record SwapSelection(WheelContext Start, WindowSwapTarget? Other = null, DisplayMonitor? OtherDisplay = null);
    private NativeWindowIdentity[] publishedOperationTargets = [];
    private WheelContext? wheelContext;
    private SwapSelection? swapSelection;
    private (WindowSwapTarget? Window, DisplayMonitor? Display) swapHover;
    private OperationWheelOverlay? operationWheel;
    private DropOutlineOverlay? swapSourceOutline, swapTargetOutline;
    private NavigationHud? swapHelp;

    private bool OperationSelectionActive => wheelContext is not null || swapSelection is not null;

    private bool HandleOperationWheelInput(NavigationInput input, DateTimeOffset now)
    {
        if (input.Kind is not (NavigationInputKind.OperationWheelStart or NavigationInputKind.OperationWheelMove
                or NavigationInputKind.OperationWheelEnd or NavigationInputKind.OperationWheelCancel
                or NavigationInputKind.SwapTargetMove or NavigationInputKind.SwapTargetSelect)) return false;
        if (input.Kind == NavigationInputKind.OperationWheelCancel || GlobalInputBlocked || HasOverviewWork
            || session is not { IsRunning: true, NavigationSuspended: false, HasNativeDrag: false, HasExplicitThrow: false } owner)
        {
            CancelOperationWheel();
            return true;
        }

        switch (input.Kind)
        {
            case NavigationInputKind.OperationWheelStart:
                gestures?.End(now);
                BeginOperationWheel(owner, input);
                break;
            case NavigationInputKind.OperationWheelMove when wheelContext?.Source.Identity == input.TargetIdentity:
                operationWheel?.Track(input.Position);
                break;
            case NavigationInputKind.OperationWheelEnd when wheelContext is { } context && input.TargetIdentity == context.Source.Identity:
                var action = operationWheel?.Track(input.Position) ?? OperationWheelAction.None;
                CancelOperationWheel();
                InvokeWheelAction(owner, context, action);
                break;
            case NavigationInputKind.SwapTargetMove:
            case NavigationInputKind.SwapTargetSelect:
                UpdateSwapSelection(owner, input);
                break;
        }
        return true;
    }

    private void BeginOperationWheel(ManagedCanvasSession owner, NavigationInput input)
    {
        CancelOperationWheel();
        if (input.TargetIdentity is not { } identity || owner.CaptureSwapTarget(identity, input.TargetId) is not { } source
            || owner.DisplayAt(input.Position) is not { } display) return;
        wheelContext = new(source, input.Position, display);
        var main = GetTilingMain(source.Window);
        var tiled = tilings.Values.Any(region => region.Enabled && region.Layout.Contains(source.Window));
        operationWheel ??= new();
        RhineAudioEngine.Play(RhineAudioCue.NavStep);
        operationWheel.Present(input.Position, display,
        [
            ("指定换位", true),
            ("与主窗互换", main is { } id && id != source.Window && owner.CaptureSwapTarget(id) is not null),
            ("投放到另屏", OtherOperationDisplay(display) is not null),
            (tiled ? "退出平铺" : "加入平铺", true),
            ("切换策略", main is not null || CurrentTiling(owner, display, source.World.Center) is { Region.Enabled: true }),
            ("撤销", tilingUndo is { Plan: null } || owner.CanUndoArrangement)
        ]);
    }

    private void InvokeWheelAction(ManagedCanvasSession owner, WheelContext context, OperationWheelAction action)
    {
        if (action == OperationWheelAction.None) { RhineAudioEngine.Play(RhineAudioCue.Back); return; }
        RhineAudioEngine.Play(RhineAudioCue.Confirm);
        if (action == OperationWheelAction.Undo)
        {
            UndoComposition();
            return;
        }
        var source = context.Source;
        if (owner.CaptureSwapTarget(source.Identity, source.Window) is null)
        {
            ReportWheelResult("窗口已关闭或暂时无法操作。", context.Display);
            return;
        }
        if (action is OperationWheelAction.Swap or OperationWheelAction.SwapMain)
        {
            var main = action == OperationWheelAction.SwapMain ? GetTilingMain(source.Window) : null;
            var other = main is { } id ? owner.CaptureSwapTarget(id) : null;
            if (action == OperationWheelAction.SwapMain && (other is null || other.Window == source.Window)) return;
            swapSelection = new(context, other, other is null ? null : owner.DisplayAt(other.Physical.ToRectD().Center));
            globalInput?.SetOperationSwapSource(source.Identity, source.Window);
            PresentSwapSelection(owner, swapSelection, other, swapSelection.OtherDisplay);
            TryCommitSwapSelection(owner);
            return;
        }
        if (!CanArrange)
        {
            ReportWheelResult("正在确认当前操作，请稍后重试。", context.Display);
            return;
        }
        switch (action)
        {
            case OperationWheelAction.SendToDisplay:
                SendOperationWindowToDisplay(owner, context);
                break;
            case OperationWheelAction.ToggleTiling:
                SetAutoTilingMembership(source.Window);
                break;
            case OperationWheelAction.ToggleStrategy:
                ToggleAutomaticStrategy(source.Window);
                break;
        }
    }

    private DisplayMonitor? OtherOperationDisplay(DisplayMonitor source) => layout?.Monitors
        .Where(monitor => !string.Equals(monitor.Identity, source.Identity, StringComparison.OrdinalIgnoreCase))
        .OrderBy(monitor =>
        {
            var distance = monitor.WorkArea.ToRectD().Center - source.WorkArea.ToRectD().Center;
            return distance.X * distance.X + distance.Y * distance.Y;
        })
        .ThenByDescending(monitor => monitor.IsPrimary)
        .ThenBy(monitor => monitor.Identity, StringComparer.OrdinalIgnoreCase).FirstOrDefault();

    private void SendOperationWindowToDisplay(ManagedCanvasSession owner, WheelContext context)
    {
        if (OtherOperationDisplay(context.Display) is not { } other) return;
        var target = PreviewExplicitTarget(owner, context.Source.Window, context.Origin, other.WorkArea.ToRectD().Center);
        if (target.Edit is not { } edit || !ApplyTreeEdit(edit))
        {
            ReportWheelResult(notice ?? target.Description, context.Display);
            return;
        }
        ShowCompositionFeedback("已投放，等待窗口确认", other);
    }

    private void UpdateSwapSelection(ManagedCanvasSession owner, NavigationInput input)
    {
        if (swapSelection is not { } selection) return;
        var other = input.TargetIdentity is { } identity ? owner.CaptureSwapTarget(identity, input.TargetId) : null;
        if (other?.Window == selection.Start.Source.Window) other = null;
        var display = other is null ? null : owner.DisplayAt(input.Position);
        if (input.Kind == NavigationInputKind.SwapTargetMove)
        {
            if (selection.Other is not null || swapHover == (other, display)) return;
            swapHover = (other, display);
        }
        if (input.Kind == NavigationInputKind.SwapTargetSelect && other is not null)
        {
            selection = selection with { Other = other, OtherDisplay = display };
            swapSelection = selection;
        }
        PresentSwapSelection(owner, selection, selection.Other ?? other, selection.OtherDisplay ?? display);
        if (input.Kind == NavigationInputKind.SwapTargetSelect) TryCommitSwapSelection(owner);
    }

    private void TryCommitSwapSelection(ManagedCanvasSession owner)
    {
        if (swapSelection is not { Other: { } other } selection) return;
        var source = selection.Start.Source;
        if (globalInput?.IsOperationSwapSource(source.Identity, source.Window) != true)
        {
            CancelOperationWheel();
            return;
        }
        if (!owner.CanPrepareSwap) return;
        CancelOperationWheel();
        var plan = owner.PreviewSwap(source, other);
        if (plan is null)
        {
            ReportWheelResult(owner.Message, selection.Start.Display);
            return;
        }
        var next = CopyTilings();
        var activeRegions = ActiveTilingRegions(owner).ToArray();
        foreach (var view in activeRegions)
        {
            var (key, region) = (view.Key, view.Region);
            var hasSource = region.Layout.Contains(source.Window);
            var hasOther = region.Layout.Contains(other.Window);
            if (!hasSource && !hasOther) continue;
            var tree = hasSource && hasOther ? region.Layout.Drop(source.Window, other.Window, TileDrop.Center)
                : hasSource ? region.Layout.ReplaceWindow(source.Window, other.Window)
                : region.Layout.ReplaceWindow(other.Window, source.Window);
            Guid ReplaceId(Guid window) => window == source.Window ? other.Window : window == other.Window ? source.Window : window;
            var stack = region.TitleStack;
            next[key] = region with
            {
                Layout = tree,
                ActiveStackWindow = region.ActiveStackWindow is { } active ? ReplaceId(active) : null,
                TitleStack = stack is null ? null : stack with { Windows = stack.Windows.Select(ReplaceId).ToArray(), ActiveWindow = ReplaceId(stack.ActiveWindow) },
            };
        }
        var floating = new[] { source.Window, other.Window }
            .Where(id => !activeRegions.Any(view => next[view.Key].Layout.Contains(id))).ToArray();
        if (!ApplyTreeEdit(new TreeEdit(next, plan, floating)))
        {
            ReportWheelResult(owner.Message, selection.Start.Display);
            return;
        }
        ShowCompositionFeedback("正在确认两扇窗口的换位", selection.Start.Display);
    }

    private void PresentSwapSelection(ManagedCanvasSession owner, SwapSelection selection, WindowSwapTarget? target, DisplayMonitor? display)
    {
        var start = selection.Start;
        swapSourceOutline ??= new();
        PresentSwapOutline(swapSourceOutline, start.Source, start.Display, "SWAP // SOURCE", phosphor: false);
        if (target is not null && display is not null)
        {
            swapTargetOutline ??= new();
            PresentSwapOutline(swapTargetOutline, target, display, "SWAP // TARGET", phosphor: true);
        }
        else swapTargetOutline?.Hide();
        var text = selection.Other is not null && !owner.CanPrepareSwap ? "已选择双方 · 等待当前操作 · Esc 取消"
            : target is null ? "点击另一扇受管窗口 · Esc 取消" : "点击确认交换两窗位置和尺寸 · Esc 取消";
        var area = start.Display.WorkArea;
        swapHelp ??= new();
        swapHelp.Present(caption: text, workArea: new(area.Left, area.Top, area.Width, area.Height),
            effectiveDpi: start.Display.EffectiveDpi);
    }

    private void PresentSwapOutline(DropOutlineOverlay outline, WindowSwapTarget target, DisplayMonitor display, string badge, bool phosphor)
    {
        var projected = mirrors.Values.FirstOrDefault(surface => surface.Visible
            && surface.Projection.WindowId == target.Window && string.Equals(surface.Projection.Display, display.Identity, StringComparison.OrdinalIgnoreCase));
        var physical = projected?.Projection.VisibleBounds ?? target.Physical;
        if (ClipToWork(physical, display) is { } shown) outline.Present(shown, badge, phosphor);
        else outline.Hide();
    }

    private void ReportWheelResult(string message, DisplayMonitor display)
    {
        notice = message;
        ShowCompositionFeedback(message, display);
    }

    private void RefreshOperationWheelState(bool available)
    {
        available = available && globalInput is not null && !HasOverviewWork
            && session is { IsRunning: true, NavigationSuspended: false };
        globalInput?.SetOperationWheelAvailable(available);
        var targets = available ? session!.OperationCandidates() : [];
        if (!publishedOperationTargets.SequenceEqual(targets))
        {
            publishedOperationTargets = targets.ToArray();
            globalInput?.SetOperationTargets(publishedOperationTargets);
        }
        if (!available || session is not { } owner || owner.HasNativeDrag || owner.HasExplicitThrow)
        {
            if (OperationSelectionActive) CancelOperationWheel();
            return;
        }
        if (wheelContext is { } wheel && owner.CaptureSwapTarget(wheel.Source.Identity, wheel.Source.Window) is null)
            CancelOperationWheel();
        if (swapSelection is not { } selection) return;
        var source = selection.Start.Source;
        if (owner.CaptureSwapTarget(source.Identity, source.Window) is null
            || selection.Other is { } other && owner.CaptureSwapTarget(other.Identity, other.Window) is null)
        {
            CancelOperationWheel();
            ReportWheelResult("窗口已关闭或暂时无法操作，换位已取消。", selection.Start.Display);
        }
        else TryCommitSwapSelection(owner);
    }

    private void CancelOperationWheel()
    {
        wheelContext = null;
        swapSelection = null;
        swapHover = default;
        globalInput?.SetOperationSwapSource(null);
        operationWheel?.Hide();
        swapHelp?.Hide();
        swapSourceOutline?.Hide();
        swapTargetOutline?.Hide();
    }

    private void DisposeOperationWheel()
    {
        CancelOperationWheel();
        operationWheel?.Dispose();
        swapHelp?.Dispose();
        swapSourceOutline?.Dispose();
        swapTargetOutline?.Dispose();
    }
}
