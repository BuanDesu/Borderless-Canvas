using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;

namespace BorderlessFlatWindow.App;

internal sealed partial class WindowLayoutDialog
{
    private readonly WindowGroupLibrary? groups;
    private readonly Func<IReadOnlyDictionary<Guid, string>>? readApplicationTokens;
    private IReadOnlyDictionary<Guid, string>? applicationTokens;
    private WindowGroup? activeGroup;
    private IReadOnlyList<WindowGroupSlot>? matchedSlots;
    private readonly ComboBox groupPicker = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "已保存窗口组" };
    private readonly RhineWinButton saveGroup = new() { Text = "保存窗口组…", AutoSize = true };
    private sealed record GroupChoice(WindowGroup? Group, string Label) { public override string ToString() => Label; }

    private Control BuildGroupSelectors()
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        row.ColumnStyles.Add(new(SizeType.Percent, 38)); row.ColumnStyles.Add(new(SizeType.Percent, 62));
        row.Controls.Add(monitors, 0, 0); row.Controls.Add(groupPicker, 1, 0);
        RefreshGroupList();
        groupPicker.SelectedIndexChanged += (_, _) =>
        {
            if (updating) return;
            if (groupPicker.SelectedItem is GroupChoice { Group: { } group }) LoadGroup(group);
            else if (activeGroup is not null) SelectTemplate(template);
        };
        saveGroup.Click += (_, _) => SaveCurrentGroup();
        return row;
    }

    private void RefreshGroupList()
    {
        var oldUpdating = updating;
        updating = true;
        try
        {
            groupPicker.Items.Clear();
            var choices = groups!.Groups.Select(group => new GroupChoice(group, group.Name)).ToArray();
            var placeholder = new GroupChoice(null, groups.CanWrite ? "已保存窗口组…" : "窗口组存储不可写");
            groupPicker.Items.Add(placeholder);
            groupPicker.Items.AddRange(choices);
            groupPicker.SelectedItem = choices.FirstOrDefault(choice => choice.Group?.Id == activeGroup?.Id) ?? placeholder;
            groupPicker.Enabled = choices.Length != 0;
        }
        finally { updating = oldUpdating; }
    }

    private IReadOnlyDictionary<Guid, string> ReadTokens()
        => applicationTokens ??= readApplicationTokens?.Invoke() ?? new Dictionary<Guid, string>();

    private void LoadGroup(WindowGroup group)
    {
        activeGroup = group;
        matchedSlots = group.Match(ReadTokens());
        SelectTemplate(group.Template, useGroup: true);
    }

    private void UpdateGroupStatus()
    {
        saveGroup.Enabled = groups?.CanWrite == true && template != WindowLayoutTemplate.Snap && assignments.Any(id => id is not null);
        if (matchedSlots is not { } matches) return;
        var missing = matches.Count(slot => slot.SavedApplication && slot.Candidates.Count == 0);
        var ambiguous = matches.Where((slot, index) => slot.Default is null && slot.Candidates.Count > 0 && assignments[index] is null).Count();
        if (missing > 0 || ambiguous > 0)
            status.Text += $"\n{missing} 个应用缺失，{ambiguous} 个槽位待手选。";
    }

    private void SaveCurrentGroup()
    {
        if (groups?.CanWrite != true || template == WindowLayoutTemplate.Snap) return;
        var tokens = ReadTokens();
        var saved = assignments.Select(id => id is { } window ? tokens.GetValueOrDefault(window) : null).ToArray();
        if (assignments.Where((id, index) => id is not null && saved[index] is null).Any())
        { status.Text = "无法读取所选窗口的应用信息，窗口组未保存。"; return; }
        using var editor = new Form
        {
            Text = "保存窗口组", ClientSize = new(350, 115), Font = Font, TopMost = TopMost,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent
        };
        var name = new TextBox { Dock = DockStyle.Top, PlaceholderText = "窗口组名称", AccessibleName = "窗口组名称", MaxLength = 80 };
        var save = new RhineWinButton { Text = "保存", DialogResult = DialogResult.OK, AutoSize = true, Enabled = false, Tone = RhineWinButtonTone.PrimaryAmber };
        var cancel = new RhineWinButton { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        actions.Controls.AddRange([save, cancel]); editor.Controls.Add(actions); editor.Controls.Add(name);
        editor.Padding = new(12); editor.AcceptButton = save; editor.CancelButton = cancel;
        name.TextChanged += (_, _) => save.Enabled = !string.IsNullOrWhiteSpace(name.Text);
        RhineWinForms.Apply(editor);
        if (editor.ShowDialog(this) == DialogResult.OK) SaveGroup(name.Text, saved);
    }

    private bool SaveGroup(string name, string?[] tokens)
    {
        try
        {
            var group = new WindowGroup(Guid.NewGuid(), name, template, tokens);
            var saved = groups!.Add(group);
            RefreshGroupList();
            UpdateGroupStatus();
            status.Text = saved ? $"已保存窗口组“{group.Name}”。" : groups.Error;
            return saved;
        }
        catch (ArgumentException error)
        { status.Text = error.Message; return false; }
    }
}
