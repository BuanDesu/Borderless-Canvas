using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.App;

internal sealed class GameCommandDeck : Panel
{
    private readonly Button start, pause, overview, layout, more, back;
    private readonly ChromeButton composition = new() { Text = "构图工具", AccessibleName = "打开布局与翻页工具", TabStop = true, TabIndex = 0 };
    private readonly Label state = new() { Text = "画布未启动", AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, AccessibleRole = AccessibleRole.StatusBar };
    private readonly ChromeButton canvasMode = new() { Text = "无限画布", AccessibleName = "使用无限画布模式" };
    private readonly ChromeButton pageMode = new() { Text = "无限翻页", AccessibleName = "使用无限翻页模式" };
    private readonly Label modeLabel = new() { Text = "视窗模式", TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label tilingLabel = new() { Text = "自动平铺", TextAlign = ContentAlignment.MiddleLeft };
    private readonly ChromeButton navigation = new() { Text = "视角导航", AccessibleName = "展开视角导航" };
    private bool navigationOpen;
    internal event Action<bool>? ModeRequested;
    internal event Action? CompositionRequested;
    private readonly Dictionary<Button, Point> pad = [];
    internal IEnumerable<Button> NavigationButtons => pad.Keys.Append(back);
    internal GameCommandDeck(Button start, Button pause, Button overview, Button layout, Button more, Action<PointD> pan, Action home, Action previous)
    {
        this.start = start; this.pause = pause; this.overview = overview; this.layout = layout; this.more = more;
        DoubleBuffered = true; ResizeRedraw = true; Dock = DockStyle.Top; Height = 218;
        foreach (var button in new[] { start, pause, overview, layout, more }) { button.AutoSize = false; Controls.Add(button); }
        start.Text = "开始"; pause.Text = "暂停"; overview.Text = "空间总览";
        start.TabIndex = pause.TabIndex = 1; overview.TabIndex = 2; layout.TabIndex = 3; more.TabIndex = 4;
        start.AccessibleName = "开始画布"; pause.AccessibleName = "暂停并恢复"; overview.AccessibleName = "空间总览";
        ChromeTheme.Accent(start, ChromeTheme.Purple); ChromeTheme.Accent(pause, ChromeTheme.Purple);
        void Direction(string text, string name, Point slot, Action action)
        {
            var button = new ChromeButton { Text = text, AccessibleName = name, TabStop = true, TabIndex = 5 + pad.Count };
            button.Click += (_, _) => action(); pad.Add(button, slot); Controls.Add(button);
        }
        Direction("↑", "向上移动视角", new(1, 0), () => pan(new(0, -120)));
        Direction("←", "向左移动视角", new(0, 1), () => pan(new(-120, 0)));
        Direction("●", "返回原点", new(1, 1), home);
        Direction("→", "向右移动视角", new(2, 1), () => pan(new(120, 0)));
        Direction("↓", "向下移动视角", new(1, 2), () => pan(new(0, 120)));
        back = new ChromeButton { Text = "上一视角", AccessibleName = "上一视角", TabIndex = 5 + pad.Count }; back.Click += (_, _) => previous(); Controls.Add(back);
        more.Text = "更多操作";
        composition.Click += (_, _) => CompositionRequested?.Invoke();
        Controls.AddRange([composition, state, modeLabel, tilingLabel, canvasMode, pageMode, navigation]);
        navigation.Click += (_, _) =>
        {
            navigationOpen = !navigationOpen;
            navigation.AccessibleName = navigationOpen ? "收起视角导航" : "展开视角导航";
            PerformLayout();
        };
        PerformLayout();
        canvasMode.Click += (_, _) => ModeRequested?.Invoke(false);
        pageMode.Click += (_, _) => ModeRequested?.Invoke(true);
    }
    internal void SetComposition(string caption)
    {
        var text = string.IsNullOrWhiteSpace(caption) ? "构图工具" : caption;
        if (composition.Text == text) return;
        composition.Text = text;
        composition.AccessibleName = "打开布局与翻页工具 · " + text;
    }
    internal void SetRunning(bool running) { foreach (var button in pad.Keys) button.Enabled = running; back.Enabled = running; }
    internal void PresentState(bool running, bool recovery, bool paging, bool canChange, bool tiled, bool stacked)
    {
        var caption = recovery ? "窗口待恢复" : running ? "画布运行中" : "画布未启动";
        if (state.Text != caption) state.Text = caption;
        canvasMode.Enabled = pageMode.Enabled = canChange;
        canvasMode.SelectedChoice = !paging;
        pageMode.SelectedChoice = paging;
        layout.Text = tiled ? "已开启" : "未开启";
        tilingLabel.Text = tiled ? (stacked ? "主窗与堆叠" : "递归对半") : "自动平铺";
        canvasMode.Text = paging ? "无限画布" : "✓ 无限画布";
        pageMode.Text = paging ? "✓ 无限翻页" : "无限翻页";
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (back is null || ClientSize.Width <= 1) return;
        int Px(int n) => (int)Math.Round(n * DeviceDpi / 96d);
        var inset = Px(12);
        var gap = Px(5);
        var row = Px(34);
        var width = Math.Max(1, Width - 2 * inset);
        var narrow = width < Px(295);
        var labelWidth = narrow ? 0 : Math.Min(Px(118), width / 3);
        var right = inset + width;
        var primaryWidth = Math.Min(width / 2, Px(94));
        state.Bounds = new(inset + Px(14), 0, Math.Max(1, width - primaryWidth - Px(18)), row);
        start.Bounds = pause.Bounds = new(right - primaryWidth, 0, primaryWidth, row);
        var y = row + 2 * gap;
        modeLabel.Visible = tilingLabel.Visible = !narrow;
        modeLabel.Bounds = new(inset, y, labelWidth, row);
        var x = inset + labelWidth;
        var col = Math.Max(1, (width - labelWidth - gap) / 2);
        canvasMode.Bounds = new(x, y, col, row);
        pageMode.Bounds = new(x + col + gap, y, col, row);
        y += row + gap;
        tilingLabel.Bounds = new(inset, y, labelWidth, row);
        layout.Bounds = new(x, y, col, row);
        composition.Bounds = new(x + col + gap, y, col, row);
        y += row + 2 * gap;
        var third = Math.Max(1, (width - 2 * gap) / 3);
        overview.Bounds = new(inset, y, third, row);
        navigation.Bounds = new(inset + third + gap, y, third, row);
        more.Bounds = new(right - third, y, third, row);
        y += row + gap;
        foreach (var (button, slot) in pad)
        {
            button.Visible = navigationOpen;
            button.Bounds = new(inset + slot.X * row, y + slot.Y * row, row, row);
        }
        back.Visible = navigationOpen;
        back.Bounds = new(inset + 3 * row + gap, y + row, Math.Max(1, width - 3 * row - gap), row);
        var height = y + (navigationOpen ? 3 * row : 0);
        if (Height != height) Height = height;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(ChromeTheme.Panel);
        using var mark = new SolidBrush(ChromeTheme.Purple);
        var d = Math.Max(5, DeviceDpi / 12);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var divider = new Pen(ChromeTheme.MainPalette.Outline);
        e.Graphics.DrawLine(divider, 12, state.Bottom + 3, Width - 12, state.Bottom + 3);
        e.Graphics.DrawLine(divider, 12, layout.Bottom + 3, Width - 12, layout.Bottom + 3);
        e.Graphics.FillEllipse(mark, state.Left - d - 3, state.Top + (state.Height - d) / 2, d, d);
    }
}
