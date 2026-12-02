using System.ComponentModel;
using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

internal enum RhineWinButtonTone
{
    Default,
    PrimaryAmber,
    Phosphor,
    Alert
}

/// <summary>Sharp 45-degree chamfered WinForms button styled after Arknights Rhine Lab.</summary>
internal sealed class RhineWinButton : Button
{
    private bool hover, pressed, selected;
    private RhineWinButtonTone tone = RhineWinButtonTone.Default;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal RhineWinButtonTone Tone { get => tone; set { tone = value; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Selected { get => selected; set { selected = value; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<Graphics>? Artwork { get; set; }

    internal RhineWinButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        MinimumSize = new(44, 34);
        Font = RhineGdiPrimitives.CreatePrimaryFont(9.5f);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var p = RhineTheme.Current;
        g.Clear(Parent is { BackColor: { A: > 0 } bg } ? bg : p.CanvasBackdropSolid);

        if (Artwork is not null)
        {
            Artwork(g);
            return;
        }

        RhineGdiPrimitives.ConfigureCrispText(g);
        var bounds = new RectangleF(1, 1, Math.Max(4, Width - 3), Math.Max(4, Height - 3));
        Color fill, border, fg;
        Color? stripe = null;

        if (!Enabled)
        {
            fill = p.SurfaceSubtle; border = p.StructureBorder; fg = p.InkMuted;
        }
        else if (tone == RhineWinButtonTone.PrimaryAmber)
        {
            var baseFill = p.IsHighContrast ? p.SignalAmber : p.SignalAmberBright;
            fill = pressed ? RhineTheme.Mix(baseFill, p.InkPrimary, 0.14f) : hover ? RhineTheme.Mix(baseFill, Color.White, 0.12f) : baseFill;
            border = Focused ? p.InkPrimary : p.SignalAmber;
            fg = p.OnSignalAmber;
        }
        else if (tone == RhineWinButtonTone.Phosphor)
        {
            fill = pressed ? RhineTheme.Mix(p.SignalPhosphor, p.InkPrimary, 0.16f) : hover ? p.SignalPhosphorBright : p.SignalPhosphor;
            border = Focused ? p.InkPrimary : p.SignalPhosphorBright;
            fg = p.OnSignalPhosphor;
        }
        else if (tone == RhineWinButtonTone.Alert)
        {
            fill = pressed ? RhineTheme.Mix(p.SignalAlert, p.InkPrimary, 0.15f) : p.SignalAlert;
            border = Focused ? p.InkPrimary : p.SignalAlert;
            fg = p.OnSignalAlert;
        }
        else if (selected)
        {
            fill = p.IsHighContrast ? p.SignalAmber : p.SignalAmberSurface;
            border = p.SignalAmberBright;
            fg = p.IsHighContrast ? p.OnSignalAmber : p.InkPrimary;
            stripe = p.SignalAmberBright;
        }
        else
        {
            fill = pressed ? p.SurfaceSubtle : hover ? p.SurfaceElevated : p.SurfaceGlass;
            border = Focused || hover ? p.SignalAmber : p.StructureBorderStrong;
            fg = p.InkPrimary;
        }

        RhineGdiPrimitives.DrawChamferedSurface(g, bounds, fill, border, 6f, Focused || selected ? 1.6f : 1f, stripe);
        TextRenderer.DrawText(g, Text, Font, Rectangle.Round(bounds), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }
}

/// <summary>Auto-fitting word-wrapped text readout.</summary>
internal sealed class RhineWrapLabel : Label
{
    private bool fitting;
    internal void FitText(int minimum = 0)
    {
        if (fitting || Width <= Padding.Horizontal) return;
        fitting = true;
        try
        {
            var size = TextRenderer.MeasureText(Text, Font, new(Width - Padding.Horizontal, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            var height = Math.Max(minimum, size.Height + Padding.Vertical + 6);
            if (Height != height) Height = height;
        }
        finally { fitting = false; }
    }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); FitText(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); FitText(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); FitText(); }
}

internal static class RhineWinForms
{
    internal static void PaintBlueprintBackdrop(Graphics g, Rectangle bounds, RhinePalette? overridePalette = null)
    {
        var p = overridePalette ?? RhineTheme.Current;
        g.Clear(p.CanvasBackdropSolid);
        if (p.IsHighContrast || bounds.Width < 16 || bounds.Height < 16) return;

        using var dotBrush = new SolidBrush(p.GridHairline);
        const int spacing = 16;
        for (var y = 8; y < bounds.Bottom; y += spacing)
            for (var x = 8; x < bounds.Right; x += spacing)
                g.FillRectangle(dotBrush, x, y, 2, 2);

        if (bounds.Width > 36 && bounds.Height > 36)
            RhineGdiPrimitives.DrawCornerBrackets(g, new(4, 4, bounds.Width - 8, bounds.Height - 8), p.StructureBorderStrong, 6f, 1.1f);
    }

    internal static void Apply(Control root)
    {
        var p = RhineTheme.Current;
        var first = root is Form;
        if (first)
        {
            root.BackColor = p.CanvasBackdropSolid;
            root.ForeColor = p.InkPrimary;
            root.Font = RhineGdiPrimitives.CreatePrimaryFont(9.5f);
        }
        else if (root is not RhineWinButton && root is not TabPage)
        {
            root.BackColor = root is Panel or FlowLayoutPanel or TableLayoutPanel ? Color.Transparent : p.CanvasBackdropSolid;
            root.ForeColor = p.InkPrimary;
        }

        switch (root)
        {
            case TabPage page:
                page.BackColor = p.CanvasBackdropSolid;
                page.ForeColor = p.InkPrimary;
                break;
            case TextBox box:
                box.BackColor = p.SurfaceElevated;
                box.ForeColor = p.InkPrimary;
                box.BorderStyle = BorderStyle.FixedSingle;
                break;
            case NumericUpDown num:
                num.BackColor = p.SurfaceElevated;
                num.ForeColor = p.InkPrimary;
                num.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ComboBox combo:
                combo.BackColor = p.SurfaceElevated;
                combo.ForeColor = p.InkPrimary;
                combo.FlatStyle = FlatStyle.Flat;
                break;
            case CheckedListBox clb:
                clb.BackColor = p.SurfaceElevated;
                clb.ForeColor = p.InkPrimary;
                clb.BorderStyle = BorderStyle.FixedSingle;
                clb.IntegralHeight = false;
                break;
            case ListBox lb:
                lb.BackColor = p.SurfaceElevated;
                lb.ForeColor = p.InkPrimary;
                lb.BorderStyle = BorderStyle.FixedSingle;
                break;
            case TabControl tabs:
                tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
                tabs.SizeMode = TabSizeMode.Fixed;
                tabs.Padding = new(14, 7);
                tabs.ItemSize = new(136, Math.Max(36, tabs.Font.Height + 14));
                tabs.DrawItem -= DrawRhineTab;
                tabs.DrawItem += DrawRhineTab;
                break;
            case ToolStrip strip:
                RhineMenuRenderer.Style(strip);
                break;
        }

        foreach (Control child in root.Controls) Apply(child);
    }

    private static void DrawRhineTab(object? sender, DrawItemEventArgs e)
    {
        if (sender is not TabControl tabs || e.Index < 0 || e.Index >= tabs.TabPages.Count) return;
        var p = RhineTheme.Current;
        var g = e.Graphics;
        RhineGdiPrimitives.ConfigureCrispText(g);

        using var bg = new SolidBrush(p.CanvasBackdropSolid);
        g.FillRectangle(bg, e.Bounds);
        if (e.Index == tabs.TabPages.Count - 1 && e.Bounds.Right < tabs.Width)
            g.FillRectangle(bg, e.Bounds.Right, 0, tabs.Width - e.Bounds.Right, e.Bounds.Bottom + 4);

        var selected = e.Index == tabs.SelectedIndex;
        var tabRect = new RectangleF(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 5, e.Bounds.Height - 4);
        var fill = selected ? p.SignalAmberSurface : p.SurfaceSubtle;
        var border = selected ? p.SignalAmberBright : p.StructureBorder;
        RhineGdiPrimitives.DrawChamferedSurface(g, tabRect, fill, border, 5f, selected ? 1.5f : 1f);

        if (selected)
        {
            using var bar = new SolidBrush(p.SignalAmberBright);
            g.FillRectangle(bar, tabRect.Left + 6, tabRect.Bottom - 2.5f, Math.Max(4, tabRect.Width - 12), 2.5f);
        }

        var page = tabs.TabPages[e.Index];
        TextRenderer.DrawText(g, $"{e.Index + 1:00} // {page.Text}", tabs.Font, Rectangle.Round(tabRect),
            selected ? p.InkPrimary : p.InkSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }
}
