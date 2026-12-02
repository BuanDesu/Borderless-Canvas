using System.Globalization;
using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private void NameCurrentPage()
    {
        if (!CanArrange || session is not { } owner || !owner.Workspace.IsPaged(owner.ActiveDisplay)
            || CurrentTiling(owner, owner.ActiveDisplay) is not { } view) return;
        using var editor = new Form { Text = "命名页面", ClientSize = new(355, 110), FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, Padding = new(12), MinimizeBox = false, MaximizeBox = false };
        var field = new TextBox { Dock = DockStyle.Top, MaxLength = 80, Text = view.Region.Name, PlaceholderText = "页名（可留空）", AccessibleName = "页名" };
        AddDialogButtons(editor, "保存页名");
        editor.Controls.Add(field);
        editor.Shown += (_, _) => { field.Focus(); field.SelectAll(); };
        RhineWinForms.Apply(editor);
        if (ShowCompositionDialog(editor) != DialogResult.OK || !ReferenceEquals(owner, session)) return;
        var next = CopyTilings();
        next[view.Key] = view.Region with { Name = field.Text.Trim() };
        PublishTrees(next, null);
        RefreshState();
    }

    private sealed record ThrowChoice(Guid Id, string Title)
    { public override string ToString() => Title; }
    private sealed record MonitorChoice(DisplayMonitor Display, string Title)
    { public override string ToString() => Title; }

    private void ShowThrowDestination()
    {
        if (!CanArrange || session is not { } owner || layout is null) return;
        var candidates = owner.ThrowCandidates().Select(identity => owner.GetLayoutForeground(identity.Handle, identity)?.Id)
            .OfType<Guid>().ToHashSet();
        if (candidates.Count == 0) { notice = "当前没有可投放的普通窗口。"; RefreshState(); return; }
        using var editor = new Form { Text = "投放窗口", ClientSize = new(455, 247), FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, Padding = new(12), MinimizeBox = false, MaximizeBox = false };
        var items = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "要投放的窗口" };
        foreach (var window in owner.GetLayoutCandidates().Where(window => candidates.Contains(window.Id)))
            items.Items.Add(new ThrowChoice(window.Id, window.Title));
        if (items.Items.Count == 0) return;
        items.SelectedItem = items.Items.Cast<ThrowChoice>().FirstOrDefault(w => w.Id == CompositionFocus(owner)) ?? items.Items[0];
        var displays = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "目标屏幕" };
        for (var index = 0; index < layout.Monitors.Count; index++)
        {
            var display = layout.Monitors[index];
            displays.Items.Add(new MonitorChoice(display, $"屏幕 {index + 1}" + (display.IsPrimary ? " · 主屏" : "")));
        }
        var cell = new TextBox { Dock = DockStyle.Top, MaxLength = 45, PlaceholderText = "列, 行", AccessibleName = "远页坐标" };
        var hint = new RhineWrapLabel { Dock = DockStyle.Top, Height = 35 };
        var confirm = AddDialogButtons(editor, "投放");
        void UpdateTarget()
        {
            if (displays.SelectedItem is not MonitorChoice selected) return;
            var paged = owner.Workspace.IsPaged(selected.Display);
            cell.Enabled = paged;
            var page = owner.Workspace.PageFor(selected.Display);
            cell.Text = paged ? FormattableString.Invariant($"{page.Column}, {page.Row}") : "";
            hint.Text = paged ? "输入目标页的列和行，投放为浮动窗口。" : "把窗口投放到所选屏幕工作区中心。";
        }
        displays.SelectedIndexChanged += (_, _) => UpdateTarget();
        cell.TextChanged += (_, _) => confirm.Enabled = !cell.Enabled || TryParseCell(cell.Text, out _);
        editor.Controls.Add(hint); editor.Controls.Add(cell); editor.Controls.Add(displays); editor.Controls.Add(items);
        displays.SelectedItem = displays.Items.Cast<MonitorChoice>().First(choice => choice.Display == owner.ActiveDisplay);
        RhineWinForms.Apply(editor);
        if (ShowCompositionDialog(editor) != DialogResult.OK || !CanArrange || !ReferenceEquals(owner, session)
            || items.SelectedItem is not ThrowChoice chosen || displays.SelectedItem is not MonitorChoice target
            || owner.GetLayoutCandidates().FirstOrDefault(window => window.Id == chosen.Id) is not { } source) return;
        if (cell.Enabled && TryParseCell(cell.Text, out var destination))
            PreparePagePlacement(owner, source, target.Display, new(destination.Column, destination.Row, owner.Workspace.CanvasIdFor(target.Display)));
        else PrepareCenteredPlacement(owner, source, target.Display);
        RefreshState();
    }

    private static bool TryParseCell(string text, out CanvasPage page)
    {
        var fields = text.Split([',', '，'], StringSplitOptions.TrimEntries);
        if (fields.Length == 2 && long.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
            && long.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
        { page = new(x, y); return page.IsValid; }
        page = default; return false;
    }

    private void PreparePagePlacement(ManagedCanvasSession owner, CanvasWindow window, DisplayMonitor display, CanvasPage page)
    {
        var area = owner.Workspace.PageArea(page);
        var monitor = owner.Workspace.PageFor(display) == page ? display.Identity : null;
        var size = window.Bounds.Size;
        var bounds = new RectD(area.Center - new PointD(size.Width / 2, size.Height / 2), size);
        ApplyTreeEdit(PreviewTransfer(owner, window.Id, new(bounds, monitor, Force: true, CanvasId: page.CanvasId)));
    }

    private void PrepareCenteredPlacement(ManagedCanvasSession owner, CanvasWindow window, DisplayMonitor display)
    {
        var work = display.WorkArea;
        var centre = new PointD(work.Left + work.Width / 2d, work.Top + work.Height / 2d);
        var point = owner.Workspace.MapperFor(display).PhysicalToWorld(centre);
        var windowSize = window.Bounds.Size;
        var centered = new RectD(point - new PointD(windowSize.Width / 2, windowSize.Height / 2), windowSize);
        ApplyTreeEdit(PreviewTransfer(owner, window.Id, new(centered, display.Identity, Force: true,
            CanvasId: owner.Workspace.CanvasIdFor(display))));
    }

    private static RhineWinButton AddDialogButtons(Form dialog, string action)
    {
        var group = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, AutoSize = true };
        var confirm = new RhineWinButton { Text = action, DialogResult = DialogResult.OK, AutoSize = true, Tone = RhineWinButtonTone.PrimaryAmber };
        var cancel = new RhineWinButton { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        group.Controls.AddRange([confirm, cancel]); dialog.Controls.Add(group);
        dialog.AcceptButton = confirm; dialog.CancelButton = cancel;
        return confirm;
    }

    private DialogResult ShowCompositionDialog(Form dialog)
    {
        if (session is not { } owner || !CanArrange) return DialogResult.Cancel;
        EndNavigationForEditing();
        editingArrangement = true; owner.SuspendNavigation(true);
        RefreshState();
        try { return dialog.ShowDialog((Control?)FindForm() ?? this); }
        finally
        {
            owner.SuspendNavigation(false);
            editingArrangement = false;
            if (!IsDisposed && !Disposing) RefreshState();
        }
    }
}
