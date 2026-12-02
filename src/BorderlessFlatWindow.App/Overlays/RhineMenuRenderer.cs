using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

/// <summary>Rhine Lab ToolStrip and ContextMenuStrip renderer matching Clinical Light, Terminal Dark, and High Contrast.</summary>
internal sealed class RhineMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly RhinePalette palette;

    private RhineMenuRenderer(RhinePalette palette) : base(new RhineMenuColorTable(palette))
    {
        this.palette = palette;
        RoundedEdges = false;
    }

    internal static void Style(ToolStrip menu)
    {
        var palette = RhineTheme.Current;
        Apply(menu, palette);
        menu.Font = RhineGdiPrimitives.CreatePrimaryFont(9.5f);
        menu.Padding = new(4);
        if (menu is ToolStripDropDown popup)
        {
            popup.Opening -= RefreshOnOpen;
            popup.Opening += RefreshOnOpen;
        }
    }

    private static void RefreshOnOpen(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is ToolStrip menu && !menu.IsDisposed) Apply(menu, RhineTheme.Current);
    }

    private static void Apply(ToolStrip menu, RhinePalette palette)
    {
        menu.Renderer = SystemInformation.HighContrast ? new ToolStripSystemRenderer() : new RhineMenuRenderer(palette);
        menu.BackColor = palette.SurfaceElevated;
        menu.ForeColor = palette.InkPrimary;
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnRenderToolStripBorder(e); return; }
        using var pen = new Pen(palette.StructureBorderStrong, 1f);
        e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnRenderMenuItemBackground(e); return; }
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var rect = new RectangleF(3, 1, Math.Max(1, e.Item.Width - 6), Math.Max(1, e.Item.Height - 2));
        RhineGdiPrimitives.DrawChamferedSurface(e.Graphics, rect, palette.SignalAmberSurface, palette.SignalAmber, 4f, 1f, palette.SignalAmber);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (!SystemInformation.HighContrast)
            e.TextColor = !e.Item.Enabled ? palette.InkMuted : palette.InkPrimary;
        base.OnRenderItemText(e);
    }

    private sealed class RhineMenuColorTable(RhinePalette palette) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => palette.SurfaceElevated;
        public override Color ImageMarginGradientBegin => palette.SurfaceSubtle;
        public override Color ImageMarginGradientMiddle => palette.SurfaceSubtle;
        public override Color ImageMarginGradientEnd => palette.SurfaceSubtle;
        public override Color MenuItemSelected => palette.SignalAmberSurface;
        public override Color MenuItemBorder => palette.SignalAmber;
        public override Color MenuBorder => palette.StructureBorderStrong;
        public override Color SeparatorDark => palette.StructureBorder;
        public override Color SeparatorLight => palette.SurfaceElevated;
        public override Color CheckBackground => palette.SignalAmberSurface;
        public override Color CheckSelectedBackground => palette.SignalAmberSurface;
    }
}
