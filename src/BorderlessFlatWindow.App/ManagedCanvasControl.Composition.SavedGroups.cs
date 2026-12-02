using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Windows;
using BorderlessFlatWindow.Windows.WindowGroups;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private readonly string? savedGroupPath;

    private void ApplySavedWindowGroup(DisplayMonitor destination)
    {
        if (!CanArrange || savedGroupPath is null || session is not { } owner || layout?.Monitors.Contains(destination) != true) return;
        try
        {
            using var store = new JsonWindowGroupStore(savedGroupPath);
            var groups = store.Load();
            if (groups.Count == 0) { notice = "没有已保存的窗口组。"; return; }
            var windows = owner.GetLayoutCandidates().ToDictionary(window => window.Id);
            var tokens = windows.Keys.Select(id => (id, token: ApplicationMatch(owner, id)))
                .Where(item => item.token is not null).ToDictionary(item => item.id, item => item.token!);
            using var dialog = new Form
            {
                Text = "应用已保存窗口组", ClientSize = new(420, 242), FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, Padding = new(12),
                MinimizeBox = false, MaximizeBox = false
            };
            var choices = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "已保存窗口组" };
            choices.DisplayMember = nameof(WindowGroup.Name);
            choices.Items.AddRange(groups.Cast<object>().ToArray());
            var rows = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var slots = Enumerable.Range(1, 4).Select(index => new ComboBox
            {
                Width = 378, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = $"槽位 {index}"
            }).ToArray();
            rows.Controls.AddRange(slots);
            var apply = AddDialogButtons(dialog, "应用窗口组");
            dialog.Controls.Add(rows);
            dialog.Controls.Add(choices);
            choices.SelectedIndexChanged += (_, _) =>
            {
                var matching = ((WindowGroup)choices.SelectedItem!).Match(tokens);
                for (var i = 0; i < slots.Length; i++)
                {
                    var slot = slots[i];
                    slot.Items.Clear();
                    slot.Visible = i < matching.Count;
                    if (!slot.Visible) continue;
                    var match = matching[i];
                    slot.Items.Add(new ThrowChoice(Guid.Empty, match.SavedApplication && match.Candidates.Count == 0 ? "应用未打开 · 留空" : "留空"));
                    foreach (var id in match.Candidates) slot.Items.Add(new ThrowChoice(id, windows[id].Title));
                    slot.SelectedItem = slot.Items.Cast<ThrowChoice>().FirstOrDefault(choice => choice.Id == match.Default) ?? slot.Items[0];
                }
                UpdateConfirm();
            };
            foreach (var slot in slots) slot.SelectedIndexChanged += (_, _) => UpdateConfirm();
            Guid?[] Assignments(WindowGroup group) => slots.Take(group.Slots.Count).Select(slot =>
                slot.SelectedItem is ThrowChoice { Id: var id } && id != Guid.Empty ? (Guid?)id : null).ToArray();
            void UpdateConfirm()
            {
                if (choices.SelectedItem is not WindowGroup selected) { apply.Enabled = false; return; }
                var selectedIds = Assignments(selected).OfType<Guid>().ToArray();
                apply.Enabled = selectedIds.Length != 0 && selectedIds.Distinct().Count() == selectedIds.Length;
            }
            choices.SelectedIndex = 0;
            RhineWinForms.Apply(dialog);
            if (ShowCompositionDialog(dialog) != DialogResult.OK || choices.SelectedItem is not WindowGroup group
                || !ReferenceEquals(session, owner) || !CanArrange || layout?.Monitors.Contains(destination) != true) return;
            owner.Observe(RefreshManagedSnapshot(owner), WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow);
            if (!CanArrange || owner.PreviewLayout(destination, group.Template, Assignments(group)) is not { } plan)
            { notice = owner.Message; return; }
            var next = CopyTilings();
            var affected = plan.Targets.SelectMany(window => RemoveFromTrees(next, window.Id)).ToArray();
            var moves = plan.Targets.ToDictionary(window => window.Id,
                window => new TilingTarget(window.Bounds, destination.Identity, Force: true, CanvasId: window.CanvasId));
            if (PreviewTreeEdit(owner, next, affected, moves) is { } edit)
                ApplyTreeEdit(edit with { FloatWindows = moves.Keys.ToArray() });
        }
        catch (Exception error) when (Expected(error)) { notice = "无法应用保存的窗口组，已保留原文件。"; }
        finally { if (!IsDisposed && !Disposing) RefreshState(); }
    }
}
