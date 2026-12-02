using System.ComponentModel;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Ports;

namespace BorderlessFlatWindow.App;

internal sealed class DisplayDiagnosticsControl : UserControl
{
    private readonly IDesktopDisplayCatalog catalog;
    private readonly Action<DisplayLayout> onRead;
    private readonly ListView list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
    private readonly WrapLabel summary = new() { Dock = DockStyle.Top, Padding = new(10) };
    internal event Action<string>? ReadFailed;

    internal DisplayDiagnosticsControl(IDesktopDisplayCatalog catalog, Action<DisplayLayout> onRead)
    {
        this.catalog = catalog;
        this.onRead = onRead;
        list.Columns.Add("显示器", 140);
        list.Columns.Add("主屏", 60);
        list.Columns.Add("屏幕物理边界（左上 / 右下）", 290);
        list.Columns.Add("可用工作区（左上 / 右下）", 290);
        list.Columns.Add("有效 DPI", 160);
        var refresh = new ChromeButton { Text = "刷新显示器（只读）", AutoSize = true };
        refresh.Click += (_, _) => RefreshDisplays();
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new(6) };
        actions.Controls.Add(refresh);
        var explanation = new WrapLabel
        {
            Dock = DockStyle.Bottom,
            Height = 112,
            Padding = new(10),
            Text = "每屏使用 Windows 工作区和系统缩放。世界坐标按 96 DPI 逻辑单位记录，屏幕物理坐标允许负数。\n每块屏幕有独立相机和返回记录，窗口共享同一套世界坐标。"
        };
        Controls.Add(list); Controls.Add(summary); Controls.Add(actions); Controls.Add(explanation);
    }

    internal bool RefreshDisplays()
    {
        try
        {
            var layout = catalog.ReadDisplays();
            onRead(layout);
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (var monitor in layout.Monitors.OrderByDescending(monitor => monitor.IsPrimary))
                    list.Items.Add(new ListViewItem([
                        monitor.DeviceName, monitor.IsPrimary ? "是" : "—", BoundsText(monitor.Bounds),
                        BoundsText(monitor.WorkArea), monitor.EffectiveDpi is { } dpi ? $"{dpi} ({dpi / 96d:P0})" : "未知"
                    ]));
            }
            finally { list.EndUpdate(); }
            summary.Text = $"{layout.Monitors.Count} 个显示器 · {layout.BaselineDescription}\n{layout.CapturedAt.ToLocalTime():HH:mm:ss} · 手动快照；配置变化后请刷新";
            return true;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or ArgumentException)
        {
            summary.Text = $"读取失败，保留上次结果：{exception.Message}";
            ReadFailed?.Invoke("显示配置读取失败；请在设备诊断中重新检查后再开始画布。");
            return false;
        }
    }

    private static string BoundsText(BorderlessFlatWindow.Core.Geometry.PixelRect rectangle) =>
        $"({rectangle.Left}, {rectangle.Top})–({rectangle.Right}, {rectangle.Bottom})";
}
