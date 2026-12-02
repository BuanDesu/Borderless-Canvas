using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Controls;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Hosts;

/// <summary>Themed Rhine Lab WPF modal dialogs shared across Overview and Terminal hosts.</summary>
public static class RhineModals
{
    public static string? AskName(nint ownerHandle, string title, string initial)
    {
        var p = RhineTheme.Current;
        string? accepted = null;

        var dialog = new Window
        {
            Title = title,
            Width = 420,
            Height = 176,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            WindowStartupLocation = ownerHandle != 0 ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Background = p.CanvasBackdropSolid.ToBrush()
        };
        if (ownerHandle != 0) new WindowInteropHelper(dialog).Owner = ownerHandle;
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(dialog);

        var shell = new RhinePanel
        {
            ShowCornerTicks = true,
            CustomFill = p.SurfaceElevated.ToMedia(),
            CustomBorder = p.SignalAmber.ToMedia(),
            BorderStrokeThickness = 1.4,
            LeftStripeColor = p.SignalAmberBright.ToMedia()
        };
        shell.SetChamfer(4);
        shell.ChamferTopRight = 12;

        var inner = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(16, 14, 16, 14) };
        inner.Children.Add(new TextBlock
        {
            Text = $"INPUT // {title.ToUpperInvariant()}",
            FontFamily = RhineTheme.DisplayMediaFont,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = p.SignalAmber.ToBrush(),
            Margin = new Thickness(0, 0, 0, 10)
        });

        var field = new TextBox
        {
            Text = initial,
            MaxLength = BookmarkCollection.MaxNameLength,
            FontFamily = RhineTheme.PrimaryMediaFont,
            FontSize = 13,
            Padding = new Thickness(8, 6, 8, 6),
            Background = p.CanvasBackdropSolid.ToBrush(),
            Foreground = p.InkPrimary.ToBrush(),
            BorderBrush = p.StructureBorderStrong.ToBrush(),
            CaretBrush = p.SignalAmberBright.ToBrush()
        };
        inner.Children.Add(field);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancelBtn = new RhineButton { Content = "取消", MinWidth = 88, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        cancelBtn.ApplyPalette(p);
        cancelBtn.Click += (_, _) => dialog.DialogResult = false;

        var saveBtn = new RhineButton { Content = "确认保存", Tone = RhineButtonTone.PrimaryAmber, MinWidth = 98, IsDefault = true };
        saveBtn.ApplyPalette(p);
        saveBtn.Click += (_, _) =>
        {
            var value = field.Text.Trim();
            if (!string.IsNullOrWhiteSpace(value)) { accepted = value; dialog.DialogResult = true; }
        };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(saveBtn);
        inner.Children.Add(buttons);
        shell.Children.Add(inner);
        dialog.Content = shell;
        dialog.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };

        return dialog.ShowDialog() == true ? accepted : null;
    }

    public static void ShowBookmarkManager(nint ownerHandle, BookmarkLibrary library, Func<PointD> camera, Func<bool> canJump, Func<Guid, string> jump)
    {
        var p = RhineTheme.Current;
        var dialog = new Window
        {
            Title = "工作区管理",
            Width = 820,
            Height = 560,
            MinWidth = 640,
            MinHeight = 420,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResize,
            ShowInTaskbar = false,
            Topmost = true,
            WindowStartupLocation = ownerHandle != 0 ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Background = p.CanvasBackdropSolid.ToBrush()
        };
        if (ownerHandle != 0) new WindowInteropHelper(dialog).Owner = ownerHandle;
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(dialog);

        var shell = new RhinePanel
        {
            ShowCornerTicks = true,
            CustomFill = p.CanvasBackdropSolid.ToMedia(),
            CustomBorder = p.StructureBorderStrong.ToMedia(),
            LeftStripeColor = p.SignalPhosphor.ToMedia()
        };
        shell.SetChamfer(4);
        shell.ChamferTopRight = 12;

        var layout = new Grid { Margin = new Thickness(16) };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var top = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        top.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        top.Children.Add(new TextBlock
        {
            Text = "WORKSPACES // 工作区与位置标签管理",
            FontFamily = RhineTheme.DisplayMediaFont,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Foreground = p.InkPrimary.ToBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        var closeBtn = new RhineButton { Content = "关闭", Padding = new Thickness(12, 5, 12, 5), IsCancel = true };
        closeBtn.ApplyPalette(p);
        closeBtn.Click += (_, _) => dialog.Close();
        Grid.SetColumn(closeBtn, 1);
        top.Children.Add(closeBtn);
        layout.Children.Add(top);

        var nameInput = new TextBox { MinWidth = 220, MaxLength = BookmarkCollection.MaxNameLength, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 6, 4), Background = p.SurfaceSubtle.ToBrush(), Foreground = p.InkPrimary.ToBrush(), BorderBrush = p.StructureBorderStrong.ToBrush() };
        var searchInput = new TextBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 4), Background = p.SurfaceSubtle.ToBrush(), Foreground = p.InkPrimary.ToBrush(), BorderBrush = p.StructureBorderStrong.ToBrush() };
        AutomationProperties.SetName(nameInput, "标签名称");
        AutomationProperties.SetName(searchInput, "搜索位置标签");

        var addBtn = new RhineButton { Content = "保存当前位置", Tone = RhineButtonTone.PrimaryAmber, Margin = new Thickness(0, 0, 6, 4) };
        var renameBtn = new RhineButton { Content = "重命名", Margin = new Thickness(0, 0, 6, 4) };
        var removeBtn = new RhineButton { Content = "删除", Margin = new Thickness(0, 0, 6, 4) };
        var goBtn = new RhineButton { Content = "跳转", Tone = RhineButtonTone.Phosphor, Margin = new Thickness(0, 0, 0, 4) };
        foreach (var b in new[] { addBtn, renameBtn, removeBtn, goBtn }) b.ApplyPalette(p);

        var actionsBar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        actionsBar.Children.Add(nameInput);
        actionsBar.Children.Add(addBtn);
        actionsBar.Children.Add(renameBtn);
        actionsBar.Children.Add(removeBtn);
        actionsBar.Children.Add(goBtn);
        Grid.SetRow(actionsBar, 1);
        layout.Children.Add(actionsBar);

        var posText = new TextBlock { FontFamily = RhineTheme.MonoMediaFont, FontSize = 11, Foreground = p.SignalPhosphor.ToBrush(), Margin = new Thickness(0, 2, 0, 6) };
        var queryStack = new StackPanel { Orientation = Orientation.Vertical };
        queryStack.Children.Add(searchInput);
        queryStack.Children.Add(posText);
        Grid.SetRow(queryStack, 2);
        layout.Children.Add(queryStack);

        var grid = new RhineDataGrid("位置标签列表");
        grid.SetColumns([
            new("NAME // 名称", new(1.6, GridUnitType.Star)),
            new("COORDS // (X, Y)", new(1.8, GridUnitType.Star), IsMonospace: true),
            new("ID", new(86), IsMonospace: true)
        ]);
        grid.ApplyPalette(p);
        Grid.SetRow(grid, 3);
        layout.Children.Add(grid);

        var statusText = new TextBlock { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, Foreground = p.InkSecondary.ToBrush(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        var reloadBtn = new RhineButton { Content = "重新读取", Margin = new Thickness(0, 0, 6, 0) };
        var resetBtn = new RhineButton { Content = "备份并新建", Tone = RhineButtonTone.Alert };
        reloadBtn.ApplyPalette(p);
        resetBtn.ApplyPalette(p);
        var foot = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 8, 0, 0) };
        var footBtns = new StackPanel { Orientation = Orientation.Horizontal };
        footBtns.Children.Add(reloadBtn);
        footBtns.Children.Add(resetBtn);
        foot.Children.Add(footBtns);
        foot.Children.Add(statusText);
        Grid.SetRow(foot, 4);
        layout.Children.Add(foot);

        void Refresh(Guid? selectId = null)
        {
            var items = library.Collection.Search(searchInput.Text).ToArray();
            var rows = items.Select(e => new RhineGridRow(e.Id, [e.Name, $"({e.CameraPosition.X:G12}, {e.CameraPosition.Y:G12})", e.Id.ToString("N")[..8]], 1)).ToList();
            grid.SetRows(rows, selectId);
            var pos = camera();
            posText.Text = $"POS ({pos.X:G12}, {pos.Y:G12})  ·  {items.Length} / {library.Collection.Items.Count}";
            statusText.Text = library.Message;
            var hasSel = grid.SelectedTag is Guid;
            addBtn.IsEnabled = library.CanWrite;
            renameBtn.IsEnabled = removeBtn.IsEnabled = library.CanWrite && hasSel;
            goBtn.IsEnabled = canJump() && hasSel;
            resetBtn.Visibility = library.CanBackupAndReset ? Visibility.Visible : Visibility.Collapsed;
        }

        grid.SelectionChanged += tag =>
        {
            if (tag is Guid id && library.Collection.Items.FirstOrDefault(e => e.Id == id) is { } entry)
                nameInput.Text = entry.Name;
            renameBtn.IsEnabled = removeBtn.IsEnabled = library.CanWrite && tag is Guid;
            goBtn.IsEnabled = canJump() && tag is Guid;
        };
        grid.RowActivated += tag => { if (canJump() && tag is Guid id) statusText.Text = jump(id); };
        searchInput.TextChanged += (_, _) => Refresh(grid.SelectedTag as Guid?);
        addBtn.Click += (_, _) => { var added = library.Add(nameInput.Text, camera()); if (added is not null) { searchInput.Clear(); Refresh(added.Id); } else Refresh(null); };
        renameBtn.Click += (_, _) => { if (grid.SelectedTag is Guid id) library.Rename(id, nameInput.Text); Refresh(grid.SelectedTag as Guid?); };
        removeBtn.Click += (_, _) => { if (grid.SelectedTag is Guid id) library.Remove(id); Refresh(null); };
        goBtn.Click += (_, _) => { if (canJump() && grid.SelectedTag is Guid id) statusText.Text = jump(id); };
        reloadBtn.Click += (_, _) => { library.Reload(); Refresh(grid.SelectedTag as Guid?); };
        resetBtn.Click += (_, _) => { library.BackupAndReset(); Refresh(null); };

        Refresh();
        shell.Children.Add(layout);
        dialog.Content = shell;
        dialog.ShowDialog();
    }
}
