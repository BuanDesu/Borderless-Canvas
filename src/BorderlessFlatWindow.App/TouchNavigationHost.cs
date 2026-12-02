using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

/// <summary>A compact, nonactivating toolbar; no full-screen surface or contact capture.</summary>
internal sealed partial class TouchNavigationHost : IDisposable
{
    private readonly List<Form> windows = [];
    private bool closing;
    internal bool IsClosed => closing;
    internal event Action<NavigationInput>? Input;
    internal event Action? ExitRequested;
    internal event Action? FocusRequested;

    internal bool AcceptWheel(int delta, bool horizontal, bool shift, bool control, bool alt, PointD point)
    {
        if (closing || delta == 0 || !control || !alt || horizontal && !shift || Input is not { } route) return false;
        route(new(horizontal ? NavigationInputKind.HorizontalWheel : NavigationInputKind.Wheel, point, delta, shift, ScreenAnchor: point));
        return true;
    }
    internal void Show(Rectangle[] workAreas, Point pointer)
    {
        if (windows.Count != 0 || workAreas.Length == 0) throw new InvalidOperationException("Touch navigation needs fresh display surfaces.");
        var selected = workAreas.FirstOrDefault(area => area.Contains(pointer));
        if (selected.IsEmpty) selected = workAreas[0];
        var tools = CreateTools(selected, passive: true); tools.TopMost = true;
        windows.Add(tools); tools.Show();
    }
    private InputWindow CreateTools(Rectangle selected, bool passive = false)
    {
        var tools = new InputWindow(this, passive)
        {
            Text = ProductBrand.Name + " · 触控导航", ClientSize = new(Math.Min(440, selected.Width - 24), 60), Padding = new(8), TopMost = false
        };
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        actions.RowStyles.Add(new(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new(SizeType.Percent, 100)); actions.ColumnStyles.Add(new(SizeType.Absolute, 96)); actions.ColumnStyles.Add(new(SizeType.Absolute, 40));
        var title = new Label { Text = "Ctrl＋Alt＋双指", AccessibleName = "触控导航 · 按住 Ctrl 和 Alt 后双指滚动",
            Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand };
        title.MouseClick += (_, _) => FocusRequested?.Invoke(); actions.Controls.Add(title, 0, 0);
        void Add(string text, NavigationInputKind kind)
        {
            var button = new Button { Text = text, AccessibleName = kind == NavigationInputKind.Exit ? "退出触控导航" : text,
                Dock = DockStyle.Fill, Margin = new(2), FlatStyle = FlatStyle.Flat, ForeColor = tools.ForeColor, BackColor = tools.BackColor, TabStop = false };
            button.FlatAppearance.BorderSize = SystemInformation.HighContrast ? 1 : 0;
            button.FlatAppearance.MouseOverBackColor = SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(42, 67, 77);
            button.FlatAppearance.MouseDownBackColor = SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(53, 85, 90);
            button.Click += (_, _) => { if (kind == NavigationInputKind.Exit) ExitRequested?.Invoke(); else Input?.Invoke(new(kind, PointD.Zero)); };
            tools.BackColorChanged += (_, _) => button.BackColor = tools.BackColor;
            tools.ForeColorChanged += (_, _) => button.ForeColor = tools.ForeColor;
            actions.Controls.Add(button, kind == NavigationInputKind.Exit ? 2 : 1, 0);
        }
        Add("总览", NavigationInputKind.Overview); Add("×", NavigationInputKind.Exit);
        tools.Controls.Add(actions);
        tools.Location = new(selected.Left + (selected.Width - tools.Width) / 2, selected.Top + 12);
        tools.FormClosing += (_, args) => { if (!closing) { args.Cancel = true; tools.BeginInvoke(() => ExitRequested?.Invoke()); } };
        return tools;
    }
    public void Dispose()
    {
        if (closing) return;
        closing = true;
        foreach (var window in windows) { window.Close(); window.Dispose(); }
        windows.Clear();
    }
    private class InputWindow : NavigationOverlay
    {
        protected readonly TouchNavigationHost Host;
        private readonly bool passive;
        internal InputWindow(TouchNavigationHost host, bool passive = false) : base(mouseTransparent: false)
        { Host = host; this.passive = passive; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = false; }
        protected override void WndProc(ref Message message)
        {
            if (passive && message.Msg == 0x21) { message.Result = 3; return; }
            if ((message.Msg is 0x20A or 0x20E) && !WindowsKeyDown())
            {
                var modifiers = unchecked((uint)(long)message.WParam) & 0xFFFF;
                var coordinates = unchecked((int)(long)message.LParam);
                var point = new PointD(unchecked((short)coordinates), unchecked((short)(coordinates >> 16)));
                if (Host.AcceptWheel(unchecked((short)((long)message.WParam >> 16)), message.Msg == 0x20E,
                    (modifiers & 4) != 0, (modifiers & 8) != 0, (ModifierKeys & Keys.Alt) != 0, point))
                { message.Result = 0; return; }
            }
            base.WndProc(ref message);
        }
        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            if (keys == Keys.Escape) { Host.ExitRequested?.Invoke(); return true; }
            var kind = keys switch
            { Keys.Tab or (Keys.Shift | Keys.Tab) => NavigationInputKind.Overview, Keys.Home => NavigationInputKind.Home, Keys.Back => NavigationInputKind.Back, _ => (NavigationInputKind?)null };
            if (kind is { } command) { Host.Input?.Invoke(new(command, PointD.Zero)); return true; }
            return base.ProcessCmdKey(ref message, keys);
        }
        private static bool WindowsKeyDown() => (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    }
}
