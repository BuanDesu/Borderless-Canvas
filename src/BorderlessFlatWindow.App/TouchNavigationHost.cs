using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

/// <summary>Compact Rhine Lab non-activating touch navigation toolbar; no full-screen surface or contact capture.</summary>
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
        var tools = CreateTools(selected, passive: true);
        tools.TopMost = true;
        windows.Add(tools);
        tools.Show();
    }

    private InputWindow CreateTools(Rectangle selected, bool passive = false)
    {
        var palette = RhineTheme.Current;
        var tools = new InputWindow(this, passive)
        {
            Text = ProductBrand.Name + " · 触控导航",
            ClientSize = new(Math.Min(450, selected.Width - 24), 56),
            Padding = new(12, 8, 8, 8),
            TopMost = false,
            BackColor = palette.SurfaceElevated,
            ForeColor = palette.InkPrimary
        };
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
        actions.RowStyles.Add(new(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new(SizeType.Absolute, 96));
        actions.ColumnStyles.Add(new(SizeType.Absolute, 42));

        var title = new Label
        {
            Text = "TOUCH // Ctrl+Alt+双指",
            AccessibleName = "触控导航 · 按住 Ctrl 和 Alt 后双指滚动",
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Cursor = Cursors.Hand,
            BackColor = Color.Transparent,
            ForeColor = tools.ForeColor
        };
        title.MouseClick += (_, _) => FocusRequested?.Invoke();
        actions.Controls.Add(title, 0, 0);

        void Add(string text, NavigationInputKind kind)
        {
            var button = new Button
            {
                Text = text,
                AccessibleName = kind == NavigationInputKind.Exit ? "退出触控导航" : text,
                Dock = DockStyle.Fill,
                Margin = new(3, 2, 0, 2),
                FlatStyle = FlatStyle.Flat,
                ForeColor = tools.ForeColor,
                BackColor = tools.BackColor,
                TabStop = false,
                Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = palette.StructureBorder;
            button.FlatAppearance.MouseOverBackColor = SystemInformation.HighContrast ? SystemColors.Control : palette.SignalAmberSurface;
            button.FlatAppearance.MouseDownBackColor = SystemInformation.HighContrast ? SystemColors.Control : palette.SignalAmberBright;
            button.Click += (_, _) => { if (kind == NavigationInputKind.Exit) ExitRequested?.Invoke(); else Input?.Invoke(new(kind, PointD.Zero)); };
            actions.Controls.Add(button, kind == NavigationInputKind.Exit ? 2 : 1, 0);
        }

        Add("总览", NavigationInputKind.Overview);
        Add("×", NavigationInputKind.Exit);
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

    private class InputWindow : Form
    {
        protected readonly TouchNavigationHost Host;
        private readonly bool passive;

        internal InputWindow(TouchNavigationHost host, bool passive = false)
        {
            Host = host;
            this.passive = passive;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = false;
            DoubleBuffered = true;
            Font = RhineGdiPrimitives.CreatePrimaryFont(9.5f, FontStyle.Bold);
            ApplyThemeColors();
            RhineTheme.Changed += OnThemeChanged;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var value = base.CreateParams;
                value.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return value;
            }
        }

        private void ApplyThemeColors()
        {
            var theme = RhineTheme.Current;
            BackColor = theme.SurfaceElevated;
            ForeColor = theme.InkPrimary;
            if (!SystemInformation.HighContrast && NativeOverviewBackdrop.TransparencyAllowed() && Opacity != 0)
                Opacity = 0.94;
        }

        private void OnThemeChanged()
        {
            if (IsDisposed || Disposing) return;
            void Update()
            {
                ApplyThemeColors();
                var theme = RhineTheme.Current;
                foreach (var label in Controls.OfType<TableLayoutPanel>().SelectMany(t => t.Controls.OfType<Label>()))
                    label.ForeColor = ForeColor;
                foreach (var button in Controls.OfType<TableLayoutPanel>().SelectMany(t => t.Controls.OfType<Button>()))
                {
                    button.BackColor = BackColor;
                    button.ForeColor = ForeColor;
                    button.FlatAppearance.BorderColor = theme.StructureBorder;
                    button.FlatAppearance.MouseOverBackColor = SystemInformation.HighContrast ? SystemColors.Control : theme.SignalAmberSurface;
                    button.FlatAppearance.MouseDownBackColor = SystemInformation.HighContrast ? SystemColors.Control : theme.SignalAmberBright;
                }
                Invalidate(true);
            }
            if (InvokeRequired) { try { BeginInvoke(Update); } catch (InvalidOperationException) { } }
            else Update();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var theme = RhineTheme.Current;
            using var border = new Pen(theme.StructureBorderStrong, 1f);
            e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            using var stripe = new SolidBrush(theme.SignalPhosphor);
            e.Graphics.FillRectangle(stripe, 1, 1, 4, Math.Max(1, Height - 2));
        }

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
            if (Visible && message.Msg is 0x1A or 0x31A) OnThemeChanged();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            if (keys == Keys.Escape) { Host.ExitRequested?.Invoke(); return true; }
            var kind = keys switch
            {
                Keys.Tab or (Keys.Shift | Keys.Tab) => NavigationInputKind.Overview,
                Keys.Home => NavigationInputKind.Home,
                Keys.Back => NavigationInputKind.Back,
                _ => (NavigationInputKind?)null
            };
            if (kind is { } command) { Host.Input?.Invoke(new(command, PointD.Zero)); return true; }
            return base.ProcessCmdKey(ref message, keys);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) RhineTheme.Changed -= OnThemeChanged;
            base.Dispose(disposing);
        }

        private static bool WindowsKeyDown() => (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    }
}
