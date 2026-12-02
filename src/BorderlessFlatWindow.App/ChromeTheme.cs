using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using BorderlessFlatWindow.Core;
using BorderlessFlatWindow.Core.Appearance;
namespace BorderlessFlatWindow.App;

internal static class ChromeTheme
{
    private sealed class Surface { internal bool Hover, Pressed, Applied, TracksMenu; internal Color? Accent; }
    private static readonly ConditionalWeakTable<Control, Surface> styled = new();
    private static readonly Font menuFont = new("Segoe UI", 10);
    internal static MonetPalette MainPalette { get; private set; } = MonetPalette.FromSeed(0xff0078d4, false);
    internal static Color Ink => MainPalette.Surface;
    internal static Color Panel => MainPalette.Panel;
    internal static Color Text => MainPalette.Text;
    internal static Color Muted => MainPalette.Muted;
    internal static Color Purple => MainPalette.Primary;
    internal static Color Cyan => MainPalette.OnContainer;
    internal static Color Pink => MainPalette.Primary;
    internal static Color Lime => MainPalette.Muted;
    internal static Color[] Accents { get; private set; } = [Purple, Cyan, Pink, Lime];

    internal static void SetPalette(MonetPalette palette)
    {
        if (MainPalette == palette) return;
        var old = Accents;
        MainPalette = palette;
        Accents = [Purple, Cyan, Pink, Lime];
        foreach (var pair in styled)
            if (pair.Value.Accent is { } accent && Array.IndexOf(old, accent) is var index && index >= 0)
                pair.Value.Accent = Accents[index];
    }
    internal static Color OnAccent(Color color)
    {
        if (color == MainPalette.Primary) return MainPalette.OnPrimary;
        var rgb = new Rgb(color.R, color.G, color.B);
        return rgb.Contrast(new(255, 255, 255)) >= rgb.Contrast(new(0, 0, 0)) ? Color.White : Color.Black;
    }
    internal static void Accent(Button button, Color color) => styled.GetOrCreateValue(button).Accent = color;
    internal static void Apply(Control root)
    {
        root.ForeColor = Text; root.BackColor = Ink;
        var surface = styled.GetOrCreateValue(root); var first = !surface.Applied; surface.Applied = true;
        switch (root)
        {
            case Button b:
                b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.UseVisualStyleBackColor = false;
                b.Padding = new(12, 7, 12, 7); b.MinimumSize = new(36, 36); b.Cursor = Cursors.Hand;
                if (first)
                {
                    if (b is not ChromeButton) b.Paint += (sender, e) => PaintButton(b, e.Graphics);
                    b.MouseEnter += (_, _) => { styled.GetOrCreateValue(b).Hover = true; b.Invalidate(); };
                    b.MouseLeave += (_, _) => { var s = styled.GetOrCreateValue(b); s.Hover = s.Pressed = false; b.Invalidate(); };
                    b.MouseDown += (_, _) => { styled.GetOrCreateValue(b).Pressed = true; b.Invalidate(); };
                    b.MouseUp += (_, _) => { styled.GetOrCreateValue(b).Pressed = false; b.Invalidate(); };
                    b.KeyDown += (_, e) => { if (e.KeyCode == Keys.Space) { styled.GetOrCreateValue(b).Pressed = true; b.Invalidate(); } };
                    b.KeyUp += (_, e) => { if (e.KeyCode == Keys.Space) { styled.GetOrCreateValue(b).Pressed = false; b.Invalidate(); } };
                }
                break;
            case Label label: label.BackColor = Color.Transparent; break;
            case TextBox box: box.BackColor = Panel; box.BorderStyle = BorderStyle.FixedSingle; break;
            case ComboBox combo: combo.BackColor = Panel; break;
            case ListView list: list.BackColor = Panel; list.BorderStyle = BorderStyle.None; break;
            case CheckedListBox list: list.BackColor = Panel; list.BorderStyle = BorderStyle.None; list.IntegralHeight = false; break;
            case TabControl tabs:
                tabs.DrawMode = TabDrawMode.OwnerDrawFixed; tabs.SizeMode = TabSizeMode.Fixed; tabs.Padding = new(12, 8);
                if (tabs is ChromeTabs chrome) chrome.FitLabels(); else tabs.ItemSize = new(156, Math.Max(44, tabs.Font.Height + 18));
                if (first) tabs.DrawItem += DrawTab; break;
            case ToolStrip strip: StyleMenu(strip); break;
        }
        // Round outer surfaces, not text-bearing HWNDs: a region on a ListView or
        // TabPage cuts through its first header/row rather than providing inner padding.
        if (root is TabPage page)
        {
            var scale = root.DeviceDpi / 96f;
            page.Padding = new((int)(8 * scale), (int)(12 * scale), (int)(8 * scale), (int)(8 * scale));
        }
        foreach (Control child in root.Controls) Apply(child);
        if (root is GameCommandDeck) foreach (Control child in root.Controls) child.BackColor = Color.Transparent;
    }
    internal static void StyleMenu(ToolStrip menu)
    {
        ApplyMenuColors(menu, MainPalette);
        menu.Font = menuFont;
        menu.Padding = new(6);
        var state = styled.GetOrCreateValue(menu);
        if (menu is ToolStripDropDown popup && !state.TracksMenu)
        {
            state.TracksMenu = true;
            popup.Opened += (_, _) => ApplyMenuColors(popup, DesktopColors.At(popup.Bounds));
        }
    }

    private static void ApplyMenuColors(ToolStrip menu, MonetPalette palette)
    {
        menu.Renderer = SystemInformation.HighContrast ? new ToolStripSystemRenderer()
            : new ToolStripProfessionalRenderer(new DesktopMenuColors(palette));
        menu.BackColor = palette.Panel;
        menu.ForeColor = palette.Text;
    }

    private sealed class DesktopMenuColors(MonetPalette palette) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => palette.Panel;
        public override Color ImageMarginGradientBegin => palette.Panel;
        public override Color ImageMarginGradientMiddle => palette.Panel;
        public override Color ImageMarginGradientEnd => palette.Panel;
        public override Color MenuItemSelected => palette.Layer;
        public override Color MenuItemBorder => palette.Primary;
        public override Color MenuBorder => palette.Outline;
    }
    internal static GraphicsPath Round(RectangleF r, float radius = 14)
    {
        var p = new GraphicsPath(); var d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        p.AddArc(r.Left, r.Top, d, d, 180, 90); p.AddArc(r.Right - d, r.Top, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    internal static void Glass(Graphics g, RectangleF r, Color accent, bool selected = false, bool pressed = false)
    {
        if (r.Width < 2 || r.Height < 2) return; g.SmoothingMode = SmoothingMode.AntiAlias;
        using var surface = Round(r, 7);
        using var paper = new SolidBrush(selected && !SystemInformation.HighContrast ? MainPalette.Layer : Panel);
        using var border = new Pen(selected ? accent : MainPalette.Outline, selected ? 2 : 1);
        g.FillPath(paper, surface);
        g.DrawPath(border, surface);
    }
    internal static Color Mix(Color a, Color b, float t) => Color.FromArgb((int)(a.R * (1 - t) + b.R * t), (int)(a.G * (1 - t) + b.G * t), (int)(a.B * (1 - t) + b.B * t));
    internal static void PaintButton(Button b, Graphics g)
    {
        if (b.Width < 8 || b.Height < 8) return;
        var s = styled.GetOrCreateValue(b); if (b.BackColor != Color.Transparent) g.Clear(b.BackColor);
        var bounds = new RectangleF(2, s.Pressed ? 4 : 2, b.Width - 5, b.Height - 6);
        Glass(g, bounds, s.Accent ?? Purple, b.Enabled && (s.Hover || b.Focused), s.Pressed);
        if (b.Enabled && s.Accent is { } accent)
        {
            using var surface = Round(bounds, 7);
            using var fill = new SolidBrush(SystemInformation.HighContrast ? SystemColors.Highlight : s.Hover ? Mix(accent, Text, .09f) : accent);
            g.FillPath(fill, surface);
        }
        var selected = b is ChromeButton { SelectedChoice: true };
        if (selected && b.Enabled)
        {
            using var surface = Round(bounds, 7);
            using var fill = new SolidBrush(MainPalette.Container);
            g.FillPath(fill, surface);
        }
        if (b.Focused)
        {
            using var focus = new Pen(s.Accent is null ? Purple : SystemInformation.HighContrast ? SystemColors.HighlightText : OnAccent(s.Accent.Value)) { DashStyle = DashStyle.Dot };
            using var outline = Round(RectangleF.Inflate(bounds, -3, -3), 8);
            g.DrawPath(focus, outline);
        }
        TextRenderer.DrawText(g, b.Text, b.Font, Rectangle.Round(bounds), b.Enabled && s.Accent is { } color ? SystemInformation.HighContrast ? SystemColors.HighlightText : OnAccent(color) : !b.Enabled ? Muted : selected ? MainPalette.OnContainer : Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }
    private static void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (sender is not TabControl tabs) return;
        using (var fill = new SolidBrush(Ink)) e.Graphics.FillRectangle(fill, e.Bounds);
        var selected = tabs.SelectedIndex == e.Index;
        var r = Rectangle.Inflate(e.Bounds, -3, -4);
        if (selected && r.Width > 1 && r.Height > 1)
        {
            using var shape = Round(r, 6);
            using var fill = new SolidBrush(MainPalette.Container);
            e.Graphics.FillPath(fill, shape);
        }
        if (selected && tabs.Focused) { using var shape = Round(r, 16); using var focus = new Pen(Purple, 2); e.Graphics.DrawPath(focus, shape); }
        TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, tabs.Font, r, selected ? MainPalette.OnContainer : Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
    internal static void PaintNavigation(TabControl tabs, Graphics graphics)
    {
        using var background = new SolidBrush(Ink);
        var content = tabs.DisplayRectangle; content.Inflate(2, 2);
        using (var eraseNativeEdge = new Pen(Ink, 6)) graphics.DrawRectangle(eraseNativeEdge, content);
        if (tabs.Alignment == TabAlignment.Left)
            graphics.FillRectangle(background, 0, 0, Math.Max(1, tabs.DisplayRectangle.Left), tabs.Height);
        else graphics.FillRectangle(background, 0, 0, tabs.Width, Math.Max(1, tabs.DisplayRectangle.Top));
        for (var i = 0; i < tabs.TabCount; i++)
            DrawTab(tabs, new DrawItemEventArgs(graphics, tabs.Font, tabs.GetTabRect(i), i, DrawItemState.Default));
    }
    internal static void Grid(Graphics g, Rectangle bounds)
    {
        if (bounds.Width < 1 || bounds.Height < 1) return;
        using var plain = new SolidBrush(Ink);
        g.FillRectangle(plain, bounds);
    }
    internal static void Mark(Graphics g, Rectangle rect)
    {
        Glass(g, rect, Purple); using var fill = new LinearGradientBrush(rect, Cyan, Purple, 40);
        using var back = Round(new RectangleF(rect.X + 6, rect.Y + 6, rect.Width - 16, rect.Height - 16), 7); g.FillPath(fill, back);
        using var front = Round(new RectangleF(rect.X + 13, rect.Y + 12, rect.Width - 18, rect.Height - 16), 6); using var white = new SolidBrush(Color.FromArgb(190, Color.White)); g.FillPath(white, front);
    }
    internal static void Sticker(Graphics g, Point at, string kind, int pixel = 3)
    {
        string[] pattern = kind switch
        {
            "heart" => [".aa.aa.", "abbbbba", "abbbbba", ".abbba.", "..aba..", "...a..."],
            "capsule" => ["..aaaaaa..", ".abbbccca.", "abbbbcccca", "abbbbcccca", ".abbbccca.", "..aaaaaa.."],
            _ => ["a.......a", "aa.aaa.aa", ".aabbbaa.", "..abbba..", ".aabbbaa.", "aa.aaa.aa", "a.......a"]
        };
        for (var y = 0; y < pattern.Length; y++) for (var x = 0; x < pattern[y].Length; x++)
        {
            var c = pattern[y][x]; if (c == '.') continue;
            using var shadow = new SolidBrush(Color.FromArgb(40, Purple)); g.FillRectangle(shadow, at.X + x * pixel + 1, at.Y + y * pixel + 2, pixel, pixel);
            using var fill = new SolidBrush(c == 'a' ? Purple : c == 'b' ? kind == "capsule" ? Color.White : Pink : Cyan);
            g.FillRectangle(fill, at.X + x * pixel, at.Y + y * pixel, pixel, pixel);
        }
    }
}
internal sealed class ChromeTabs : TabControl
{
    private bool fitting;
    internal void FitLabels()
    {
        if (fitting || TabCount == 0 || IsDisposed) return;
        fitting = true;
        try
        {
            var scale = DeviceDpi / 96f;
            var width = TabPages.Cast<TabPage>().Max(page => TextRenderer.MeasureText(page.Text, Font).Width) + (int)(24 * scale);
            var itemHeight = Math.Max((int)(38 * scale), Font.Height + (int)(16 * scale));
            var size = Alignment == TabAlignment.Left ? new Size(itemHeight, Math.Max((int)(106 * scale), width))
                : new Size(Math.Max(72, width), itemHeight);
            if (!Multiline) Multiline = true;
            if (ItemSize != size) ItemSize = size;
        }
        finally { fitting = false; }
    }
    protected override void OnLayout(LayoutEventArgs e) { FitLabels(); base.OnLayout(e); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); FitLabels(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); FitLabels(); }
    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg == 0x0007 && IsHandleCreated)
        {
            // Suppress the native square focus rectangle; DrawTab supplies a rounded focus indicator.
            SendMessageW(Handle, 0x0127, 0x00010001, 0); Invalidate();
        }
        if (message.Msg == 0x000F && IsHandleCreated && !IsDisposed)
        { using var graphics = Graphics.FromHwnd(Handle); ChromeTheme.PaintNavigation(this, graphics); }
        else if (message.Msg is 0x0317 or 0x0318 && message.WParam != 0 && !IsDisposed)
        { using var graphics = Graphics.FromHdc(message.WParam); ChromeTheme.PaintNavigation(this, graphics); }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);
}
internal sealed class CanvasHeader : Control
{
    private readonly Icon mark = BrandIcon.Load(64);
    internal ChromeButton CollapseButton { get; } = new() { Text = "−", AccessibleName = "收起面板", Anchor = AnchorStyles.Top | AnchorStyles.Right };
    internal CanvasHeader()
    {
        DoubleBuffered = true; ResizeRedraw = true; Height = 78; Dock = DockStyle.Top;
        Controls.Add(CollapseButton);
    }
    protected override void OnLayout(LayoutEventArgs e)
    {
        var height = (int)(66 * DeviceDpi / 96f); if (Height != height) Height = height;
        var scale = DeviceDpi / 96f; CollapseButton.Size = new((int)(48 * scale), (int)(48 * scale));
        CollapseButton.Location = new(Width - (int)(56 * scale), (int)(12 * scale));
        base.OnLayout(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(ChromeTheme.Ink); g.SmoothingMode = SmoothingMode.AntiAlias;
        var s = DeviceDpi / 96f;
        using var titleFont = new Font(Font.FontFamily, 15, FontStyle.Bold);
        using var line = new Pen(ChromeTheme.Mix(ChromeTheme.Ink, ChromeTheme.Muted, .24f));
        var markSize = (int)(37 * s);
        g.DrawIcon(mark, new Rectangle((int)(12 * s), (Height - markSize) / 2, markSize, markSize));
        TextRenderer.DrawText(g, ProductBrand.Name, titleFont, new Rectangle((int)(58 * s), 0, Math.Max(0, Width - (int)(120 * s)), Height),
            ChromeTheme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        g.DrawLine(line, 12 * s, Height - 1, Width - 12 * s, Height - 1);
    }
    protected override void Dispose(bool disposing) { if (disposing) mark.Dispose(); base.Dispose(disposing); }
}
internal sealed class PlayerScreenPanel : Panel
{
    internal PlayerScreenPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(ChromeTheme.Ink);
        var frame = new RectangleF(8, 0, Width - 16, Height - 6);
        if (frame.Width < 2 || frame.Height < 2) return;
        using var outline = ChromeTheme.Round(frame, 9);
        using var color = new SolidBrush(ChromeTheme.Panel); e.Graphics.FillPath(color, outline);
        using var rim = new Pen(ChromeTheme.MainPalette.Outline, 1); e.Graphics.DrawPath(rim, outline);
    }
}
