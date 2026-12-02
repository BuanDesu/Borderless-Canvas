using System.ComponentModel;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Ports;
using BorderlessFlatWindow.Presentation.Views;

namespace BorderlessFlatWindow.App;

internal sealed class DisplayController
{
    private readonly IDesktopDisplayCatalog catalog;
    private readonly Action<DisplayLayout> onRead;

    internal string Summary { get; private set; } = "";
    internal string Failure { get; private set; } = "";
    internal IReadOnlyList<TerminalDisplayEntry> Rows { get; private set; } = [];
    internal event Action<string>? ReadFailed;

    internal DisplayController(IDesktopDisplayCatalog catalog, Action<DisplayLayout> onRead)
    {
        this.catalog = catalog;
        this.onRead = onRead;
    }

    internal bool RefreshDisplays()
    {
        try
        {
            var layout = catalog.ReadDisplays();
            Failure = "";
            onRead(layout);
            Rows = layout.Monitors.OrderByDescending(monitor => monitor.IsPrimary)
                .Select(monitor => new TerminalDisplayEntry(
                    monitor.DeviceName,
                    monitor.IsPrimary,
                    BoundsText(monitor.Bounds),
                    BoundsText(monitor.WorkArea),
                    monitor.EffectiveDpi is { } dpi ? $"{dpi} ({dpi / 96d:P0})" : "未知"))
                .ToArray();
            Summary = $"{layout.Monitors.Count} 个显示器 · {layout.BaselineDescription} · {layout.CapturedAt.ToLocalTime():HH:mm:ss}（只读快照）";
            return true;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or ArgumentException)
        {
            Failure = $"读取失败，保留上次结果：{exception.Message}";
            ReadFailed?.Invoke("显示配置读取失败；请在空间诊断中重新检查后再开始画布。");
            return false;
        }
    }

    private static string BoundsText(Core.Geometry.PixelRect rectangle) =>
        $"({rectangle.Left}, {rectangle.Top})–({rectangle.Right}, {rectangle.Bottom})";
}
