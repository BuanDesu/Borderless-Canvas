using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Controls;

public sealed record RhineNavItem(string Id, string Code, string Title, bool Attention = false, string? Badge = null);

/// <summary>Numbered vertical telemetry navigation rail that collapses cleanly into a horizontal bar in compact widths.</summary>
public sealed class RhineNavRail : Border
{
    private readonly StackPanel itemsPanel = new() { Orientation = Orientation.Vertical };
    private readonly List<ItemSlot> slots = new();
    private RhinePalette palette = RhineTheme.Current;
    private int selectedIndex;
    private bool compactHorizontal;

    public event Action<int>? SelectedIndexChanged;

    public RhineNavRail()
    {
        Child = itemsPanel;
        Padding = new Thickness(8, 10, 8, 10);
        BorderThickness = new Thickness(0, 0, 1, 0);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        ApplyPalette(palette);
    }

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            if (slots.Count == 0) { selectedIndex = 0; return; }
            var clamped = Math.Clamp(value, 0, slots.Count - 1);
            if (selectedIndex == clamped) { RefreshStates(); return; }
            selectedIndex = clamped;
            RefreshStates();
            SelectedIndexChanged?.Invoke(selectedIndex);
        }
    }

    public bool CompactHorizontal
    {
        get => compactHorizontal;
        set
        {
            if (compactHorizontal == value) return;
            compactHorizontal = value;
            itemsPanel.Orientation = value ? Orientation.Horizontal : Orientation.Vertical;
            Padding = value ? new Thickness(8, 6, 8, 6) : new Thickness(8, 10, 8, 10);
            BorderThickness = value ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
            RebuildLayout();
        }
    }

    public void SetItems(IReadOnlyList<RhineNavItem> items)
    {
        slots.Clear();
        itemsPanel.Children.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var item = items[i];
            var slot = CreateSlot(index, item);
            slots.Add(slot);
            itemsPanel.Children.Add(slot.Button);
        }
        if (slots.Count > 0)
            selectedIndex = Math.Clamp(selectedIndex, 0, slots.Count - 1);
        else
            selectedIndex = 0;
        RefreshStates();
    }

    public void UpdateAttention(int index, bool attention, string? badge = null)
    {
        if (index < 0 || index >= slots.Count) return;
        var slot = slots[index];
        slot.Item = slot.Item with { Attention = attention, Badge = badge };
        slot.Badge.Text = badge ?? "";
        slot.Badge.Visibility = string.IsNullOrEmpty(badge) ? Visibility.Collapsed : Visibility.Visible;
        RefreshSlotState(slot, index == selectedIndex);
    }

    public void ApplyPalette(RhinePalette next)
    {
        palette = next;
        var highContrast = next.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : next;
        Background = highContrast ? SystemColors.WindowBrush : Brushes.Transparent;
        BorderBrush = highContrast ? SystemColors.WindowTextBrush : p.StructureBorder.ToBrush();
        RefreshStates();
    }

    private void RebuildLayout()
    {
        foreach (var slot in slots)
        {
            slot.Button.Margin = compactHorizontal ? new Thickness(0, 0, 6, 0) : new Thickness(0, 0, 0, 10);
            slot.Button.MinWidth = compactHorizontal ? 0 : 136;
            slot.Button.MinHeight = compactHorizontal ? 0 : 66;
            slot.Button.Padding = compactHorizontal ? new Thickness(8, 6, 8, 6) : new Thickness(14, 14, 14, 14);
            slot.Code.Visibility = compactHorizontal ? Visibility.Collapsed : Visibility.Visible;
        }
        RefreshStates();
    }

    private ItemSlot CreateSlot(int index, RhineNavItem item)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var lamp = new RhineStatusLamp { Margin = new Thickness(0, 0, 9, 0) };

        var stack = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        var code = new TextBlock
        {
            Text = item.Code,
            FontFamily = RhineTheme.MonoMediaFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Visibility = compactHorizontal ? Visibility.Collapsed : Visibility.Visible
        };
        var title = new TextBlock
        {
            Text = item.Title,
            FontFamily = RhineTheme.PrimaryMediaFont,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        stack.Children.Add(code);
        stack.Children.Add(title);
        Grid.SetColumn(stack, 1);

        var badge = new TextBlock
        {
            Text = item.Badge ?? "",
            FontFamily = RhineTheme.MonoMediaFont,
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            Visibility = string.IsNullOrEmpty(item.Badge) ? Visibility.Collapsed : Visibility.Visible
        };
        Grid.SetColumn(badge, 2);

        grid.Children.Add(lamp);
        grid.Children.Add(stack);
        grid.Children.Add(badge);

        var button = new RhineButton
        {
            Content = grid,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = compactHorizontal ? new Thickness(0, 0, 6, 0) : new Thickness(0, 0, 0, 10),
            MinWidth = compactHorizontal ? 0 : 136,
            MinHeight = compactHorizontal ? 0 : 66,
            Padding = compactHorizontal ? new Thickness(8, 6, 8, 6) : new Thickness(14, 14, 14, 14),
            ClickCue = Audio.RhineAudioCue.Lock
        };
        AutomationProperties.SetName(button, $"{item.Code} {item.Title}");
        button.Click += (_, _) => SelectedIndex = index;
        button.PreviewKeyDown += (_, e) => HandleSlotKey(index, e);

        return new(item, button, lamp, code, title, badge);
    }

    private void HandleSlotKey(int index, KeyEventArgs e)
    {
        if (slots.Count == 0) return;
        var prevKey = compactHorizontal ? Key.Left : Key.Up;
        var nextKey = compactHorizontal ? Key.Right : Key.Down;
        if (e.Key == prevKey)
        {
            var next = (index - 1 + slots.Count) % slots.Count;
            SelectedIndex = next;
            slots[next].Button.Focus();
            e.Handled = true;
        }
        else if (e.Key == nextKey)
        {
            var next = (index + 1) % slots.Count;
            SelectedIndex = next;
            slots[next].Button.Focus();
            e.Handled = true;
        }
    }

    private void RefreshStates()
    {
        for (var i = 0; i < slots.Count; i++)
            RefreshSlotState(slots[i], i == selectedIndex);
    }

    private void RefreshSlotState(ItemSlot slot, bool isSelected)
    {
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;
        slot.Button.Selected = isSelected;
        slot.Button.Tone = RhineButtonTone.Default;
        slot.Button.ApplyPalette(p);

        var fg = highContrast
            ? (isSelected ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush)
            : (isSelected ? p.InkPrimary : p.InkSecondary).ToBrush();
        var mutedFg = highContrast
            ? (isSelected ? SystemColors.HighlightTextBrush : SystemColors.GrayTextBrush)
            : (isSelected ? p.SignalAmber : p.InkMuted).ToBrush();

        slot.Title.Foreground = fg;
        slot.Code.Foreground = mutedFg;
        slot.Badge.Foreground = (slot.Item.Attention ? p.SignalAlert : p.SignalPhosphor).ToBrush();
        slot.Lamp.SetState(slot.Item.Attention ? 3 : isSelected ? 2 : 0, p);
    }

    private sealed class ItemSlot(RhineNavItem item, RhineButton button, RhineStatusLamp lamp, TextBlock code, TextBlock title, TextBlock badge)
    {
        public RhineNavItem Item = item;
        public readonly RhineButton Button = button;
        public readonly RhineStatusLamp Lamp = lamp;
        public readonly TextBlock Code = code;
        public readonly TextBlock Title = title;
        public readonly TextBlock Badge = badge;
    }
}
