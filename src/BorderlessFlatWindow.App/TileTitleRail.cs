using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

internal sealed class TileTitleRail : Form
{
    internal sealed record Tab(Guid Window, string Title, NativeWindowIdentity Identity);

    private readonly Action<Guid> select;
    private readonly Func<NativeWindowIdentity, Icon?> readIcon;
    private readonly System.Windows.Forms.Timer dwell = new() { Interval = 105 };
    private readonly System.Windows.Forms.Timer loadIcons = new() { Interval = 40 };
    private readonly ToolTip hints = new() { InitialDelay = 550 };
    private readonly List<TitleButton> buttons = [];
    private readonly Dictionary<NativeWindowIdentity, Icon?> icons = [];
    private TileFolderBacking? folderBacking;
    private IReadOnlyList<Tab> tabs = [];
    private TileTitlePreview? preview;
    private TitleButton? hovered;
    private Guid active;
    private PixelRect stackArea, workBounds;
    private double scale = 1;
    private int exposedTitles, firstOverflow, overflowPage, overflowCount;
    private bool animate;
    private RhinePalette palette = RhineTheme.Current;

    internal TileTitleRail(Action<Guid> select, Func<NativeWindowIdentity, Icon?> readIcon)
    {
        this.select = select;
        this.readIcon = readIcon;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        AccessibleRole = AccessibleRole.PageTabList;
        AccessibleName = "平铺窗口标题堆";
        dwell.Tick += (_, _) => ShowHoveredWindow();
        loadIcons.Tick += (_, _) => LoadNextIcon();
        MouseWheel += (_, e) => ScrollOverflow(e.Delta > 0 ? -1 : 1);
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

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0021) { message.Result = 3; return; } // WM_MOUSEACTIVATE, MA_NOACTIVATE
        base.WndProc(ref message);
        if (Visible && message.Msg is 0x001A or 0x031A) OnThemeChanged();
    }

    private void OnThemeChanged()
    {
        if (IsDisposed || Disposing) return;
        palette = RhineTheme.Current;
        BackColor = palette.SurfaceSubtle;
        foreach (var button in buttons) { button.Palette = palette; button.Invalidate(); }
        Invalidate();
    }

    internal void Present(PixelRect bounds, PixelRect area, uint dpi, IReadOnlyList<Tab> next, Guid selected,
        int exposed, bool animatePull, bool aboveActiveWindow, PixelRect? workArea = null)
    {
        var nextPalette = RhineTheme.Current;
        var target = new Rectangle(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        var appearanceChanged = !Equals(nextPalette, palette);
        palette = nextPalette;
        var scaleChanged = scale != dpi / 96d;
        var tabsChanged = !tabs.SequenceEqual(next);
        var contentsChanged = !Visible || Bounds != target || active != selected || exposedTitles != exposed
            || appearanceChanged || scaleChanged || tabsChanged;
        var ensureSelectionVisible = !Visible || active != selected || exposedTitles != exposed;
        if (contentsChanged || stackArea != area || animate != animatePull || TopMost != aboveActiveWindow)
            StopPreview();
        if (tabsChanged)
        {
            tabs = next;
            var live = tabs.Select(tab => tab.Identity).ToHashSet();
            foreach (var identity in icons.Keys.Where(identity => !live.Contains(identity)).ToArray())
            {
                icons[identity]?.Dispose();
                icons.Remove(identity);
            }
        }
        stackArea = area;
        workBounds = workArea ?? area;
        active = selected;
        scale = dpi / 96d;
        exposedTitles = exposed;
        animate = animatePull;
        if (TopMost != aboveActiveWindow) TopMost = aboveActiveWindow;
        if (contentsChanged)
        {
            BackColor = palette.SurfaceSubtle;
            Bounds = target;
            ArrangeButtons(ensureSelectionVisible);
        }
        folderBacking ??= new();
        var activeHwnd = tabs.FirstOrDefault(tab => tab.Window == active)?.Identity.Handle ?? 0;
        folderBacking.Present(stackArea, workBounds, dpi, tabs.Count, activeHwnd);
        if (!Visible) Show();
    }

    private int Pixels(int logical) => Math.Max(1, (int)Math.Round(logical * scale));

    private void ArrangeButtons(bool ensureSelectionVisible)
    {
        var minTitleHeight = Pixels(32);
        var rows = Math.Min(Math.Min(exposedTitles, tabs.Count), Math.Max(1, Height / minTitleHeight));
        var barHeight = rows == tabs.Count ? 0 : Math.Min(Height, Pixels(38));
        rows = Math.Min(rows, Math.Max(0, (Height - barHeight) / minTitleHeight));
        if (rows == 0 && barHeight == 0 && Height > 0) barHeight = Height;
        var titleHeight = Height - barHeight;
        overflowCount = tabs.Count - rows;

        var minTabWidth = Pixels(42);
        var scroll = (long)overflowCount * minTabWidth > Width;
        var arrowWidth = scroll ? Math.Min(Width / 5, Pixels(28)) : 0;
        var width = Math.Max(1, Width - 2 * arrowWidth);
        overflowPage = Math.Min(overflowCount, Math.Max(1, width / minTabWidth));
        firstOverflow = Math.Clamp(firstOverflow, 0, Math.Max(0, overflowCount - overflowPage));
        var selected = Array.FindIndex(tabs.ToArray(), tab => tab.Window == active) - rows;
        if (ensureSelectionVisible && selected >= 0 && overflowPage > 0)
            firstOverflow = Math.Clamp(firstOverflow, Math.Max(0, selected - overflowPage + 1), Math.Min(selected, Math.Max(0, overflowCount - overflowPage)));

        var slots = rows + overflowPage + (scroll ? 2 : 0);
        SuspendLayout();
        try
        {
            SetButtonCount(slots);
            var gutter = Math.Min(Pixels(6), Width / 14);
            var step = Pixels(5);
            for (var index = 0; index < rows; index++)
            {
                var inset = gutter + Math.Min(Math.Min(Pixels(26), Width / 9), (rows - 1 - index) * step);
                var top = index * titleHeight / rows;
                var bottom = (index + 1) * titleHeight / rows;
                Setup(buttons[index], new(inset, top, Math.Max(8, Width - 2 * inset), Math.Max(8, bottom - top)), tabs[index], index + 1, layer: true);
            }
            var tabWidth = overflowPage > 0 ? Math.Min(width, overflowPage * Pixels(196)) : 0;
            for (var index = 0; index < overflowPage; index++)
            {
                var left = arrowWidth + index * tabWidth / overflowPage;
                var right = arrowWidth + (index + 1) * tabWidth / overflowPage;
                var slotIndex = rows + firstOverflow + index;
                Setup(buttons[rows + index], new(left, titleHeight, Math.Max(8, right - left), Math.Max(8, barHeight)),
                    tabs[slotIndex], slotIndex + 1, iconOnly: right - left < Pixels(92));
            }
            if (scroll)
            {
                Setup(buttons[^2], new(0, titleHeight, arrowWidth, barHeight), null, 0, scroll: -1, enabled: firstOverflow > 0);
                Setup(buttons[^1], new(Width - arrowWidth, titleHeight, arrowWidth, barHeight), null, 0, scroll: 1,
                    enabled: firstOverflow + overflowPage < overflowCount);
            }
        }
        finally { ResumeLayout(performLayout: false); }
        if (buttons.Any(NeedsIcon)) loadIcons.Start(); else loadIcons.Stop();
    }

    private void SetButtonCount(int slots)
    {
        for (var index = buttons.Count - 1; index >= slots; index--)
        {
            hints.SetToolTip(buttons[index], null);
            buttons[index].Dispose();
            buttons.RemoveAt(index);
        }
        while (buttons.Count < slots)
        {
            var button = new TitleButton();
            button.Click += (_, _) =>
            {
                StopPreview();
                if (button.Tab is { } tab)
                {
                    RhineAudioEngine.Play(RhineAudioCue.Lock);
                    select(tab.Window);
                }
                else
                {
                    RhineAudioEngine.Play(RhineAudioCue.Tick);
                    ScrollOverflow(button.ScrollBy);
                }
            };
            button.MouseEnter += (_, _) => RequestPreview(button);
            button.MouseMove += (_, _) => RequestPreview(button);
            button.MouseLeave += (_, _) => { if (hovered == button) StopPreview(); };
            button.MouseWheel += (_, e) => ScrollOverflow(e.Delta > 0 ? -1 : 1);
            buttons.Add(button);
            Controls.Add(button);
        }
    }

    private void Setup(TitleButton button, Rectangle bounds, Tab? tab, int ordinal, bool layer = false, bool iconOnly = false,
        int scroll = 0, bool enabled = true)
    {
        var title = tab?.Title;
        if (string.IsNullOrWhiteSpace(title)) title = scroll switch { -1 => "上一组窗口", 1 => "下一组窗口", _ => "应用窗口" };
        button.Bounds = bounds;
        button.Tab = tab;
        button.Ordinal = ordinal;
        button.Layer = layer;
        button.Palette = palette;
        button.IconOnly = iconOnly;
        button.Icon = tab is not null ? icons.GetValueOrDefault(tab.Identity) : null;
        button.DpiScale = scale;
        button.ScrollBy = scroll;
        button.Selected = tab?.Window == active;
        button.Enabled = enabled;
        button.AccessibleRole = tab is null ? AccessibleRole.PushButton : AccessibleRole.PageTab;
        button.AccessibleName = title;
        button.AccessibleDescription = button.Selected ? "当前窗口" : null;
        button.Text = scroll switch { -1 => "‹", 1 => "›", _ => title };
        button.Invalidate();
        hints.SetToolTip(button, title);
    }

    private bool NeedsIcon(TitleButton button) => button.Tab is { } tab && !icons.ContainsKey(tab.Identity);

    private void LoadNextIcon()
    {
        if (!Visible || buttons.FirstOrDefault(NeedsIcon)?.Tab is not { } tab) { loadIcons.Stop(); return; }
        var icon = readIcon(tab.Identity);
        if (IsDisposed || !tabs.Any(item => item.Identity == tab.Identity) || !icons.TryAdd(tab.Identity, icon))
        { icon?.Dispose(); return; }
        foreach (var button in buttons.Where(button => button.Tab?.Identity == tab.Identity))
        { button.Icon = icon; button.Invalidate(); }
    }

    private void ScrollOverflow(int delta)
    {
        if (delta == 0 || overflowPage == 0) return;
        var next = Math.Clamp(firstOverflow + delta, 0, overflowCount - overflowPage);
        if (next == firstOverflow) return;
        StopPreview();
        firstOverflow = next;
        ArrangeButtons(ensureSelectionVisible: false);
    }

    private void RequestPreview(TitleButton button)
    {
        if (hovered == button) return;
        StopPreview();
        if (button.Tab is not { } tab || tab.Window == active) return;
        hovered = button;
        dwell.Start();
    }

    private void ShowHoveredWindow()
    {
        dwell.Stop();
        if (hovered is not { Tab: { } tab } button || !StillHovered(button, tab)) return;
        var candidate = new TileTitlePreview(tab.Title, TopMost);
        if (candidate.Prepare(tab.Identity, button.RectangleToScreen(button.ClientRectangle), stackArea, scale)
            && StillHovered(button, tab))
        {
            RhineAudioEngine.Play(RhineAudioCue.Tick);
            preview = candidate;
            candidate.Pull(animate);
        }
        else candidate.Dispose();
    }

    private bool StillHovered(TitleButton button, Tab tab) => !IsDisposed && Visible && hovered == button && button.Tab == tab
        && button.RectangleToScreen(button.ClientRectangle).Contains(Cursor.Position);

    private void StopPreview()
    {
        dwell.Stop();
        hovered = null;
        preview?.Dispose();
        preview = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            RhineTheme.Changed -= OnThemeChanged;
            StopPreview(); dwell.Dispose(); loadIcons.Dispose(); hints.Dispose();
            folderBacking?.Dispose(); folderBacking = null;
            foreach (var icon in icons.Values) icon?.Dispose();
            icons.Clear();
        }
        base.Dispose(disposing);
    }

    private sealed class TitleButton : Button
    {
        private readonly Font indexFont = RhineGdiPrimitives.CreateMonoFont(7.5f, FontStyle.Bold);
        internal RhinePalette Palette = RhineTheme.Current;
        internal Tab? Tab;
        internal Icon? Icon;
        internal int Ordinal, ScrollBy;
        internal double DpiScale = 1;
        internal bool Selected, Layer, IconOnly;
        private bool hover;

        internal TitleButton()
        {
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
        }

        private GraphicsPath ArchiveTabShape(RectangleF r)
        {
            var shoulder = Math.Min(r.Width * 0.78f, TextRenderer.MeasureText(Text, Font).Width + (float)(74 * DpiScale));
            var rise = Math.Min((float)(6 * DpiScale), r.Height * 0.25f);
            var bevel = Math.Min(rise * 1.5f, Math.Max(0f, r.Width - shoulder));
            var path = new GraphicsPath();
            path.AddPolygon([
                new PointF(r.Left, r.Top),
                new PointF(r.Left + shoulder, r.Top),
                new PointF(r.Left + shoulder + bevel, r.Top + rise),
                new PointF(r.Right, r.Top + rise),
                new PointF(r.Right, r.Bottom),
                new PointF(r.Left, r.Bottom)
            ]);
            return path;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var graphics = e.Graphics;
            var theme = Palette;
            graphics.Clear(theme.SurfaceSubtle);
            if (Width < 3 || Height < 3) return;
            RhineGdiPrimitives.ConfigureCrispText(graphics);

            var color = !Enabled ? theme.InkMuted : theme.InkPrimary;
            if (Tab is not null || (Enabled && hover))
            {
                var bounds = new RectangleF(1, Layer ? 0 : 2, Width - 2, Height - (Layer ? 2 : 4));
                using var shape = Layer ? ArchiveTabShape(bounds) : RhineGdiPrimitives.Chamfer(bounds, (float)(5 * DpiScale));
                var fillColor = hover ? (theme.IsHighContrast ? theme.SignalAmber : theme.SignalAmberSurface)
                    : Selected ? theme.SurfaceElevated : theme.SurfaceGlass;
                var borderColor = hover || Selected ? theme.SignalAmberBright : theme.StructureBorderStrong;
                using var paper = new SolidBrush(fillColor);
                using var rim = new Pen(borderColor, (float)((hover || Selected ? 1.5 : 1) * DpiScale));
                graphics.FillPath(paper, shape);
                graphics.DrawPath(rim, shape);

                if (Selected || hover)
                {
                    var stripeColor = Selected ? theme.SignalAmberBright : theme.SignalPhosphor;
                    using var marker = new SolidBrush(stripeColor);
                    graphics.FillRectangle(marker, 2f, Height * 0.16f, Math.Max(3f, (float)(3.5 * DpiScale)), Math.Max(6f, Height * 0.68f));
                }
            }

            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (Tab is null)
            {
                TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, color, flags | TextFormatFlags.HorizontalCenter);
                return;
            }
            var padding = Math.Max(6, (int)Math.Round(10 * DpiScale));
            var left = padding;
            var size = Math.Max(1, Math.Min((int)Math.Round(17 * DpiScale), Math.Min(Width, Height) - 8));
            var x = IconOnly ? (Width - size) / 2 : left;
            graphics.DrawIcon(Icon ?? SystemIcons.Application, new(x, (Height - size) / 2, size, size));
            if (IconOnly) return;

            left += size + Math.Max(5, (int)Math.Round(7 * DpiScale));
            if (Ordinal > 0 && Width >= (int)Math.Round(136 * DpiScale))
            {
                var code = Ordinal.ToString("00");
                var codeW = (int)Math.Round(24 * DpiScale);
                TextRenderer.DrawText(graphics, code, indexFont, new Rectangle(left, 0, codeW, Height),
                    Selected ? theme.SignalAmber : theme.InkMuted, flags);
                left += codeW + (int)Math.Round(3 * DpiScale);
            }
            if (Width > left + padding)
                TextRenderer.DrawText(graphics, Text, Font, new Rectangle(left, 0, Width - left - padding, Height), color, flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) indexFont.Dispose();
            base.Dispose(disposing);
        }
    }
}
