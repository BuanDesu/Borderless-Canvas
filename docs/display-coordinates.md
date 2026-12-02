# 显示器与坐标边界（T02）

当前行为以[架构](architecture.md)、[使用指南](trial-guide.zh-CN.md)与[验收清单](release-v1-readiness.md)为准。下文保留早期实现和验证记录；旧单屏、手动模式、独立标签页与默认关闭自动接入的描述不代表当前默认行为。

状态：2026-10-17，实现只读显示器诊断、物理坐标映射和边界检查。真实窗口移动仍在 T04–T06 之后。

## 坐标契约

每屏映射采用 `P = WorkArea.Position + (W - C) × (EffectiveDpi / 96)`。左上角用本屏工作区，宽高用相同倍率独立换算。生产接管、平移、布局选择、书签和总览从同一套逐屏相机取投影。显示器用系统监视器接口标识保留相机及其返回栈；无法确认唯一接口时使用当次桌面的显示设备名。

静态算例使用 100% 左屏工作区 `(-1920,0)–(0,1040)`、相机 `(-3000,800)`，以及 150% 右屏工作区 `(0,30)–(2400,1470)`、相机 `(5000,-2000)`。右侧视野为 `1600×960` 逻辑单位。左侧窗口 `(-1720,100)–(-1120,500)` 的世界矩形左上角为 `(-2800,900)`，尺寸为 `600×400`。从 `(-1620,150)` 抓取，逻辑偏移为 `(100,50)`。指针到右屏 `(450,330)` 时，反投影并扣除偏移得到世界左上角 `(5200,-1850)`，其目标物理矩形为 `(300,255)–(1200,855)`。两台相机均保持原位。该算例核对映射，双屏首击直达、跨 DPI 实际投放及撤销待实测。

### 早期物理像素约定

| 坐标 | 单位与含义 | 转换 |
| --- | --- | --- |
| 世界 W | 有限 double；窗口在画布上的固定位置 | 不受显示器原点限制 |
| 相机 C | 视口左上角在世界中的位置 | 原点为 `(0,0)` |
| 视口 V | 相机内的局部物理像素单位 | `V = W - C` |
| 桌面物理 P | Windows 虚拟屏幕坐标，允许负数 | `P = V + WorkArea.Position` |

一画布单位对应一物理像素。工作区来自 Windows；左侧或顶部有任务栏时，不能把物理原点默认为 `(0,0)`。模型视口尺寸取主屏工作区大小，刷新尺寸不会改变世界位置、当前相机或导航历史。当前四个示例仍是模型演示，真实窗口地图由 T03 接入。

`DesktopCoordinateMapper` 保存相机和工作区，可双向映射点或把物理矩形反投影到世界。`PixelRect` 使用左/上包含、右/下不包含的整数边界；尺寸必须为正并在 Int32 内。`TryProjectWindow` 对位置和尺寸分别取整，中点远离零；整数尺寸不会因分数相机移动而抖动。位置、尺寸、右/下边界或中间计算越界时返回 false，不截断、不饱和到屏幕边缘、不产生可用于移动的输出。

合法离屏矩形不会自动钳制回工作区。能转成整数不表示可以安全停放到该位置；副屏泄漏、离屏刷新与恢复属于 T04/T05 的验证范围。double 世界坐标仍有精度限制，不是数学上的无限精度。

## Windows 读取

`DesktopDisplayCatalog` 实现 `IDesktopDisplayCatalog`，要求 STA 同步调用。枚举回调只收集 HMONITOR；随后读取设备名、主屏标记、屏幕边界、工作区和 DPI。几何值必须有效、工作区在屏幕内、设备名唯一且恰有一个主屏。结束前复核句柄集合、几何和 DPI，拒绝读取期间观察到变化的快照。读取失败时界面保留上次结果并提示刷新。

显示器和窗口矩形读取都进入短暂的 PerMonitorV2 线程 DPI 上下文，并在 finally/Dispose 恢复调用方上下文；作用域内不 await、不运行消息循环。这样即使调用方暂时处于 DPI unaware 模式，也不会把虚拟化坐标混入物理模型。

有效 DPI 使用 `GetDpiForWindow`：在目标屏幕上创建本进程的 1×1 STATIC popup，设置 TOOLWINDOW/NOACTIVATE，不设置 VISIBLE，不显示也不激活；确认所属显示器后读 DPI，并立即销毁。创建失败、归属不符或 DPI 为零时记为未知，不假定为 96。选择此方式是因为微软不建议在 per-monitor-aware 线程上使用 `GetDpiForMonitor`。DPI 仅用于诊断与基线判定，不乘除世界坐标或缩放应用内容。

`DisplayLayout.IsSingleScreen100Percent` 仅在一个显示器且有效 DPI 为 96 时为 true。即使满足这个条件，也只是配置符合初始基线，不是授权接管窗口或真实平移已验收。多屏、非 100% 和未知 DPI 在界面明确标为超出基线。

## 验证证据与边界

同 DPI 多屏可从“更多 → 整理 → 移到相邻屏幕”选方向。相邻屏按指定方向、边界距离及垂直于移动方向的重叠范围选择。新位置尽量保留窗口相对目标工作区的偏移。尺寸太大时明确拒绝。移动成功后可撤销。两块实际 150% 屏幕通过了双向移窗、负坐标、平移后撤销和换主屏。150% / 100% 缩放变化、拔线和重新接入已通过暂停恢复。混合缩放的连续接管和睡眠唤醒仍单独核验。

设备切换后，显示快照若因拓扑还在更新而读失败，暂停保持生效。程序短时间自动重新读取，成功后可以手动开始。达到重试上限时，可在设备诊断中重新检查。

在实际 150% / 100% 的双向跨屏试验中，每显示器感知的测试窗响应 Windows 的 DPI 变化通知。保持尺寸的原生定位到达精确左上角，窗口宽高随后按约 2/3 或 3/2 变化。在目的屏补发一次经身份和源矩形核验的尺寸请求，两个方向均恢复到原定物理尺寸。独立恢复也遇到短暂匹配原矩形、随后再次缩放的情况。跨屏恢复现等待 DPI 与物理矩形稳定，只有在窗口抵达预计屏幕和左上角、DPI 确实变化且仅尺寸有差异时重发一次已保存的位置。 [WM_DPICHANGED 文档](https://learn.microsoft.com/en-us/windows/win32/hidpi/wm-dpichanged)

此前的便携试用用 `--trial-mixed-dpi` 单独开启。逐屏相机版本从普通入口接受已知的混合 DPI。跨屏时确认实际 DPI、左上角及最终精确矩形，固定 DPI 窗口的中间尺寸还需符合已知源尺寸或缩放比例。未知 DPI、拓扑读取不稳定、身份失效和恢复未完成继续阻止接管。该版本的真实跨屏行为待实测。 [已有试用验收记录](acceptance.md)

## 重叠画面与输入交接

一个受管窗口只有一个原生 HWND。重叠投影用 DWM 缩略图，并按目标工作区裁切可见矩形和来源像素。进入可交互投影后，画布在无外部捕获、菜单或模态时提交真实窗口交接。交接沿用恢复标记和位置确认，保持世界矩形与所有相机位置。

实体按下早于交接时，输入线程记录按下点和后续移动，配对等待期间收到的松开。窗口核验到位后，从原按下点向实际应用重放按下和已记录的移动。已经收到松开时一并交还，仍按住时由 Windows 继续交付实体松开。同一过程复核前台、修饰键、目标窗口身份及按下点实际命中。轨迹最多保留 32 个移动位置并保留末点。 [Windows 鼠标输入](https://learn.microsoft.com/en-us/windows/win32/inputdev/mouse-input)

投影跨入坐标不相容的邻屏时，真实窗口仍使用完整投影矩形。管理器在恢复日志持久保存修改前的窗口区域，再将实际可见和可命中的区域限制在目标工作区。位置、DPI 和裁切确认后才交还输入。回到完整可见位置、窗口固定或恢复退出时，会恢复原区域。 [窗口区域 API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowrgn)

Windows 拒绝输入、命中点被遮挡、捕获或焦点改变时，交接会放弃补发。快速首拖、部分可见区域、双屏首击、选字、IME、原生菜单和强退后的原区域恢复均留待实测。

2026-10-17，Windows 11 build 26200、.NET SDK 10.0.401，Release 构建 0 警告、0 错误：

- 总计 48/48 项模型检查通过，其中新增 12 项覆盖负坐标工作区、四边任务栏、点/矩形往返、保持原生尺寸、取整、Int32 两端、溢出中间值、无效拓扑、快照不可变和视口尺寸更新。
- 总计 12/12 项原生检查通过，其中新增 6 项覆盖 PMv2 屏幕几何交叉检查、实际窗口 DPI 比对、unaware 调用者的显示器/窗口物理坐标与上下文恢复、连续八次探针无 HWND 泄漏及焦点变化、MTA 拒绝。
- 实际机器为单屏 2560×1440、144 DPI（150%），工作区 `(0,0)–(2560,1368)`，底部保留 72 个物理像素。界面正确提示超出 100% 基线。
- 已查看 `artifacts/display-smoke.png`，修正说明行和列宽截断后复查。模型页、窗口页和显示器页均完成透明渲染检查。
- 负坐标显示器、顶部/侧边任务栏、100% DPI 的规则由构造数据验证；本次没有对应硬件实测。没有改变用户缩放、分辨率、任务栏设置或用户应用窗口。

`artifacts/native-displays.json` 保存本地显示器证据，不含窗口标题；`artifacts/native-discovery-checks.json` 保存原生检查结果。artifacts 不提交到仓库。窗口检查页截图可能有窗口标题，同样仅本地保留。

当前不自动监听显示配置变化，不支持多屏接管，也未验证应用跨 DPI 时响应 WM_DPICHANGED 的尺寸行为。热插拔、自动隐藏任务栏、不同 DPI 应用、休眠与 Explorer 重启仍须 T11 的真实兼容矩阵验收。

## 官方依据

- [EnumDisplayMonitors：虚拟屏幕枚举](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-enumdisplaymonitors)
- [MONITORINFO：屏幕/工作区允许负坐标](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-monitorinfo)
- [SetThreadDpiAwarenessContext：返回旧线程上下文](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setthreaddpiawarenesscontext)
- [GetDpiForWindow：按窗口 DPI awareness 返回有效 DPI](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getdpiforwindow)
- [GetDpiForMonitor：per-monitor-aware 线程调用限制](https://learn.microsoft.com/en-us/windows/win32/api/shellscalingapi/nf-shellscalingapi-getdpiformonitor)
- [CreateWindowExW：创建系统类与隐藏 popup](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-createwindowexw)
