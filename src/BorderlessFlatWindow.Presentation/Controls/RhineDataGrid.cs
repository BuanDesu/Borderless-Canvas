using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Controls;

public sealed record RhineColumn(string Header, GridLength Width, bool IsMonospace = false);

public sealed record RhineGridRow(object Tag, IReadOnlyList<string> Cells, int StatusState = 0, string? StatusTooltip = null);

/// <summary>Themed industrial telemetry data list replacing Win32 ListView.</summary>
public sealed class RhineDataGrid : Grid
{
    private readonly Border headerBorder = new() { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 6, 10, 6) };
    private readonly Grid headerGrid = new();
    private readonly ScrollViewer scroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly StackPanel rowsPanel = new() { Orientation = Orientation.Vertical };
    private readonly List<RowVisual> visuals = new();
    private IReadOnlyList<RhineColumn> columns = [];
    private RhinePalette palette = RhineTheme.Current;
    private int selectedIndex = -1;

    public event Action<object?>? SelectionChanged;
    public event Action<object?>? RowActivated;

    public RhineDataGrid(string accessibleName = "数据列表")
    {
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        AutomationProperties.SetName(this, accessibleName);

        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

        headerBorder.Child = headerGrid;
        Children.Add(headerBorder);

        scroll.Content = rowsPanel;
        SetRow(scroll, 1);
        Children.Add(scroll);
        ApplyPalette(palette);
    }

    public int RowCount => visuals.Count;
    public object? SelectedTag => selectedIndex >= 0 && selectedIndex < visuals.Count ? visuals[selectedIndex].Row.Tag : null;
    public IReadOnlyList<RhineGridRow> RowsSnapshot => visuals.ConvertAll(v => v.Row);

    public object? GetRowTokenAt(int index) => index >= 0 && index < visuals.Count ? visuals[index].Row : null;

    public void SetColumns(IReadOnlyList<RhineColumn> nextColumns)
    {
        columns = nextColumns;
        headerGrid.ColumnDefinitions.Clear();
        headerGrid.Children.Clear();

        headerGrid.ColumnDefinitions.Add(new() { Width = new(18) }); // Status lamp column
        for (var i = 0; i < columns.Count; i++)
        {
            headerGrid.ColumnDefinitions.Add(new() { Width = columns[i].Width });
            var label = new TextBlock
            {
                Text = columns[i].Header,
                FontFamily = RhineTheme.MonoMediaFont,
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            SetColumn(label, i + 1);
            headerGrid.Children.Add(label);
        }
        RefreshTheme();
    }

    public void SetRows(IReadOnlyList<RhineGridRow> rows, object? preserveTag = null)
    {
        var previousSelected = preserveTag ?? SelectedTag;

        // Avoid rebuilding identical row visuals when nothing changed.
        if (rows.Count == visuals.Count)
        {
            var identical = true;
            for (var i = 0; i < rows.Count; i++)
            {
                if (!RowsEqual(visuals[i].Row, rows[i])) { identical = false; break; }
            }
            if (identical)
            {
                SelectByTag(previousSelected, notify: false);
                return;
            }
        }

        visuals.Clear();
        rowsPanel.Children.Clear();
        selectedIndex = -1;

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var index = i;
            var visual = CreateRowVisual(index, row);
            visuals.Add(visual);
            rowsPanel.Children.Add(visual.Container);
        }

        if (previousSelected is not null)
            SelectByTag(previousSelected, notify: false);
        else if (visuals.Count > 0)
            SetSelectedIndex(0, notify: false);

        RefreshTheme();
    }

    public void SelectByTag(object? tag, bool notify = true)
    {
        if (tag is null) { SetSelectedIndex(-1, notify); return; }
        for (var i = 0; i < visuals.Count; i++)
        {
            if (Equals(visuals[i].Row.Tag, tag))
            {
                SetSelectedIndex(i, notify);
                return;
            }
        }
        if (visuals.Count > 0) SetSelectedIndex(0, notify);
        else SetSelectedIndex(-1, notify);
    }

    public void SetSelectedIndex(int index, bool notify = true)
    {
        var clamped = visuals.Count == 0 ? -1 : Math.Clamp(index, -1, visuals.Count - 1);
        if (selectedIndex == clamped) { RefreshRowSelectionStates(); return; }
        selectedIndex = clamped;
        RefreshRowSelectionStates();
        if (notify) SelectionChanged?.Invoke(SelectedTag);
    }

    public void ApplyPalette(RhinePalette next)
    {
        palette = next;
        RefreshTheme();
    }

    private void RefreshTheme()
    {
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;

        headerBorder.Background = highContrast ? SystemColors.ControlBrush : p.SurfaceSubtle.ToBrush();
        headerBorder.BorderBrush = highContrast ? SystemColors.WindowTextBrush : p.StructureBorderStrong.ToBrush();
        foreach (var child in headerGrid.Children)
        {
            if (child is TextBlock tb)
                tb.Foreground = highContrast ? SystemColors.WindowTextBrush : p.InkMuted.ToBrush();
        }
        RefreshRowSelectionStates();
    }

    private void RefreshRowSelectionStates()
    {
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;

        for (var i = 0; i < visuals.Count; i++)
        {
            var v = visuals[i];
            var selected = i == selectedIndex;
            var hovered = v.Container.IsMouseOver;

            v.Container.ApplyPalette(p);
            v.Container.CustomFill = highContrast
                ? (selected ? SystemColors.HighlightColor : SystemColors.WindowColor)
                : selected ? p.SignalAmberSurface.ToMedia()
                : hovered ? p.SurfaceSubtle.ToMedia()
                : (i % 2 == 0 ? p.SurfaceElevated : p.CanvasBackdropSolid).ToMedia();
            v.Container.CustomBorder = highContrast
                ? (selected ? SystemColors.HighlightColor : SystemColors.WindowTextColor)
                : (selected ? p.SignalAmber : p.StructureBorder).ToMedia();
            v.Container.LeftStripeColor = highContrast
                ? (selected ? SystemColors.HighlightTextColor : SystemColors.WindowTextColor)
                : (selected ? p.SignalAmberBright.ToMedia() : (Color?)null);
            v.Lamp.SetState(v.Row.StatusState, p);

            for (var c = 0; c < v.Cells.Count; c++)
            {
                v.Cells[c].Foreground = highContrast
                    ? (selected ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush)
                    : (c == 0 ? p.InkPrimary : p.InkSecondary).ToBrush();
            }
        }
    }

    private RowVisual CreateRowVisual(int index, RhineGridRow row)
    {
        var container = new RhinePanel
        {
            ChamferTopLeft = 1,
            ChamferTopRight = 5,
            ChamferBottomRight = 1,
            ChamferBottomLeft = 1,
            BorderStrokeThickness = 0.8,
            Margin = new Thickness(0, 0, 0, 3),
            Cursor = Cursors.Hand,
            Focusable = true
        };
        container.ColumnDefinitions.Add(new() { Width = new(18) });
        for (var i = 0; i < columns.Count; i++)
            container.ColumnDefinitions.Add(new() { Width = columns[i].Width });

        var lamp = new RhineStatusLamp { Margin = new Thickness(8, 0, 0, 0), ToolTip = row.StatusTooltip };
        container.Children.Add(lamp);

        var cellBlocks = new List<TextBlock>(columns.Count);
        for (var i = 0; i < columns.Count; i++)
        {
            var text = i < row.Cells.Count ? row.Cells[i] : "";
            var col = columns[i];
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = col.IsMonospace ? RhineTheme.MonoMediaFont : RhineTheme.PrimaryMediaFont,
                FontSize = col.IsMonospace ? 11.5 : 12.5,
                FontWeight = i == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 7, 8, 7),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            SetColumn(tb, i + 1);
            container.Children.Add(tb);
            cellBlocks.Add(tb);
        }

        AutomationProperties.SetName(container, row.Cells.Count > 0 ? row.Cells[0] : "Row");
        container.MouseEnter += (_, _) => RefreshRowSelectionStates();
        container.MouseLeave += (_, _) => RefreshRowSelectionStates();
        container.MouseLeftButtonDown += (_, e) =>
        {
            container.Focus();
            SetSelectedIndex(index);
            if (e.ClickCount >= 2)
                RowActivated?.Invoke(row.Tag);
            e.Handled = true;
        };
        container.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                RowActivated?.Invoke(row.Tag);
                e.Handled = true;
            }
            else if (e.Key == Key.Down && index + 1 < visuals.Count)
            {
                SetSelectedIndex(index + 1);
                visuals[index + 1].Container.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Up && index > 0)
            {
                SetSelectedIndex(index - 1);
                visuals[index - 1].Container.Focus();
                e.Handled = true;
            }
        };

        return new(row, container, lamp, cellBlocks);
    }

    private static bool RowsEqual(RhineGridRow a, RhineGridRow b)
    {
        if (!Equals(a.Tag, b.Tag) || a.StatusState != b.StatusState || a.StatusTooltip != b.StatusTooltip || a.Cells.Count != b.Cells.Count)
            return false;
        for (var i = 0; i < a.Cells.Count; i++)
            if (!string.Equals(a.Cells[i], b.Cells[i], StringComparison.Ordinal)) return false;
        return true;
    }

    private sealed class RowVisual(RhineGridRow row, RhinePanel container, RhineStatusLamp lamp, List<TextBlock> cells)
    {
        public readonly RhineGridRow Row = row;
        public readonly RhinePanel Container = container;
        public readonly RhineStatusLamp Lamp = lamp;
        public readonly List<TextBlock> Cells = cells;
    }
}
