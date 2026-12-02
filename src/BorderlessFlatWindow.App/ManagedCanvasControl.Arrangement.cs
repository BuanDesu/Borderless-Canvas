using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private bool editingArrangement;
    private readonly ChromeButton layoutButton = new() { Text = "自动平铺", AccessibleName = "切换当前区域自动平铺" };
    private NativeWindowIdentity? lastLayoutForeground;
    private bool CanArrange => CanUsePanelCommands && !GlobalInputBlocked && !HasOverviewWork
        && session is { IsRunning: true, IsBusy: false, HasPending: false, HasNativeDrag: false, HasExplicitThrow: false, HasPageTransition: false };

    private void InitializeArrangementMenu()
    {
        var menu = new ToolStripMenuItem("整理");
        var undo = new ToolStripMenuItem("撤销构图", null, (_, _) => UndoComposition());
        var displays = new ToolStripMenuItem("移到相邻屏幕");
        menu.DropDownItems.AddRange([undo, displays]);
        foreach (var (name, direction) in new (string, DisplayDirection)[]
        {
            ("向左", DisplayDirection.Left), ("向右", DisplayDirection.Right),
            ("向上", DisplayDirection.Up), ("向下", DisplayDirection.Down)
        }) displays.DropDownItems.Add(name, null, (_, _) => MoveToAdjacentDisplay(direction));
        ChromeTheme.StyleMenu(menu.DropDown);
        ChromeTheme.StyleMenu(displays.DropDown);
        moreMenu.Items.Add(menu);
        moreMenu.Opening += (_, _) =>
        {
            undo.Enabled = CanArrange && (tilingUndo is { Plan: null } || session!.CanUndoArrangement);
            displays.Visible = layout?.Monitors.Count > 1;
            displays.Enabled = CanArrange && lastLayoutForeground is not null;
        };
    }

    private void RememberLayoutForeground(WindowCatalogSnapshot snapshot, nint foreground)
    {
        if (session?.GetLayoutForeground(foreground) is not null
            && snapshot.Entries.FirstOrDefault(entry => entry.Observation.Handle == foreground)?.Observation.Identity is { } identity)
            lastLayoutForeground = identity;
    }

    private void MoveToAdjacentDisplay(DisplayDirection direction)
    {
        if (!CanArrange || session is not { } owner) return;
        try
        {
            EndNavigationForEditing();
            reading = true;
            owner.Observe(RefreshManagedSnapshot(owner), WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow);
            if (!owner.IsRunning || owner.HasPending || desktopTransitionPending) return;
            if (lastLayoutForeground is not { } identity || owner.GetLayoutForeground(identity.Handle, identity) is not { } current)
            { notice = "请先选择一个可移动的受管普通窗口。"; return; }
            if (owner.PreviewDisplayMove(current.Id, direction) is not { } plan)
            { notice = owner.Message; return; }
            ApplyTreeEdit(PreviewTransfer(owner, plan, current.Id));
        }
        catch (Exception error) when (Expected(error)) { owner.Pause($"移窗未完成，已暂停恢复：{error.Message}"); notice = owner.Message; }
        finally { reading = false; if (!IsDisposed && !Disposing) RefreshState(); }
    }
}
