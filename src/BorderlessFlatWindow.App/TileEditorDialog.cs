using System.Drawing.Drawing2D;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

internal sealed class TileEditorDialog : Form
{
    private readonly RectD area;
    private readonly IReadOnlyDictionary<Guid, CanvasWindow> windows;
    private readonly Func<FibonacciTiling, string?> validate;
    private readonly TileSurface surface = new() { Dock = DockStyle.Fill, AccessibleName = "拖动构图分隔线或点击空槽" };
    private readonly ComboBox slots = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145, AccessibleName = "空槽" };
    private readonly ComboBox candidates = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240, AccessibleName = "窗口" };
    private readonly RhineWrapLabel status = new() { Dock = DockStyle.Bottom, Height = 50 };
    private readonly RhineWinButton save = new() { Text = "应用构图", Tone = RhineWinButtonTone.PrimaryAmber, DialogResult = DialogResult.OK, Size = new(110, 36) };
    private readonly RhineWinButton assign = new() { Text = "填入空槽", Tone = RhineWinButtonTone.Phosphor, Size = new(104, 34) };
    private TileDivider? divider;
    private FibonacciTiling? dividerSource;
    private Guid? selectedSlot;
    private bool rebuilding;

    private sealed record SlotChoice(Guid Slot, string Name) { public override string ToString() => Name; }
    private sealed record WindowChoice(Guid Window, string Name) { public override string ToString() => Name; }
    internal FibonacciTiling Tree { get; private set; }

    internal TileEditorDialog(RectD area, TilingRegionPreview state, IReadOnlyList<CanvasWindow> candidates,
        Func<FibonacciTiling, string?> validate)
    {
        this.area = area;
        this.validate = validate;
        windows = candidates.ToDictionary(window => window.Id);
        Tree = state.Tree;
        Text = string.IsNullOrWhiteSpace(state.Name) ? "WORKSHOP // 编辑构图" : $"WORKSHOP // 编辑构图 · {state.Name}";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new(96, 96);
        ClientSize = new(660, 480); MinimumSize = new(500, 345);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        ShowInTaskbar = false;
        Padding = new(12);

        var cancel = new RhineWinButton { Text = "取消", DialogResult = DialogResult.Cancel, Size = new(96, 36) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        actions.Controls.AddRange([save, cancel]);
        var layout = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new(0, 6, 0, 2) };
        layout.Controls.AddRange([slots, this.candidates, assign]);
        var help = new Label { Text = "BLUEPRINT // 拖动分隔线调整黄金比例；点击空槽后从下方填入窗口。", Dock = DockStyle.Top, Height = 28 };
        Controls.Add(surface); Controls.Add(layout); Controls.Add(status); Controls.Add(actions); Controls.Add(help);
        AcceptButton = save; CancelButton = cancel;

        slots.SelectedIndexChanged += (_, _) =>
        {
            if (rebuilding) return;
            selectedSlot = (slots.SelectedItem as SlotChoice)?.Slot;
            UpdateAssignmentChoices(); surface.Invalidate();
        };
        this.candidates.SelectedIndexChanged += (_, _) => assign.Enabled = slots.SelectedItem is SlotChoice && this.candidates.SelectedItem is WindowChoice;
        assign.Click += (_, _) =>
        {
            if (slots.SelectedItem is SlotChoice slot && this.candidates.SelectedItem is WindowChoice window)
            {
                Tree = Tree.FillSlot(slot.Slot, window.Window);
                RefreshEdit(validateTree: true);
            }
        };

        surface.ReadTree = () => (Tree, selectedSlot);
        surface.Area = area;
        surface.TitleFor = window => windows.GetValueOrDefault(window)?.Title ?? "受管窗口";
        surface.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            var world = surface.ToWorld(e.Location);
            divider = Tree.FindDivider(area, world, surface.WorldTolerance(8));
            if (divider is null)
            {
                if (Tree.TrySlots(area, null, out var found) && found.FirstOrDefault(slot => slot.Bounds.Contains(world)) is { Window: null } hit)
                { selectedSlot = hit.Slot; RefreshEdit(validateTree: false); }
                return;
            }
            dividerSource = Tree;
            surface.Capture = true;
        };
        surface.MouseMove += (_, e) =>
        {
            var cursor = surface.ToWorld(e.Location);
            var target = divider ?? Tree.FindDivider(area, cursor, surface.WorldTolerance(8));
            surface.Cursor = target?.Axis switch
            {
                TileAxis.Columns => Cursors.VSplit, TileAxis.Rows => Cursors.HSplit, _ => Cursors.Default
            };
            if (divider is not null && dividerSource is not null)
            { Tree = dividerSource.MoveDivider(divider, cursor); surface.Invalidate(); }
        };
        surface.MouseUp += (_, _) =>
        {
            if (divider is null) return;
            divider = null; dividerSource = null;
            surface.Capture = false;
            RefreshEdit(validateTree: true);
        };
        surface.MouseCaptureChanged += (_, _) =>
        {
            if (!surface.Capture && dividerSource is { } original)
            { divider = null; dividerSource = null; Tree = original; RefreshEdit(validateTree: true); }
        };

        RhineWinForms.Apply(this);
        RefreshEdit(validateTree: true);
    }

    internal sealed record TilingRegionPreview(string Name, FibonacciTiling Tree);

    private void RefreshEdit(bool validateTree)
    {
        rebuilding = true;
        try
        {
            slots.Items.Clear();
            foreach (var (slot, index) in Tree.EmptySlots.Select((slot, index) => (slot, index)))
                slots.Items.Add(new SlotChoice(slot, $"空槽 {index + 1:00}"));
            if (slots.Items.Count > 0)
            {
                slots.SelectedItem = slots.Items.Cast<SlotChoice>().FirstOrDefault(slot => slot.Slot == selectedSlot) ?? slots.Items[0];
                selectedSlot = (slots.SelectedItem as SlotChoice)?.Slot;
            }
            else selectedSlot = null;
            UpdateAssignmentChoices();
        }
        finally { rebuilding = false; }
        if (validateTree)
        {
            var rejection = validate(Tree);
            status.Text = rejection ?? "READY // 构图有效；点击“应用构图”将移动或调整受影响窗口。";
            save.Enabled = rejection is null;
        }
        surface.Invalidate();
    }

    private void UpdateAssignmentChoices()
    {
        var prior = (candidates.SelectedItem as WindowChoice)?.Window;
        candidates.Items.Clear();
        if (selectedSlot is not null)
            candidates.Items.AddRange(windows.Values.Where(window => !Tree.Contains(window.Id))
                .Select(window => new WindowChoice(window.Id, window.Title)).Cast<object>().ToArray());
        if (candidates.Items.Count > 0)
            candidates.SelectedItem = candidates.Items.Cast<WindowChoice>().FirstOrDefault(window => window.Window == prior) ?? candidates.Items[0];
        assign.Enabled = selectedSlot is not null && candidates.SelectedItem is WindowChoice;
    }

    private sealed class TileSurface : Control
    {
        internal RectD Area;
        internal Func<(FibonacciTiling Tree, Guid? Selected)> ReadTree = null!;
        internal Func<Guid, string> TitleFor = null!;
        internal TileSurface() { DoubleBuffered = true; ResizeRedraw = true; }

        private (float Scale, float X, float Y) Transform()
        {
            var scale = (float)Math.Max(.000001, Math.Min((Width - 24) / Area.Size.Width, (Height - 24) / Area.Size.Height));
            return (scale, (Width - (float)Area.Size.Width * scale) / 2, (Height - (float)Area.Size.Height * scale) / 2);
        }

        internal PointD ToWorld(Point point)
        {
            var map = Transform();
            return new(Area.Position.X + (point.X - map.X) / map.Scale, Area.Position.Y + (point.Y - map.Y) / map.Scale);
        }

        internal double WorldTolerance(int pixels) => pixels / Transform().Scale;

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var p = RhineTheme.Current;
            RhineWinForms.PaintBlueprintBackdrop(e.Graphics, ClientRectangle, p);
            RhineGdiPrimitives.ConfigureCrispText(e.Graphics);

            var (tree, selected) = ReadTree();
            if (!tree.TrySlots(Area, null, out var tiles)) return;
            var map = Transform();
            using var mono = RhineGdiPrimitives.CreateMonoFont(8.5f);

            foreach (var (tile, index) in tiles.Select((tile, index) => (tile, index)))
            {
                var w = tile.Bounds;
                var box = new RectangleF(map.X + (float)((w.Position.X - Area.Position.X) * map.Scale),
                    map.Y + (float)((w.Position.Y - Area.Position.Y) * map.Scale),
                    (float)(w.Size.Width * map.Scale), (float)(w.Size.Height * map.Scale));
                if (box.Width < 4 || box.Height < 4) continue;
                box.Inflate(-2, -2);

                var isSel = tile.Slot == selected;
                var occupied = tile.Window is not null;
                var fill = isSel ? p.SignalAmberSurface : occupied ? p.SurfaceElevated : p.SurfaceSubtle;
                var border = isSel ? p.SignalAmberBright : occupied ? p.SignalPhosphor : p.StructureBorderStrong;
                var stripe = occupied ? p.SignalPhosphor : (Color?)null;

                RhineGdiPrimitives.DrawChamferedSurface(e.Graphics, box, fill, border, 5f, isSel ? 2f : 1f, stripe);
                if (!occupied && !p.IsHighContrast)
                {
                    using var hatch = new HatchBrush(HatchStyle.ForwardDiagonal, p.HatchInk, Color.Transparent);
                    using var path = RhineGdiPrimitives.Chamfer(box, 5f);
                    e.Graphics.FillPath(hatch, path);
                }

                var label = tile.Window is { } id ? TitleFor(id) : $"EMPTY {index + 1:00}";
                TextRenderer.DrawText(e.Graphics, label, Font, Rectangle.Round(box), p.InkPrimary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

                if (box.Width > 86 && box.Height > 44)
                {
                    var dims = $"{w.Size.Width:0}×{w.Size.Height:0}";
                    TextRenderer.DrawText(e.Graphics, dims, mono, new Rectangle((int)box.X + 6, (int)box.Bottom - 18, (int)box.Width - 12, 14),
                        p.InkMuted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }
}
