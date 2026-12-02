using BorderlessFlatWindow.Application.Navigation;
using System.Runtime.InteropServices;

namespace BorderlessFlatWindow.Windows;

public sealed partial class GlobalNavigationInput
{
    private const int TouchId = 0x4BF7;
    private const int CyclePreviousId = 0x4BF9, CycleNextId = 0x4BFA;
    private const int PageLeftId = 0x4BFB, PageRightId = 0x4BFC, PageUpId = 0x4BFD, PageDownId = 0x4BFE;
    private NavigationKeyBindings bindings = NavigationKeyBindings.Default;
    private readonly HashSet<int> registeredCommands = [];
    private nint keyboardLayout;
    private bool scopedCommandsAllowed;
    private string bindingsMessage = "";
    public NavigationKeyBindings KeyBindings => Volatile.Read(ref bindings);
    public string BindingsMessage => Volatile.Read(ref bindingsMessage);
    public static string Describe(KeyChord chord)
    {
        var key = chord.Key switch
        {
            0x08 => "Backspace", 0x24 => "Home", 0x25 => "←", 0x26 => "↑", 0x27 => "→", 0x28 => "↓",
            0xDB => "[", 0xDD => "]", >= 0x70 and <= 0x7B => "F" + (chord.Key - 0x6F), _ => ((char)chord.Key).ToString()
        };
        return ((chord.Modifiers & 2) != 0 ? "Ctrl+" : "") + ((chord.Modifiers & 8) != 0 ? "Win+" : "")
            + ((chord.Modifiers & 1) != 0 ? "Alt+" : "") + ((chord.Modifiers & 4) != 0 ? "Shift+" : "") + key;
    }
    public static string DescribeOperationWheel(uint modifiers) => modifiers == 0 ? "关闭" :
        "Ctrl＋" + ((modifiers & 1) != 0 ? "Alt＋" : "") + ((modifiers & 4) != 0 ? "Shift＋" : "") + "右键";
    private static IEnumerable<(int Id, KeyChord Chord, string Name)> Commands(NavigationKeyBindings value)
        => [(OverviewId, value.Overview, "总览"), (CrosshairId, value.Crosshair, "准星"), (TouchId, value.Touch, "触控"), (PinId, value.Pin, "便签")];
    private static IEnumerable<(int Id, KeyChord Chord, string Name)> CanvasCommands(NavigationKeyBindings value)
        => [(CyclePreviousId, value.CyclePrevious, "上一窗"), (CycleNextId, value.CycleNext, "下一窗"),
            (PageLeftId, value.PageLeft, "向左翻页"), (PageRightId, value.PageRight, "向右翻页"),
            (PageUpId, value.PageUp, "向上翻页"), (PageDownId, value.PageDown, "向下翻页")];

    private bool RegisterCommands(NavigationKeyBindings value)
    {
        keyboardLayout = CurrentKeyboardLayout();
        var accepted = RegisterCommands(Commands(value).Concat(CanvasCommands(value)));
        scopedCommandsAllowed = CanKeepCanvasCommands();
        if (!scopedCommandsAllowed) ReleaseCanvasCommands();
        return accepted;
    }
    private bool RegisterCommands(IEnumerable<(int Id, KeyChord Chord, string Name)> commands)
    {
        var failures = new List<string>();
        foreach (var (id, chord, name) in commands)
        {
            if (registeredCommands.Contains(id)) continue;
            var actual = ResolveKeyboardChord(chord);
            if (actual is null) failures.Add($"{name} {Describe(chord)}：当前键盘布局没有对应的按键");
            else if (RegisterKey(id, actual.Modifiers | 0x4000, actual.Key)) registeredCommands.Add(id);
            else failures.Add($"{name} {Describe(chord)} 注册失败（{Marshal.GetLastPInvokeError()}）");
        }
        overviewRegistered = registeredCommands.Contains(OverviewId);
        if (failures.Count != 0 || commands.Any(command => command.Id == OverviewId))
            bindingsMessage = failures.Count == 0 ? "快捷键已就绪。" : string.Join("；", failures) + "；冲突组合仍由系统或应用处理。";
        return failures.Count == 0;
    }
    private void ReleaseCanvasCommands()
    {
        foreach (var (id, _, _) in CanvasCommands(bindings))
            if (registeredCommands.Remove(id)) ReleaseKey(id);
    }
    private void SynchronizeCanvasCommands()
    {
        scopedCommandsAllowed = CanKeepCanvasCommands();
        if (!scopedCommandsAllowed) ReleaseCanvasCommands();
        else RegisterCommands(Commands(bindings).Concat(CanvasCommands(bindings)));
        UpdateOverviewMessage();
    }
    private bool CanKeepCanvasCommands()
        => available && !overviewOpen && !MenuActive() && (!nativeInput || crosshair || NativeAllowsCanvasGesture());

    private void RefreshCommandScope()
    {
        var next = CurrentKeyboardLayout();
        if (next != keyboardLayout)
        {
            keyboardLayout = next;
            // Re-register only the symbol bindings. The other keys remain owned through a layout change.
            var symbols = Commands(bindings).Concat(CanvasCommands(bindings)).Where(command => command.Chord.Key is 0xDB or 0xDD).ToArray();
            foreach (var (id, _, _) in symbols) if (registeredCommands.Remove(id)) ReleaseKey(id);
            RegisterCommands(symbols.Where(command => command.Id < CyclePreviousId || CanKeepCanvasCommands()));
            UpdateOverviewMessage();
        }
        if (scopedCommandsAllowed != CanKeepCanvasCommands()) SynchronizeCanvasCommands();
    }

    private nint CurrentKeyboardLayout()
    {
        if (!nativeInput) return 0;
        var thread = GetWindowThreadProcessId(ForegroundWindow, out _);
        return GetKeyboardLayout(thread);
    }

    private KeyChord? ResolveKeyboardChord(KeyChord chord)
    {
        if (!nativeInput || keyboardLayout == 0 || chord.Key is not (0xDB or 0xDD)) return chord;
        var code = VkKeyScanEx(chord.Key == 0xDB ? '[' : ']', keyboardLayout);
        if (code == -1 || ((code >> 8) & ~7) != 0) return null;
        var modifiers = chord.Modifiers | ((code & 0x100) != 0 ? 4u : 0);
        return new(modifiers, (uint)code & 0xFF);
    }

    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", EntryPoint = "VkKeyScanExW", CharSet = CharSet.Unicode)]
    private static extern short VkKeyScanEx(char character, nint layout);
    private bool RouteCanvasHotkey(int id)
    {
        if (id is < CyclePreviousId or > PageDownId) return false;
        if (!registeredCommands.Contains(id) || !available || overviewOpen || MenuActive()
            || HasActiveThrow && id is CyclePreviousId or CycleNextId || HasActiveOperationWheel || gate.HasHeldButtons
            || (nativeInput && !crosshair && !NativeAllowsCanvasGesture())
            || PointerAnchor() is not { } point) return true;
        var kind = id switch
        {
            PageLeftId => NavigationInputKind.PageLeft, PageRightId => NavigationInputKind.PageRight,
            PageUpId => NavigationInputKind.PageUp, PageDownId => NavigationInputKind.PageDown,
            _ => NavigationInputKind.CycleWindow
        };
        var wheel = id == CyclePreviousId ? 120 : id == CycleNextId ? -120 : 0;
        Queue(new(kind, point, wheel, ScreenAnchor: point), passThroughWhenFull: true);
        return true;
    }
    private void ReleaseCommands()
    { foreach (var id in registeredCommands) ReleaseKey(id); registeredCommands.Clear(); overviewRegistered = false; }
    public bool TryChangeBindings(NavigationKeyBindings value, out string message)
    {
        value.Validate();
        var completion = new TaskCompletionSource<(bool, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            var previous = bindings;
            Leave("键位设置已更新。");
            if (previous.Global.SequenceEqual(value.Global))
            {
                Volatile.Write(ref bindings, value);
                UpdateOverviewMessage();
                completion.SetResult((true, bindingsMessage));
                return;
            }
            ReleaseCommands();
            var accepted = RegisterCommands(value);
            var failure = bindingsMessage;
            if (accepted) Volatile.Write(ref bindings, value);
            else { ReleaseCommands(); var restored = RegisterCommands(previous); bindingsMessage = failure + (restored ? " 已保留原快捷键。" : " 原键位也出现冲突，请使用界面入口。"); }
            var chord = bindings.Overview;
            Publish(false, overviewRegistered, new(chord.Modifiers, chord.Key, Describe(chord)), bindingsMessage);
            UpdateOverviewMessage(); completion.SetResult((accepted, bindingsMessage));
        });
        var result = completion.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult(); message = result.Item2; return result.Item1;
    }
    private void UpdateOverviewMessage() => Volatile.Write(ref overviewMessage,
        $"桌面 Tab / Shift+Tab 总览；{Describe(bindings.Overview)} 总览 · {Describe(bindings.Crosshair)} 准星 · {Describe(bindings.Touch)} 触控。 " + bindingsMessage);
    // Retained for native registration fixtures; changes the overview chord only.
    public void ChangeHotkey(NavigationHotkey hotkey)
    {
        var next = bindings with { Overview = new(hotkey.Modifiers, hotkey.Key) }; next.Validate();
        Post(() =>
        {
            if (registeredCommands.Remove(OverviewId)) ReleaseKey(OverviewId);
            overviewRegistered = RegisterKey(OverviewId, hotkey.Modifiers | 0x4000, hotkey.Key);
            if (overviewRegistered) registeredCommands.Add(OverviewId);
            Volatile.Write(ref bindings, next);
            Publish(false, overviewRegistered, hotkey, overviewRegistered ? "总览快捷键已就绪。" : "总览快捷键注册失败，请换一个组合。"); UpdateOverviewMessage();
        });
    }
}
