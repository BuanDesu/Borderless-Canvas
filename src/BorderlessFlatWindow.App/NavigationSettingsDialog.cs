using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class NavigationSettingsDialog : Form
{
    internal DialogResult ShowFor(Control anchor)
    {
        var host = anchor.FindForm(); TopMost = host?.TopMost == true;
        return ShowDialog(host ?? (IWin32Window)anchor);
    }
    private readonly bool showWithoutActivation;
    protected override bool ShowWithoutActivation => showWithoutActivation;
    private readonly CheckBox vertical = new() { Text = "Ctrl＋Alt＋滚轮纵向平移", AutoSize = true };
    private readonly CheckBox horizontal = new() { Text = "Ctrl＋Alt＋Shift＋滚轮横向平移", AutoSize = true };
    private readonly CheckBox drag = new() { Text = "左右双键拖动画布", AutoSize = true };
    private readonly NumericUpDown pointerSpeed = new() { Name = "PointerSpeed", Minimum = .25m, Maximum = 4, Increment = .25m, DecimalPlaces = 2, Width = 110 };
    private readonly NumericUpDown distance = new() { Name = "WheelDistance", Minimum = 30, Maximum = 600, Increment = 30, Width = 110 };
    private readonly ComboBox operationWheel = new() { Name = "OperationWheelModifiers", DropDownStyle = ComboBoxStyle.DropDownList, Width = 225 };
    private readonly List<(ComboBox Modifier, ComboBox Key)> bindingFields = [];
    private readonly Label error = new() { AutoSize = false, Height = 70, Dock = DockStyle.Bottom, Padding = new(18, 6, 18, 6), Visible = false };
    private sealed record KeyOption(uint Key, string Label) { public override string ToString() => Label; }
    private static readonly uint[] ModifierOptions = [0, 3, 7, 11, 15];
    private static readonly uint[] OperationWheelOptions = [3, 6, 7, 0];
    private readonly KeyChord legacyLayoutChord;

    internal NavigationKeyBindings Bindings
    {
        get
        {
            var values = bindingFields.Select(pair => new KeyChord(ModifierOptions[pair.Modifier.SelectedIndex], ((KeyOption)pair.Key.SelectedItem!).Key)).ToArray();
            return new()
            {
                Overview = values[0], Crosshair = values[1], Touch = values[2], Pin = values[3], Home = values[4], Back = values[5],
                Layout = legacyLayoutChord,
                CyclePrevious = values[6], CycleNext = values[7], PageLeft = values[8], PageRight = values[9], PageUp = values[10], PageDown = values[11],
                OperationWheelModifiers = OperationWheelOptions[operationWheel.SelectedIndex]
            };
        }
    }

    internal NavigationInputOptions Options => new(vertical.Checked, horizontal.Checked, drag.Checked, (int)distance.Value, (double)pointerSpeed.Value);

    internal NavigationSettingsDialog(NavigationInputOptions options, NavigationKeyBindings? bindings = null, bool showWithoutActivation = false, Func<NavigationKeyBindings, string?>? tryBindings = null)
    {
        this.showWithoutActivation = showWithoutActivation;
        Text = "CALIBRATION // 导航与键位标定"; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        ClientSize = new(570, 570); bindings ??= NavigationKeyBindings.Default;
        legacyLayoutChord = bindings.Layout;
        vertical.Checked = options.VerticalWheel; horizontal.Checked = options.HorizontalWheel; drag.Checked = options.TwoButtonDrag;
        distance.Value = options.WheelDistance;
        pointerSpeed.Value = (decimal)options.PointerSpeed;
        operationWheel.Items.AddRange(OperationWheelOptions.Select(GlobalNavigationInput.DescribeOperationWheel).Cast<object>().ToArray());
        operationWheel.SelectedIndex = Array.IndexOf(OperationWheelOptions, bindings.OperationWheelModifiers);

        var content = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new(18), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        content.Controls.AddRange([vertical, horizontal, drag, new Label { Text = "准星灵敏度", AutoSize = true, Margin = new(0, 8, 0, 2) }, pointerSpeed,
            new Label { Text = "每格滚轮移动距离（画布单位）", AutoSize = true, Margin = new(0, 8, 0, 2) }, distance,
            new Label { Text = "受管窗口的操作轮盘", AutoSize = true, Margin = new(0, 8, 0, 2) }, operationWheel,
            new Label { Text = "按住所选组合，移动后松开执行。若与外部工具的鼠标手势冲突，可在这里更换组合。", AutoSize = true, MaximumSize = new(490, 0), Margin = new(0, 8, 0, 0) },
            new Label { Text = "Ctrl＋中键切换准星。Ctrl＋Alt＋左键拖动投放窗口。", AutoSize = true, Margin = new(0, 4, 0, 0) },
            new Label { Text = "关闭某项后，对应输入直接交给应用；设置保存在本机，下次启动保留。", AutoSize = true, Margin = new(0, 10, 0, 0) }]);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var gestures = new TabPage("手势"); gestures.Controls.Add(content); tabs.TabPages.Add(gestures);
        var keys = new TabPage("快捷键") { AutoScroll = true }; tabs.TabPages.Add(keys);

        var rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14), ColumnCount = 3 };
        rows.ColumnStyles.Add(new(SizeType.Absolute, 100)); rows.ColumnStyles.Add(new(SizeType.Absolute, 205)); rows.ColumnStyles.Add(new(SizeType.Absolute, 160));
        var names = new[] { "空间总览", "准星模式", "触控模式", "切换便签", "返回原点", "上一视角",
            "上一窗", "下一窗", "向左翻页", "向右翻页", "向上翻页", "向下翻页" };
        var chords = new[] { bindings.Overview, bindings.Crosshair, bindings.Touch, bindings.Pin, bindings.Home, bindings.Back,
            bindings.CyclePrevious, bindings.CycleNext, bindings.PageLeft, bindings.PageRight, bindings.PageUp, bindings.PageDown };
        for (var row = 0; row < chords.Length; row++)
        {
            var modifier = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 195, Margin = new(3, 6, 3, 6), Name = "BindingModifier" + row };
            modifier.Items.AddRange(["无（仅原点 / 返回）", "Ctrl+Alt", "Ctrl+Alt+Shift", "Ctrl+Win+Alt", "Ctrl+Win+Alt+Shift"]);
            modifier.SelectedIndex = Array.IndexOf(ModifierOptions, chords[row].Modifiers);
            var key = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new(3, 6, 3, 6), Name = "BindingKey" + row };
            foreach (var code in Enumerable.Range(0x41, 26).Concat(Enumerable.Range(0x30, 10)).Concat(Enumerable.Range(0x70, 11).Where(code => code != 0x73))
                .Concat([0xDB, 0xDD, 0x24, 0x08, 0x25, 0x26, 0x27, 0x28]))
                key.Items.Add(new KeyOption((uint)code, GlobalNavigationInput.Describe(new(0, (uint)code))));
            key.SelectedItem = key.Items.Cast<KeyOption>().Single(option => option.Key == chords[row].Key);
            rows.Controls.Add(new Label { Text = names[row], AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(3, 6, 3, 6) }, 0, row);
            rows.Controls.Add(modifier, 1, row); rows.Controls.Add(key, 2, row); bindingFields.Add((modifier, key));
        }
        keys.Controls.Add(new Label { Dock = DockStyle.Top, AutoSize = true, MaximumSize = new(520, 0), Padding = new(18, 8, 18, 8), Text = "全局组合使用 Ctrl+Alt（可加 Shift），翻页还可使用 Win 和方向键。\nHome / Backspace 仅在画布导航时生效。Tab 总览与 Esc 退出保留。" });
        keys.Controls.Add(rows);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, Padding = new(8), FlowDirection = FlowDirection.RightToLeft };
        var save = new RhineWinButton { Text = "保存", Tone = RhineWinButtonTone.PrimaryAmber, Size = new(96, 36) };
        save.Click += (_, _) =>
        {
            try
            {
                var value = Bindings; value.Validate();
                if (tryBindings?.Invoke(value) is { } failure) { error.Text = failure; error.Visible = true; tabs.SelectedTab = keys; return; }
                DialogResult = DialogResult.OK;
            }
            catch (ArgumentException failure) { error.Text = failure.Message; error.Visible = true; tabs.SelectedTab = keys; }
        };
        var cancel = new RhineWinButton { Text = "取消", DialogResult = DialogResult.Cancel, Size = new(96, 36) };
        actions.Controls.AddRange([save, cancel]); Controls.Add(tabs); Controls.Add(error); Controls.Add(actions); AcceptButton = save; CancelButton = cancel;
        RhineWinForms.Apply(this);
        error.ForeColor = RhineTheme.Current.SignalAlert;
    }
}
