using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

internal sealed partial class WindowLayoutDialog : Form
{
    private static readonly PixelRect IconArea = new(0, 0, 40, 24);
    private static readonly string[] SnapNames = ["左半", "右半", "左上", "右上", "左下", "右下"];
    private readonly ManagedCanvasSession session;
    private readonly (Guid Id, DisplayMonitor Monitor)? foreground;
    private readonly IReadOnlyList<CanvasWindow> candidates;
    private readonly bool showWithoutActivation;
    protected override bool ShowWithoutActivation => showWithoutActivation;
    private readonly ComboBox monitors = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "目标屏幕" };
    private readonly TableLayoutPanel slots = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
    private readonly RhineWinButton apply = new() { Text = "应用布局", AutoSize = true };
    private readonly RhineWrapLabel status = new() { Dock = DockStyle.Top, Height = 44 };
    private readonly LayoutPreview preview = new() { Dock = DockStyle.Fill };
    private readonly Dictionary<WindowLayoutTemplate, RhineWinButton> templates = [];
    private readonly List<ComboBox> fields = [];
    private WindowLayoutTemplate template;
    private bool updating;
    private Guid?[] assignments = [];
    internal CanvasArrangementPlan? Plan { get; private set; }
    private DisplayMonitor SelectedMonitor => ((MonitorChoice)monitors.SelectedItem!).Monitor;

    private sealed record MonitorChoice(DisplayMonitor Monitor, string Name)
    { public override string ToString() => Name; }
    private sealed record Choice(Guid? Id, string Name)
    { public override string ToString() => Name; }

    internal WindowLayoutDialog(ManagedCanvasSession session, DisplayLayout display, (Guid Id, DisplayMonitor Monitor)? foreground,
        bool showWithoutActivation = false, WindowGroupLibrary? groups = null, Func<IReadOnlyDictionary<Guid, string>>? applicationTokens = null)
    {
        this.session = session; this.foreground = foreground; this.showWithoutActivation = showWithoutActivation;
        this.groups = groups; readApplicationTokens = applicationTokens;
        candidates = session.GetLayoutCandidates();
        Text = "窗口布局"; FormBorderStyle = FormBorderStyle.SizableToolWindow;
        ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new(96, 96);
        StartPosition = FormStartPosition.Manual;
        ClientSize = new(470, 476);
        Font = RhineGdiPrimitives.CreatePrimaryFont(9.5f);
        DoubleBuffered = true;
        Paint += (_, e) => RhineWinForms.PaintBlueprintBackdrop(e.Graphics, ClientRectangle);
        for (var index = 0; index < display.Monitors.Count; index++)
        {
            var monitor = display.Monitors[index];
            monitors.Items.Add(new MonitorChoice(monitor, $"屏幕 {index + 1}" + (monitor.IsPrimary ? "（主屏）" : "")));
            if (monitor == (foreground?.Monitor ?? session.ActiveDisplay)) monitors.SelectedIndex = index;
        }

        var content = new Panel { Dock = DockStyle.Fill, Padding = new(12), AutoScroll = true };
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        body.RowStyles.Add(new(SizeType.Absolute, 34));
        body.RowStyles.Add(new(SizeType.Absolute, 69));
        body.RowStyles.Add(new(SizeType.AutoSize));
        body.RowStyles.Add(new(SizeType.Percent, 100));
        body.RowStyles.Add(new(SizeType.AutoSize));
        body.Controls.Add(groups is null ? monitors : BuildGroupSelectors(), 0, 0);
        var options = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        foreach (var (kind, label) in new (WindowLayoutTemplate, string)[]
        {
            (WindowLayoutTemplate.Snap, "单窗吸附"),
            (WindowLayoutTemplate.EqualColumns, "双栏等分"),
            (WindowLayoutTemplate.MainAndStack, "左主右叠"),
            (WindowLayoutTemplate.Quadrants, "四宫格")
        })
        {
            options.ColumnStyles.Add(new(SizeType.Percent, 25));
            var button = new RhineWinButton { Text = label, Dock = DockStyle.Fill, AccessibleName = label };
            button.Artwork = g => PaintChoice(g, button, kind, null, template == kind);
            button.Click += (_, _) => SelectTemplate(kind);
            options.Controls.Add(button); templates.Add(kind, button);
        }
        body.Controls.Add(options, 0, 1);
        body.Controls.Add(slots, 0, 2);
        var previewHost = new Panel { Dock = DockStyle.Fill, Padding = new(0, 5, 0, 0) };
        previewHost.Controls.Add(preview); previewHost.Controls.Add(status); body.Controls.Add(previewHost, 0, 3);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new RhineWinButton { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        apply.Click += (_, _) => Confirm();
        actions.Controls.AddRange([apply, cancel]); body.Controls.Add(actions, 0, 4);
        if (groups is not null) actions.Controls.Add(saveGroup);
        content.Controls.Add(body); Controls.Add(content);
        CancelButton = cancel;
        monitors.SelectedIndexChanged += (_, _) => { if (!updating) RebuildSlots(activeGroup is null ? null : assignments); };
        SelectTemplate(WindowLayoutTemplate.Snap);
    }

    internal DialogResult ShowFor(Control anchor)
    {
        var host = anchor.FindForm();
        TopMost = host?.TopMost == true;
        var area = SelectedMonitor.WorkArea;
        var dpi = SelectedMonitor.EffectiveDpi.GetValueOrDefault(96);
        var width = Math.Min((int)(490 * dpi / 96), area.Width);
        var height = Math.Min((int)(510 * dpi / 96), area.Height);
        Bounds = new(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
        return ShowDialog(host ?? (IWin32Window)anchor);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            if (showWithoutActivation) parameters.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            return parameters;
        }
    }

    private void SelectTemplate(WindowLayoutTemplate kind, bool useGroup = false)
    {
        template = kind;
        updating = true;
        if (!useGroup)
        {
            activeGroup = null; matchedSlots = null;
            if (groupPicker.Items.Count != 0) groupPicker.SelectedIndex = 0;
        }
        if (kind == WindowLayoutTemplate.Snap && foreground is { } target)
            monitors.SelectedItem = monitors.Items.Cast<MonitorChoice>().Single(m => m.Monitor == target.Monitor);
        monitors.Enabled = kind != WindowLayoutTemplate.Snap && monitors.Items.Count > 1;
        updating = false;
        foreach (var (option, button) in templates)
        {
            button.AccessibleDescription = option == kind ? "当前模板" : "";
            button.Invalidate();
        }
        RebuildSlots();
    }

    private void RebuildSlots(Guid?[]? retainedAssignments = null)
    {
        updating = true;
        slots.SuspendLayout();
        try
        {
            foreach (var control in slots.Controls.Cast<Control>().ToArray()) control.Dispose();
            slots.ColumnStyles.Clear(); slots.RowStyles.Clear(); fields.Clear();
            var regions = WindowLayout.Slots(template, SelectedMonitor.WorkArea);
            assignments = new Guid?[regions.Count];
            var snap = template == WindowLayoutTemplate.Snap;
            slots.ColumnCount = snap ? 3 : 2;
            slots.RowCount = snap ? 2 : regions.Count;
            if (snap)
            {
                for (var i = 0; i < 3; i++) slots.ColumnStyles.Add(new(SizeType.Percent, 100f / 3));
                for (var i = 0; i < 2; i++) slots.RowStyles.Add(new(SizeType.Absolute, ScalePixel(58)));
                for (var index = 0; index < regions.Count; index++)
                {
                    var slot = index;
                    var button = new RhineWinButton { Text = $"{index + 1}  {SnapNames[index]}", Dock = DockStyle.Fill, Enabled = foreground is not null };
                    button.Artwork = g => PaintChoice(g, button, WindowLayoutTemplate.Snap, slot, false);
                    button.Click += (_, _) => Snap(slot);
                    slots.Controls.Add(button, index % 3, index / 3);
                }
            }
            else
            {
                slots.ColumnStyles.Add(new(SizeType.Absolute, ScalePixel(72)));
                slots.ColumnStyles.Add(new(SizeType.Percent, 100));
                var area = WorldRegion;
                var defaults = candidates.Where(w => area.Contains(w.Bounds.Center))
                    .OrderBy(w => w.Bounds.Position.Y).ThenBy(w => w.Bounds.Position.X).Take(regions.Count).ToArray();
                for (var index = 0; index < regions.Count; index++)
                {
                    var slot = index;
                    var menu = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = $"槽位 {index + 1}" };
                    var match = matchedSlots?[index];
                    var options = match is null ? candidates : candidates.Where(window => match.Candidates.Contains(window.Id));
                    var choices = new[] { new Choice(null, "留空") }.Concat(options.OrderBy(w => w.Title, StringComparer.CurrentCulture)
                        .Select(w => new Choice(w.Id, w.Title))).ToArray();
                    menu.Items.AddRange(choices);
                    assignments[index] = retainedAssignments is not null ? retainedAssignments[index]
                        : match is not null ? match.Default : index < defaults.Length ? defaults[index].Id : null;
                    menu.SelectedItem = choices.Single(choice => choice.Id == assignments[index]);
                    menu.SelectedIndexChanged += (_, _) => Assign(slot, ((Choice)menu.SelectedItem!).Id);
                    fields.Add(menu);
                    slots.Controls.Add(new Label { Text = $"槽位 {index + 1}", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, index);
                    slots.Controls.Add(menu, 1, index);
                }
            }
            apply.Visible = !snap;
            saveGroup.Visible = !snap && groups is not null;
            AcceptButton = snap ? null : apply;
            RhineWinForms.Apply(this);
            apply.Tone = RhineWinButtonTone.PrimaryAmber;
        }
        finally { slots.ResumeLayout(); updating = false; }
        RefreshPreview();
    }

    private int ScalePixel(int value) => (int)Math.Round(value * DeviceDpi / 96d);
    private RectD WorldRegion => session.Workspace.CameraFor(SelectedMonitor).Bounds;

    private void Assign(int slot, Guid? id)
    {
        if (updating) return;
        var other = id is null ? -1 : Array.IndexOf(assignments, id);
        if (other >= 0 && other != slot)
        {
            assignments[other] = assignments[slot];
            updating = true;
            fields[other].SelectedItem = fields[other].Items.Cast<Choice>().Single(choice => choice.Id == assignments[other]);
            updating = false;
        }
        assignments[slot] = id;
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        Plan = assignments.Any(id => id is not null) || activeGroup is not null
            ? session.PreviewLayout(SelectedMonitor, template, assignments) : null;
        if (Plan is not null && activeGroup is { } group && group.Template == template)
            Plan = Plan.WithAssignmentMatches(group.Slots);
        var affected = Plan?.Targets.Select(w => w.Id).ToHashSet() ?? [];
        var overlap = Plan is null ? 0 : candidates.Count(w => !affected.Contains(w.Id) && Plan.Targets.Any(target => Intersects(target.Bounds, w.Bounds)));
        apply.Enabled = Plan is not null && template != WindowLayoutTemplate.Snap || session.ArrangementHasChanges(Plan);
        status.Text = template == WindowLayoutTemplate.Snap
            ? foreground is { } target ? $"{candidates.Single(w => w.Id == target.Id).Title}\n单击或按 1–6 吸附，Esc 取消。" : "先聚焦一个可用的受管窗口，再打开单窗吸附。"
            : Plan is null ? assignments.Any(id => id is not null) ? session.Message : "为至少一个槽位选择窗口。"
            : overlap > 0 ? $"高亮重叠区域涉及 {overlap} 个其他窗口。"
            : !apply.Enabled ? "窗口已在所选位置。" : "浅色为工作区中的其他窗口。";
        UpdateGroupStatus();
        var region = Plan?.Region ?? WorldRegion;
        var frames = session.LayoutSlotFrames(SelectedMonitor, template);
        preview.SetLayout(region, frames, template == WindowLayoutTemplate.Snap, candidates.Where(w => !affected.Contains(w.Id)).ToArray(), Plan?.Targets ?? []);
    }

    private void Snap(int slot)
    {
        if (foreground is not { } target || slot >= assignments.Length) return;
        Array.Clear(assignments);
        assignments[slot] = target.Id;
        RefreshPreview();
        Confirm();
    }

    private void Confirm()
    {
        if (session.ArrangementHasChanges(Plan)) DialogResult = DialogResult.OK;
        else if (Plan is not null) status.Text = "窗口已在所选位置。";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (template == WindowLayoutTemplate.Snap)
        {
            var digit = keyData is >= Keys.D1 and <= Keys.D6 ? keyData - Keys.D1
                : keyData is >= Keys.NumPad1 and <= Keys.NumPad6 ? keyData - Keys.NumPad1 : -1;
            if (digit >= 0) { Snap(digit); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static bool Intersects(RectD a, RectD b) => a.Position.X < b.Right && a.Right > b.Position.X
        && a.Position.Y < b.Bottom && a.Bottom > b.Position.Y;

    private static void PaintChoice(Graphics graphics, RhineWinButton button, WindowLayoutTemplate kind, int? snapSlot, bool selected)
    {
        var p = RhineTheme.Current;
        var scale = button.DeviceDpi / 96f;
        var card = new RectangleF(2, 2, button.Width - 5, button.Height - 5);
        if (card.Width < 8 || card.Height < 10) return;

        RhineGdiPrimitives.ConfigureCrispText(graphics);
        graphics.Clear(button.Parent is { BackColor: { A: > 0 } parentBg } ? parentBg : p.CanvasBackdropSolid);
        Color fill, border;
        if (!button.Enabled)
        {
            fill = p.SurfaceSubtle; border = p.StructureBorder;
        }
        else if (selected)
        {
            fill = p.IsHighContrast ? p.SignalAmber : p.SignalAmberSurface;
            border = p.SignalAmberBright;
        }
        else if (button.Focused)
        {
            fill = p.SurfaceElevated; border = p.SignalAmber;
        }
        else
        {
            fill = p.SurfaceGlass; border = p.StructureBorderStrong;
        }
        RhineGdiPrimitives.DrawChamferedSurface(graphics, card, fill, border, 5f * scale, selected || button.Focused ? 1.5f : 1f,
            selected && button.Enabled ? p.SignalAmberBright : null);

        var captionTop = Math.Max(7f, card.Bottom - button.Font.Height - 2 * scale);
        var iconHeight = Math.Clamp(captionTop - 5 * scale, 1, 16 * scale);
        var iconWidth = iconHeight * IconArea.Width / IconArea.Height;
        var icon = new RectangleF((button.Width - iconWidth) / 2, (captionTop - iconHeight) / 2 + 1, iconWidth, iconHeight);
        using var rim = new Pen(button.Enabled ? (selected ? p.SignalAmberBright : p.StructureBorderStrong) : p.InkMuted, Math.Max(1, scale));
        using var slotFill = new SolidBrush(button.Enabled
            ? Color.FromArgb(selected ? 148 : 88, selected ? p.SignalAmberBright : p.SignalPhosphor)
            : Color.FromArgb(44, p.InkMuted));
        graphics.DrawRectangle(rim, icon.X, icon.Y, icon.Width, icon.Height);

        var regions = snapSlot is null && kind == WindowLayoutTemplate.Snap
            ? WindowLayout.Slots(WindowLayoutTemplate.Quadrants, IconArea)
            : WindowLayout.Slots(kind, IconArea);
        if (snapSlot is { } index) regions = [regions[index]];
        foreach (var slot in regions)
        {
            var rect = new RectangleF(icon.X + icon.Width * slot.Left / IconArea.Width,
                icon.Y + icon.Height * slot.Top / IconArea.Height,
                icon.Width * slot.Width / IconArea.Width, icon.Height * slot.Height / IconArea.Height);
            rect.Inflate(-1 * scale, -1 * scale);
            graphics.FillRectangle(slotFill, rect);
        }

        var caption = Rectangle.FromLTRB(2, (int)captionTop, button.Width - 2, (int)card.Bottom);
        var textColor = !button.Enabled ? p.InkMuted : selected && p.IsHighContrast ? p.OnSignalAmber : p.InkPrimary;
        TextRenderer.DrawText(graphics, button.Text, button.Font, caption, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    private sealed class LayoutPreview : Control
    {
        private RectD region;
        private IReadOnlyList<RectD> frames = [];
        private IReadOnlyList<CanvasWindow> obstacles = [], targets = [];
        private bool snap;
        internal LayoutPreview() { DoubleBuffered = true; ResizeRedraw = true; }
        internal void SetLayout(RectD area, IReadOnlyList<RectD> slots, bool isSnap, IReadOnlyList<CanvasWindow> rest, IReadOnlyList<CanvasWindow> chosen)
        { region = area; frames = slots; snap = isSnap; obstacles = rest; targets = chosen; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 40 || Height < 35 || frames.Count == 0) return;
            var p = RhineTheme.Current;
            var g = e.Graphics;
            RhineGdiPrimitives.ConfigureCrispText(g);
            RhineWinForms.PaintBlueprintBackdrop(g, ClientRectangle, p);

            var projection = OverviewProjection.Fit([region], new(Width, Height), padding: 10);
            RectangleF Project(RectD bounds)
            {
                var rect = projection.ToMap(bounds);
                return new((float)rect.Position.X, (float)rect.Position.Y, (float)rect.Size.Width, (float)rect.Size.Height);
            }
            var area = Project(region);
            g.SetClip(area);
            using var background = new SolidBrush(p.SurfaceElevated);
            using var unselected = new SolidBrush(Color.FromArgb(44, p.InkMuted));
            using var unselectedEdge = new Pen(p.StructureBorder, 1f);
            using var arranged = new SolidBrush(Color.FromArgb(72, p.SignalAmberBright));
            using var arrangedEdge = new Pen(p.SignalAmber, 1.4f);
            using var covered = new HatchBrush(HatchStyle.ForwardDiagonal, Color.FromArgb(200, p.SignalAlert), Color.FromArgb(42, p.SignalAlert));
            using var coveredEdge = new Pen(p.SignalAlert, 1f);
            using var outline = new Pen(p.StructureBorderStrong, 1.4f);
            using var slotOutline = new Pen(Color.FromArgb(185, p.SignalPhosphor), 1.3f) { DashStyle = DashStyle.Dash };
            using var slotFont = RhineGdiPrimitives.CreateMonoFont(9f, FontStyle.Bold);

            g.FillRectangle(background, area);
            var visible = obstacles.Where(w => Intersects(w.Bounds, region)).Select(w => Project(w.Bounds)).ToArray();
            foreach (var rect in visible)
            {
                g.FillRectangle(unselected, rect);
                g.DrawRectangle(unselectedEdge, rect.X, rect.Y, rect.Width, rect.Height);
            }
            foreach (var window in targets)
            {
                var rect = Project(window.Bounds);
                g.FillRectangle(arranged, rect);
                g.DrawRectangle(arrangedEdge, rect.X, rect.Y, rect.Width, rect.Height);
                foreach (var obstacle in visible.Where(rect.IntersectsWith))
                {
                    var overlap = RectangleF.Intersect(rect, obstacle);
                    g.FillRectangle(covered, overlap);
                    g.DrawRectangle(coveredEdge, overlap.X, overlap.Y, overlap.Width, overlap.Height);
                }
            }
            if (!snap)
            {
                for (var index = 0; index < frames.Count; index++)
                {
                    var rect = Project(frames[index]);
                    g.DrawRectangle(slotOutline, rect.X, rect.Y, rect.Width, rect.Height);
                    if (rect.Width > 20 && rect.Height > 16)
                        TextRenderer.DrawText(g, $"{index + 1}", slotFont, Rectangle.Round(rect), p.InkPrimary,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
            g.ResetClip();
            g.DrawRectangle(outline, area.X, area.Y, area.Width, area.Height);
            var bracket = Math.Min(10f, Math.Min(area.Width, area.Height) * 0.16f);
            if (bracket >= 4f) RhineGdiPrimitives.DrawCornerBrackets(g, area, p.SignalAmberBright, bracket, 1.6f);
        }
    }
}
