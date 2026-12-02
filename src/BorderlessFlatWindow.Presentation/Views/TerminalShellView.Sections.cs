using System.Linq;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.Controls;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Views;

public sealed partial class TerminalShellView
{
    // ── Diagnostics module fields ──────────────────────────────────────────
    private readonly RhineButton subWinBtn = new() { Content = "02.1 窗口目录", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton subDispBtn = new() { Content = "02.2 显示器矩阵", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton subMapBtn = new() { Content = "02.3 实时地图", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton subBmBtn = new() { Content = "02.4 工作区标签", Padding = new Thickness(10, 5, 10, 5) };

    private readonly Grid diagWindowsPanel = new();
    private readonly CheckBox showExcludedCheck = new() { Content = "显示被排除的窗口", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock catalogSummaryText = new() { FontFamily = RhineTheme.MonoMediaFont, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
    private readonly RhineButton refreshCatalogBtn = new() { Content = "刷新目录", Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5 };
    private readonly RhineDataGrid windowsGrid = new("窗口目录列表");

    private readonly Grid diagDisplaysPanel = new();
    private readonly TextBlock displaySummaryText = new() { FontFamily = RhineTheme.MonoMediaFont, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock displayExplainText = new() { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly RhineButton refreshDisplaysBtn = new() { Content = "刷新显示器（只读）", Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5 };
    private readonly RhineDataGrid displaysGrid = new("显示器与坐标矩阵");

    private readonly Grid diagLiveMapPanel = new();
    private readonly RhineRadarPreview liveRadar = new();
    private readonly TextBlock liveStatusText = new() { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly RhineButton fitLiveBtn = new() { Content = "适应全图", Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5 };

    private readonly Grid diagBookmarksPanel = new();
    private readonly TextBox bmNameInput = new() { BorderThickness = new Thickness(1), Padding = new Thickness(8, 5, 8, 5), FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, MinWidth = 170, Background = Brushes.Transparent };
    private readonly TextBlock bmNamePlaceholder = new() { Text = "标签名称（允许重名）...", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 8, 0), IsHitTestVisible = false };
    private readonly Border bmNameFrame = new() { BorderThickness = new Thickness(1), MinWidth = 186, Margin = new Thickness(0, 0, 6, 4) };
    private readonly TextBox bmSearchInput = new() { BorderThickness = new Thickness(0), Padding = new Thickness(8, 5, 8, 5), FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, Background = Brushes.Transparent };
    private readonly TextBlock bmSearchPlaceholder = new() { Text = "QUERY // 搜索位置标签...", FontFamily = RhineTheme.MonoMediaFont, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 8, 0), IsHitTestVisible = false };
    private readonly Border bmSearchFrame = new() { BorderThickness = new Thickness(1) };
    private readonly TextBlock bmPosText = new() { FontFamily = RhineTheme.MonoMediaFont, FontSize = 11, Margin = new Thickness(0, 4, 0, 6) };
    private readonly TextBlock bmStatusText = new() { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly RhineButton workspaceSave = new() { Content = "保存布局", Tone = RhineButtonTone.PrimaryAmber, Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton workspaceUpdate = new() { Content = "更新布局", Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton workspaceEdit = new() { Content = "成员 / 启动项", Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton bmAddBtn = new() { Content = "保存位置", Tone = RhineButtonTone.PrimaryAmber, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton bmRenameBtn = new() { Content = "重命名", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton bmRemoveBtn = new() { Content = "删除", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton bmJumpBtn = new() { Content = "跳转视角", Tone = RhineButtonTone.Phosphor, Padding = new Thickness(10, 5, 10, 5) };
    private readonly RhineButton bmReloadBtn = new() { Content = "重新读取", Padding = new Thickness(9, 4, 9, 4), FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0) };
    private readonly RhineButton bmResetBtn = new() { Content = "备份并新建", Tone = RhineButtonTone.Alert, Padding = new Thickness(9, 4, 9, 4), FontSize = 11.5 };
    private readonly RhineDataGrid bookmarksGrid = new("位置标签列表");

    // ── Recovery module fields ─────────────────────────────────────────────
    private readonly RhinePanel recoveryAlertCard = new() { ShowCornerTicks = true, Margin = new Thickness(0, 8, 0, 10) };
    private readonly TextBox recoveryPathBox = new() { IsReadOnly = true, BorderThickness = new Thickness(1), Padding = new Thickness(8, 5, 8, 5), FontFamily = RhineTheme.MonoMediaFont, FontSize = 11 };
    private readonly TextBlock recoverySummaryText = new() { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock recoveryHintText = new()
    {
        Text = "独立恢复工具核验窗口身份和标记后，还原接管前的位置、尺寸和显示状态。\n便携包可执行 Recover.cmd 独立恢复；Inspect-Recovery.cmd 只检查日志。",
        FontFamily = RhineTheme.PrimaryMediaFont,
        FontSize = 11.5,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 10, 0, 0)
    };
    private readonly RhineButton recoverRunBtn = new() { Content = "启动独立恢复程序", Tone = RhineButtonTone.Alert, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
    private readonly RhineButton recoverRefreshBtn = new() { Content = "检查恢复日志", Padding = new Thickness(12, 6, 12, 6) };

    // ── Settings module fields ─────────────────────────────────────────────
    private readonly RhineButton cfgThemeSystemBtn = new() { Content = "跟随系统", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton cfgThemeLightBtn = new() { Content = "Clinical Light · 亮色实验", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton cfgThemeDarkBtn = new() { Content = "Terminal Dark · 暗黑终端", Padding = new Thickness(12, 6, 12, 6), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton cfgFxScanBtn = new() { Content = "SCAN 激光扫描", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 4), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton cfgFxIrisBtn = new() { Content = "IRIS 光学光圈", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 4), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton cfgFxDecodeBtn = new() { Content = "DECODE 矩阵解码", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 4), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton cfgFxDoorsBtn = new() { Content = "DOORS 斜切闸门", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 5, 4), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton cfgFxReducedBtn = new() { Content = "极简模式", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 0, 4), ClickCue = RhineAudioCue.Lock };
    private readonly CheckBox cfgAnimateCheck = new() { Content = "界面与镜头缓动动画（遵循系统减弱动态效果）", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox cfgPrologueCheck = new() { Content = "冷启动与首次接管画布时播放莱茵授权序幕", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox cfgWallpaperPortalsCheck = new() { Content = "空间总览背景开槽透出模糊/像素化桌面壁纸", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox cfgSoundCheck = new() { Content = "启用 Rhine × YoRHa 交互合成音效（滚轮平移保持静音）", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
    private readonly Slider cfgVolumeSlider = new() { Minimum = 0, Maximum = 100, Width = 140, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
    private readonly TextBlock cfgVolumeLabel = new() { FontFamily = RhineTheme.MonoMediaFont, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Text = "70%" };
    private readonly RhineButton cfgTestAudioBtn = new() { Content = "试听晶体音", Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Margin = new Thickness(8, 0, 6, 0), ClickCue = RhineAudioCue.Confirm };
    private readonly RhineButton cfgReplayPrologueBtn = new() { Content = "▶ 演示授权序幕", Padding = new Thickness(9, 4, 9, 4), FontSize = 11, ClickCue = RhineAudioCue.AuthSweep };
    private readonly CheckBox cfgAutoAdmitCheck = new() { Content = "运行中自动纳入新出现的常规窗口", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox cfgShortcutMenuCheck = new() { Content = "注册桌面快捷方式右键入口", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock cfgWarningText = new() { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBox telemetryPreviewBox = new() { IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(1), Padding = new Thickness(8), FontFamily = RhineTheme.MonoMediaFont, FontSize = 11 };
    private readonly RhineButton cfgKeysDialogBtn = new() { Content = "高级键位与触控滚轮标定...", Tone = RhineButtonTone.PrimaryAmber, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0) };
    private readonly RhineButton cfgReloadBtn = new() { Content = "重读配置", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 6, 0) };
    private readonly RhineButton cfgSaveBtn = new() { Content = "保存配置", Padding = new Thickness(10, 6, 10, 6) };

    private bool updatingSettingsControls;
    private string bookmarkQueryText = "";
    private Guid? lastSyncedBookmarkSelection;
    private string lastSyncedBookmarkQuery = "";

    public RhineDataGrid WindowsGrid => windowsGrid;
    public RhineDataGrid DisplaysGrid => displaysGrid;
    public RhineDataGrid BookmarksGrid => bookmarksGrid;
    public RhineRadarPreview LiveRadar => liveRadar;
    public RhineRadarPreview ManagedRadar => managedRadar;

    public string BookmarkNameInput { get => bmNameInput.Text; set => bmNameInput.Text = value; }
    public string BookmarkSearchInput { get => bmSearchInput.Text; set => bmSearchInput.Text = value; }
    public void ClearBookmarkSearch() => bmSearchInput.Clear();

    private void BuildDiagnosticsPage()
    {
        diagnosticsPage.RowDefinitions.Add(new() { Height = GridLength.Auto });
        diagnosticsPage.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

        var tabsBar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        subWinBtn.Click += (_, _) => SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.Windows);
        subDispBtn.Click += (_, _) => SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.Displays);
        subMapBtn.Click += (_, _) => SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.LiveMap);
        subBmBtn.Click += (_, _) => SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.Bookmarks);
        tabsBar.Children.Add(subWinBtn);
        tabsBar.Children.Add(subDispBtn);
        tabsBar.Children.Add(subMapBtn);
        tabsBar.Children.Add(subBmBtn);
        diagnosticsPage.Children.Add(tabsBar);

        var body = new Grid();
        SetRow(body, 1);

        BuildWindowsSubView();
        BuildDisplaysSubView();
        BuildLiveMapSubView();
        BuildBookmarksSubView();

        body.Children.Add(diagWindowsPanel);
        body.Children.Add(diagDisplaysPanel);
        body.Children.Add(diagLiveMapPanel);
        body.Children.Add(diagBookmarksPanel);
        diagnosticsPage.Children.Add(body);
    }

    private void BuildWindowsSubView()
    {
        diagWindowsPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        diagWindowsPanel.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

        var bar = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        showExcludedCheck.Checked += (_, _) => actions.SetShowExcluded?.Invoke(true);
        showExcludedCheck.Unchecked += (_, _) => actions.SetShowExcluded?.Invoke(false);
        refreshCatalogBtn.Click += (_, _) => actions.RefreshCatalog?.Invoke();
        bar.Children.Add(showExcludedCheck);
        SetColumn(catalogSummaryText, 1);
        bar.Children.Add(catalogSummaryText);
        SetColumn(refreshCatalogBtn, 2);
        bar.Children.Add(refreshCatalogBtn);
        diagWindowsPanel.Children.Add(bar);

        windowsGrid.SetColumns([
            new("TITLE // 标题", new(2.2, GridUnitType.Star)),
            new("STATUS // 状态", new(1.2, GridUnitType.Star), IsMonospace: true),
            new("BOUNDS // 坐标与尺寸", new(1.6, GridUnitType.Star), IsMonospace: true)
        ]);
        SetRow(windowsGrid, 1);
        diagWindowsPanel.Children.Add(windowsGrid);
    }

    private void BuildDisplaysSubView()
    {
        diagDisplaysPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        diagDisplaysPanel.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        diagDisplaysPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        diagDisplaysPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });

        diagDisplaysPanel.Children.Add(displaySummaryText);

        displaysGrid.SetColumns([
            new("DEVICE", new(1.5, GridUnitType.Star), IsMonospace: true),
            new("PRIMARY", new(72), IsMonospace: true),
            new("PHYSICAL", new(1.7, GridUnitType.Star), IsMonospace: true),
            new("WORKAREA", new(1.7, GridUnitType.Star), IsMonospace: true),
            new("DPI", new(106), IsMonospace: true)
        ]);
        SetRow(displaysGrid, 1);
        diagDisplaysPanel.Children.Add(displaysGrid);

        SetRow(displayExplainText, 2);
        diagDisplaysPanel.Children.Add(displayExplainText);

        var actionsBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        refreshDisplaysBtn.Click += (_, _) => actions.RefreshDisplays?.Invoke();
        actionsBar.Children.Add(refreshDisplaysBtn);
        SetRow(actionsBar, 3);
        diagDisplaysPanel.Children.Add(actionsBar);
    }

    private void BuildLiveMapSubView()
    {
        diagLiveMapPanel.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        diagLiveMapPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });

        diagLiveMapPanel.Children.Add(liveRadar);

        var bar = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        bar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        bar.Children.Add(liveStatusText);
        fitLiveBtn.Click += (_, _) => { liveRadar.FitToContent(); actions.FitLiveMap?.Invoke(); };
        SetColumn(fitLiveBtn, 1);
        bar.Children.Add(fitLiveBtn);
        SetRow(bar, 1);
        diagLiveMapPanel.Children.Add(bar);
    }

    private void BuildBookmarksSubView()
    {
        diagBookmarksPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        diagBookmarksPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        diagBookmarksPanel.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        diagBookmarksPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var editRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        AutomationProperties.SetName(bmNameInput, "标签名称");
        bmNameInput.BorderThickness = new Thickness(0);
        bmNameInput.TextChanged += (_, _) => bmNamePlaceholder.Visibility = bmNameInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var nameLayer = new Grid();
        nameLayer.Children.Add(bmNameInput);
        nameLayer.Children.Add(bmNamePlaceholder);
        bmNameFrame.Child = nameLayer;
        bmAddBtn.Click += (_, _) => actions.AddBookmark?.Invoke(bmNameInput.Text);
        bmRenameBtn.Click += (_, _) => { if (bookmarksGrid.SelectedTag is Guid id) actions.RenameBookmark?.Invoke(id, bmNameInput.Text); };
        bmRemoveBtn.Click += (_, _) => { if (bookmarksGrid.SelectedTag is Guid id) actions.RemoveBookmark?.Invoke(id); };
        bmJumpBtn.Click += (_, _) => { if (bookmarksGrid.SelectedTag is Guid id) actions.JumpBookmark?.Invoke(id); };

        editRow.Children.Add(bmNameFrame);
        workspaceSave.Click += (_, _) => actions.SaveWorkspace?.Invoke(bmNameInput.Text, null);
        workspaceUpdate.Click += (_, _) =>
        {
            if (bookmarksGrid.SelectedTag is Guid id && state.Bookmarks.FirstOrDefault(b => b.Id == id) is { } entry)
                actions.SaveWorkspace?.Invoke(entry.Name, id);
        };
        workspaceEdit.Click += (_, _) => { if (bookmarksGrid.SelectedTag is Guid id) actions.EditWorkspace?.Invoke(id); };
        editRow.Children.Add(workspaceSave);
        editRow.Children.Add(workspaceUpdate);
        editRow.Children.Add(workspaceEdit);
        editRow.Children.Add(bmAddBtn);
        editRow.Children.Add(bmRenameBtn);
        editRow.Children.Add(bmRemoveBtn);
        editRow.Children.Add(bmJumpBtn);
        diagBookmarksPanel.Children.Add(editRow);

        var queryRow = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetName(bmSearchInput, "搜索位置标签");
        bmSearchInput.TextChanged += (_, _) =>
        {
            bmSearchPlaceholder.Visibility = bmSearchInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            bookmarkQueryText = bmSearchInput.Text;
            actions.BookmarkQueryChanged?.Invoke(bookmarkQueryText);
        };
        bmSearchInput.KeyDown += (_, e) => { if (e.Key == Key.Enter && bookmarksGrid.SelectedTag is Guid id) { actions.JumpBookmark?.Invoke(id); e.Handled = true; } };
        var searchLayer = new Grid();
        searchLayer.Children.Add(bmSearchInput);
        searchLayer.Children.Add(bmSearchPlaceholder);
        bmSearchFrame.Child = searchLayer;
        queryRow.Children.Add(bmSearchFrame);
        queryRow.Children.Add(bmPosText);
        SetRow(queryRow, 1);
        diagBookmarksPanel.Children.Add(queryRow);

        bookmarksGrid.SetColumns([
            new("NAME // 标签名称", new(1.6, GridUnitType.Star)),
            new("COORDS // (X, Y)", new(1.8, GridUnitType.Star), IsMonospace: true),
            new("布局", new(92)),
            new("ID", new(86), IsMonospace: true)
        ]);
        bookmarksGrid.SelectionChanged += tag =>
        {
            if (tag is Guid id)
            {
                foreach (var entry in state.Bookmarks)
                    if (entry.Id == id) { bmNameInput.Text = entry.Name; break; }
            }
            UpdateBookmarkButtonStates();
        };
        bookmarksGrid.RowActivated += tag => { if (tag is Guid id) actions.JumpBookmark?.Invoke(id); };
        SetRow(bookmarksGrid, 2);
        diagBookmarksPanel.Children.Add(bookmarksGrid);

        var foot = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 8, 0, 0) };
        var fileBar = new StackPanel { Orientation = Orientation.Horizontal };
        bmReloadBtn.Click += (_, _) => actions.ReloadBookmarks?.Invoke();
        bmResetBtn.Click += (_, _) => actions.BackupResetBookmarks?.Invoke();
        fileBar.Children.Add(bmReloadBtn);
        fileBar.Children.Add(bmResetBtn);
        foot.Children.Add(fileBar);
        foot.Children.Add(bmStatusText);
        SetRow(foot, 3);
        diagBookmarksPanel.Children.Add(foot);
    }

    private void BuildRecoveryPage()
    {
        recoveryPage.RowDefinitions.Add(new() { Height = GridLength.Auto });
        recoveryPage.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        recoveryPage.RowDefinitions.Add(new() { Height = GridLength.Auto });

        AutomationProperties.SetName(recoveryPathBox, "本地恢复日志路径");
        recoveryPage.Children.Add(recoveryPathBox);

        recoveryAlertCard.SetChamfer(4);
        recoveryAlertCard.ChamferTopRight = 10;
        var cardInner = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(14) };
        cardInner.Children.Add(recoverySummaryText);
        cardInner.Children.Add(recoveryHintText);
        recoveryAlertCard.Children.Add(cardInner);
        SetRow(recoveryAlertCard, 1);
        recoveryPage.Children.Add(recoveryAlertCard);

        var actionsRow = new StackPanel { Orientation = Orientation.Horizontal };
        recoverRunBtn.Click += (_, _) => actions.RunRecovery?.Invoke();
        recoverRefreshBtn.Click += (_, _) => actions.RefreshRecovery?.Invoke();
        actionsRow.Children.Add(recoverRunBtn);
        actionsRow.Children.Add(recoverRefreshBtn);
        SetRow(actionsRow, 2);
        recoveryPage.Children.Add(actionsRow);
    }

    private void BuildSettingsPage()
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var stack = new StackPanel { Orientation = Orientation.Vertical };

        var themeCard = new RhinePanel { Margin = new Thickness(0, 0, 0, 10) };
        themeCard.SetChamfer(4);
        var themeInner = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12) };
        themeInner.Children.Add(new TextBlock { Text = "APPEARANCE // 莱茵终端主题预设", FontFamily = RhineTheme.DisplayMediaFont, FontSize = 11.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8), Tag = "AccentLabel" });
        var themeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        cfgThemeSystemBtn.Click += (_, _) => ApplyThemePreference(RhineThemePreference.System);
        cfgThemeLightBtn.Click += (_, _) => ApplyThemePreference(RhineThemePreference.Light);
        cfgThemeDarkBtn.Click += (_, _) => ApplyThemePreference(RhineThemePreference.Dark);
        themeRow.Children.Add(cfgThemeSystemBtn);
        themeRow.Children.Add(cfgThemeLightBtn);
        themeRow.Children.Add(cfgThemeDarkBtn);
        themeInner.Children.Add(themeRow);
        themeCard.Children.Add(themeInner);
        stack.Children.Add(themeCard);

        var behaviorCard = new RhinePanel { Elevation = 2, Margin = new Thickness(0, 0, 0, 10) };
        behaviorCard.SetChamfer(4);
        var behavInner = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12) };
        behavInner.Children.Add(new TextBlock { Text = "CALIBRATION // 调度与本地存储控制", FontFamily = RhineTheme.DisplayMediaFont, FontSize = 11.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8), Tag = "AccentLabel" });

        cfgAutoAdmitCheck.Checked += (_, _) => { if (!updatingSettingsControls) actions.SetAutomaticAdmission?.Invoke(true); };
        cfgAutoAdmitCheck.Unchecked += (_, _) => { if (!updatingSettingsControls) actions.SetAutomaticAdmission?.Invoke(false); };
        cfgShortcutMenuCheck.Checked += (_, _) => { if (!updatingSettingsControls) actions.SetShortcutMenu?.Invoke(true); };
        cfgShortcutMenuCheck.Unchecked += (_, _) => { if (!updatingSettingsControls) actions.SetShortcutMenu?.Invoke(false); };

        behavInner.Children.Add(cfgAutoAdmitCheck);
        behavInner.Children.Add(cfgShortcutMenuCheck);
        behavInner.Children.Add(cfgWarningText);

        var btnRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        cfgKeysDialogBtn.Click += (_, _) => actions.OpenNavigationSettings?.Invoke();
        cfgReloadBtn.Click += (_, _) => actions.ReloadPreferences?.Invoke();
        cfgSaveBtn.Click += (_, _) => actions.SavePreferences?.Invoke();
        btnRow.Children.Add(cfgKeysDialogBtn);
        btnRow.Children.Add(cfgReloadBtn);
        btnRow.Children.Add(cfgSaveBtn);
        behavInner.Children.Add(btnRow);
        behaviorCard.Children.Add(behavInner);
        stack.Children.Add(behaviorCard);

        var sensoryCard = new RhinePanel { Elevation = 2, Margin = new Thickness(0, 0, 0, 10) };
        sensoryCard.SetChamfer(4);
        var sensoryInner = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12) };
        sensoryInner.Children.Add(new TextBlock { Text = "SENSORY // 转场动画、壁纸开槽视窗与合成音效", FontFamily = RhineTheme.DisplayMediaFont, FontSize = 11.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8), Tag = "AccentLabel" });

        var fxRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        cfgFxScanBtn.Click += (_, _) => ApplyTransitionSelection(TransitionEffectKind.Scan);
        cfgFxIrisBtn.Click += (_, _) => ApplyTransitionSelection(TransitionEffectKind.Iris);
        cfgFxDecodeBtn.Click += (_, _) => ApplyTransitionSelection(TransitionEffectKind.Decode);
        cfgFxDoorsBtn.Click += (_, _) => ApplyTransitionSelection(TransitionEffectKind.Doors);
        cfgFxReducedBtn.Click += (_, _) => ApplyTransitionSelection(TransitionEffectKind.Reduced);
        fxRow.Children.Add(cfgFxScanBtn);
        fxRow.Children.Add(cfgFxIrisBtn);
        fxRow.Children.Add(cfgFxDecodeBtn);
        fxRow.Children.Add(cfgFxDoorsBtn);
        fxRow.Children.Add(cfgFxReducedBtn);
        sensoryInner.Children.Add(fxRow);

        cfgAnimateCheck.Checked += (_, _) => { if (!updatingSettingsControls) actions.SetAnimateOverview?.Invoke(true); };
        cfgAnimateCheck.Unchecked += (_, _) => { if (!updatingSettingsControls) actions.SetAnimateOverview?.Invoke(false); };
        cfgPrologueCheck.Checked += (_, _) => { if (!updatingSettingsControls) actions.SetShowPrologue?.Invoke(true); };
        cfgPrologueCheck.Unchecked += (_, _) => { if (!updatingSettingsControls) actions.SetShowPrologue?.Invoke(false); };
        cfgWallpaperPortalsCheck.Checked += (_, _) => { if (!updatingSettingsControls) actions.SetWallpaperPortals?.Invoke(true); };
        cfgWallpaperPortalsCheck.Unchecked += (_, _) => { if (!updatingSettingsControls) actions.SetWallpaperPortals?.Invoke(false); };
        cfgSoundCheck.Checked += (_, _) => { if (!updatingSettingsControls) actions.SetSoundEnabled?.Invoke(true); };
        cfgSoundCheck.Unchecked += (_, _) => { if (!updatingSettingsControls) actions.SetSoundEnabled?.Invoke(false); };
        cfgVolumeSlider.ValueChanged += (_, _) =>
        {
            var vol = Math.Clamp(cfgVolumeSlider.Value / 100.0, 0, 1);
            cfgVolumeLabel.Text = $"{(int)Math.Round(vol * 100)}%";
            if (!updatingSettingsControls) actions.SetSoundVolume?.Invoke(vol);
        };
        cfgTestAudioBtn.Click += (_, _) => RhineAudioEngine.Play(RhineAudioCue.Confirm);
        cfgReplayPrologueBtn.Click += (_, _) => actions.ReplayPrologue?.Invoke();

        sensoryInner.Children.Add(cfgAnimateCheck);
        sensoryInner.Children.Add(cfgPrologueCheck);
        sensoryInner.Children.Add(cfgWallpaperPortalsCheck);
        sensoryInner.Children.Add(cfgSoundCheck);

        var volRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        volRow.Children.Add(new TextBlock { Text = "音量", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Tag = "AccentLabel" });
        volRow.Children.Add(cfgVolumeSlider);
        volRow.Children.Add(cfgVolumeLabel);
        volRow.Children.Add(cfgTestAudioBtn);
        volRow.Children.Add(cfgReplayPrologueBtn);
        sensoryInner.Children.Add(volRow);

        sensoryCard.Children.Add(sensoryInner);
        stack.Children.Add(sensoryCard);

        telemetryPreviewBox.MinHeight = 140;
        stack.Children.Add(telemetryPreviewBox);
        scroll.Content = stack;
        settingsPage.Children.Add(scroll);
    }

    private void UpdateDiagnosticsSubViewVisibility()
    {
        subWinBtn.Selected = currentSubView == DiagnosticsSubView.Windows;
        subDispBtn.Selected = currentSubView == DiagnosticsSubView.Displays;
        subMapBtn.Selected = currentSubView == DiagnosticsSubView.LiveMap;
        subBmBtn.Selected = currentSubView == DiagnosticsSubView.Bookmarks;

        diagWindowsPanel.Visibility = currentSubView == DiagnosticsSubView.Windows ? Visibility.Visible : Visibility.Collapsed;
        diagDisplaysPanel.Visibility = currentSubView == DiagnosticsSubView.Displays ? Visibility.Visible : Visibility.Collapsed;
        diagLiveMapPanel.Visibility = currentSubView == DiagnosticsSubView.LiveMap ? Visibility.Visible : Visibility.Collapsed;
        diagBookmarksPanel.Visibility = currentSubView == DiagnosticsSubView.Bookmarks ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyDiagnosticsState(TerminalState next)
    {
        showExcludedCheck.IsChecked = next.ShowExcluded;
        catalogSummaryText.Text = next.CatalogSummary;

        var winRows = new List<RhineGridRow>(next.Windows.Count);
        foreach (var w in next.Windows)
            winRows.Add(new RhineGridRow(w.Id, [w.Title, w.StatusText, w.BoundsText], w.StatusState, w.StatusText));
        windowsGrid.SetRows(winRows);

        displaySummaryText.Text = next.DisplaySummary;
        displayExplainText.Text = "每屏采用 Windows 工作区与系统缩放；世界坐标按 96 DPI 逻辑单位记录，允许多屏负坐标。\n"
            + (string.IsNullOrEmpty(next.DisplayFailure) ? "每块屏幕拥有独立相机与返回记录，共享同一世界空间。" : next.DisplayFailure);
        var dispRows = new List<RhineGridRow>(next.Displays.Count);
        foreach (var d in next.Displays)
            dispRows.Add(new RhineGridRow(d.DeviceName, [d.DeviceName, d.IsPrimary ? "PRIMARY" : "EXT", d.PhysicalBounds, d.WorkAreaBounds, d.DpiText], d.IsPrimary ? 1 : 0));
        displaysGrid.SetRows(dispRows);

        liveRadar.BindWorkspace(next.LiveWorkspace, next.LiveViewports);
        liveStatusText.Text = next.LiveStatusText;

        bmPosText.Text = $"POS // {next.BookmarkPositionText}  ·  TOTAL {next.Bookmarks.Count}";
        bmStatusText.Text = next.BookmarkStatusText;
        var bmRows = new List<RhineGridRow>(next.Bookmarks.Count);
        foreach (var b in next.Bookmarks)
            bmRows.Add(new RhineGridRow(b.Id, [b.Name, b.CoordinateText, b.Members is { } count ? $"{count} 个窗口" : "仅位置", b.ShortId], 1));
        bookmarksGrid.SetRows(bmRows);
        var currentSelected = bookmarksGrid.SelectedTag as Guid?;
        if (currentSelected != lastSyncedBookmarkSelection || !string.Equals(bookmarkQueryText, lastSyncedBookmarkQuery, StringComparison.Ordinal))
        {
            lastSyncedBookmarkSelection = currentSelected;
            lastSyncedBookmarkQuery = bookmarkQueryText;
            if (currentSelected is { } selId)
            {
                foreach (var entry in next.Bookmarks)
                    if (entry.Id == selId) { bmNameInput.Text = entry.Name; break; }
            }
        }
        UpdateBookmarkButtonStates();
    }

    private void UpdateBookmarkButtonStates()
    {
        var hasSel = bookmarksGrid.SelectedTag is Guid;
        bmAddBtn.IsEnabled = state.BookmarkCanWrite;
        bmRenameBtn.IsEnabled = bmRemoveBtn.IsEnabled = state.BookmarkCanWrite && hasSel;
        bmJumpBtn.IsEnabled = state.BookmarkCanJump && hasSel;
        var selected = bookmarksGrid.SelectedTag is Guid id ? state.Bookmarks.FirstOrDefault(b => b.Id == id) : null;
        bmJumpBtn.Content = selected?.Members is null ? "跳转" : "打开并复原";
        workspaceSave.IsEnabled = state.BookmarkCanWrite && state.WorkspaceCanCapture;
        workspaceUpdate.IsEnabled = workspaceSave.IsEnabled && hasSel;
        workspaceEdit.IsEnabled = selected?.Members is not null;
        bmResetBtn.Visibility = state.BookmarkCanBackupReset ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyRecoveryState(TerminalState next)
    {
        recoveryPathBox.Text = next.RecoveryJournalPath;
        recoverySummaryText.Text = next.RecoverySummary;
        recoverRunBtn.IsEnabled = next.CanRecover && !next.IsRecoveryRunning;
        recoverRefreshBtn.IsEnabled = next.CanRefreshRecovery && !next.IsRecoveryRunning;
        recoveryAlertCard.LeftStripeColor = (next.IsRecoveryAttention ? palette.SignalAlert : palette.SignalPhosphor).ToMedia();
    }

    private void ApplyTransitionSelection(TransitionEffectKind next)
    {
        actions.SetTransitionStyle?.Invoke(next);
        if (!synthetic && IsLoaded)
            stageTransition.Play(next, palette, state.AnimateOverview, 360);
    }

    private void ApplySettingsState(TerminalState next)
    {
        updatingSettingsControls = true;
        try
        {
            cfgThemeSystemBtn.Selected = next.ThemePreference == RhineThemePreference.System;
            cfgThemeLightBtn.Selected = next.ThemePreference == RhineThemePreference.Light;
            cfgThemeDarkBtn.Selected = next.ThemePreference == RhineThemePreference.Dark;
            cfgFxScanBtn.Selected = next.TransitionStyle == TransitionEffectKind.Scan;
            cfgFxIrisBtn.Selected = next.TransitionStyle == TransitionEffectKind.Iris;
            cfgFxDecodeBtn.Selected = next.TransitionStyle == TransitionEffectKind.Decode;
            cfgFxDoorsBtn.Selected = next.TransitionStyle == TransitionEffectKind.Doors;
            cfgFxReducedBtn.Selected = next.TransitionStyle == TransitionEffectKind.Reduced;
            cfgAnimateCheck.IsChecked = next.AnimateOverview;
            cfgPrologueCheck.IsChecked = next.ShowPrologue;
            cfgWallpaperPortalsCheck.IsChecked = next.WallpaperPortals;
            cfgSoundCheck.IsChecked = next.SoundEnabled;
            cfgVolumeSlider.Value = Math.Clamp(next.SoundVolume * 100.0, 0, 100);
            cfgVolumeLabel.Text = $"{(int)Math.Round(next.SoundVolume * 100)}%";
            cfgAutoAdmitCheck.IsChecked = next.AutomaticAdmission;
            cfgShortcutMenuCheck.IsChecked = next.ShortcutMenu;
            cfgWarningText.Text = next.PreferencesWarning;
            cfgWarningText.Visibility = string.IsNullOrWhiteSpace(next.PreferencesWarning) ? Visibility.Collapsed : Visibility.Visible;
            telemetryPreviewBox.Text = next.InputTelemetryText;
        }
        finally { updatingSettingsControls = false; }
    }

    private void ApplyDiagnosticsTheme(RhinePalette p, bool highContrast)
    {
        _ = highContrast;
        subWinBtn.ApplyPalette(p); subDispBtn.ApplyPalette(p); subMapBtn.ApplyPalette(p); subBmBtn.ApplyPalette(p);
        showExcludedCheck.Foreground = p.InkPrimary.ToBrush();
        catalogSummaryText.Foreground = p.InkMuted.ToBrush();
        refreshCatalogBtn.ApplyPalette(p);
        windowsGrid.ApplyPalette(p);

        displaySummaryText.Foreground = p.InkPrimary.ToBrush();
        displayExplainText.Foreground = p.InkMuted.ToBrush();
        refreshDisplaysBtn.ApplyPalette(p);
        displaysGrid.ApplyPalette(p);

        liveRadar.ApplyPalette(p);
        liveStatusText.Foreground = p.InkSecondary.ToBrush();
        fitLiveBtn.ApplyPalette(p);

        StyleInputBox(bmNameInput, p);
        StyleInputBox(bmSearchInput, p);
        bmNameInput.Background = bmSearchInput.Background = Brushes.Transparent;
        bmNameFrame.Background = bmSearchFrame.Background = p.SurfaceSubtle.ToBrush();
        bmNameFrame.BorderBrush = bmSearchFrame.BorderBrush = p.StructureBorderStrong.ToBrush();
        bmNamePlaceholder.Foreground = bmSearchPlaceholder.Foreground = p.InkMuted.ToBrush();
        bmPosText.Foreground = p.SignalPhosphor.ToBrush();
        bmStatusText.Foreground = p.InkSecondary.ToBrush();
        workspaceSave.ApplyPalette(p); workspaceUpdate.ApplyPalette(p); workspaceEdit.ApplyPalette(p);
        bmAddBtn.ApplyPalette(p); bmRenameBtn.ApplyPalette(p); bmRemoveBtn.ApplyPalette(p); bmJumpBtn.ApplyPalette(p);
        bmReloadBtn.ApplyPalette(p); bmResetBtn.ApplyPalette(p);
        bookmarksGrid.ApplyPalette(p);
    }

    private void ApplyRecoveryTheme(RhinePalette p, bool highContrast)
    {
        _ = highContrast;
        StyleInputBox(recoveryPathBox, p);
        recoveryAlertCard.ApplyPalette(p);
        recoveryAlertCard.CustomFill = p.SurfaceElevated.ToMedia();
        recoveryAlertCard.CustomBorder = (state.IsRecoveryAttention ? p.SignalAlert : p.StructureBorderStrong).ToMedia();
        recoverySummaryText.Foreground = p.InkPrimary.ToBrush();
        recoveryHintText.Foreground = p.InkMuted.ToBrush();
        recoverRunBtn.ApplyPalette(p);
        recoverRefreshBtn.ApplyPalette(p);
    }

    private void ApplySettingsTheme(RhinePalette p, bool highContrast)
    {
        _ = highContrast;
        foreach (var child in ((StackPanel)((ScrollViewer)settingsPage.Children[0]).Content).Children)
        {
            if (child is RhinePanel card)
            {
                card.ApplyPalette(p);
                card.CustomFill = null;
                card.CustomBorder = p.StructureBorderStrong.ToMedia();
                if (card.Children[0] is StackPanel inner)
                {
                    foreach (var el in inner.Children)
                    {
                        if (el is TextBlock tb && Equals(tb.Tag, "AccentLabel"))
                            tb.Foreground = p.SignalAmber.ToBrush();
                        else if (el is WrapPanel wp)
                            foreach (var wChild in wp.Children)
                                if (wChild is TextBlock wtb && Equals(wtb.Tag, "AccentLabel"))
                                    wtb.Foreground = p.InkSecondary.ToBrush();
                    }
                }
            }
        }
        cfgThemeSystemBtn.ApplyPalette(p);
        cfgThemeLightBtn.ApplyPalette(p);
        cfgThemeDarkBtn.ApplyPalette(p);
        cfgFxScanBtn.ApplyPalette(p);
        cfgFxIrisBtn.ApplyPalette(p);
        cfgFxDecodeBtn.ApplyPalette(p);
        cfgFxDoorsBtn.ApplyPalette(p);
        cfgFxReducedBtn.ApplyPalette(p);
        cfgTestAudioBtn.ApplyPalette(p);
        cfgReplayPrologueBtn.ApplyPalette(p);
        var fg = p.InkPrimary.ToBrush();
        cfgAnimateCheck.Foreground = cfgPrologueCheck.Foreground = cfgWallpaperPortalsCheck.Foreground = cfgSoundCheck.Foreground = cfgAutoAdmitCheck.Foreground = cfgShortcutMenuCheck.Foreground = fg;
        cfgVolumeLabel.Foreground = p.SignalPhosphor.ToBrush();
        cfgWarningText.Foreground = p.SignalAlert.ToBrush();
        cfgKeysDialogBtn.ApplyPalette(p);
        cfgReloadBtn.ApplyPalette(p);
        cfgSaveBtn.ApplyPalette(p);
        StyleInputBox(telemetryPreviewBox, p);
    }

    private static void StyleInputBox(TextBox box, RhinePalette p)
    {
        box.Background = p.SurfaceSubtle.ToBrush();
        box.Foreground = p.InkPrimary.ToBrush();
        box.BorderBrush = p.StructureBorderStrong.ToBrush();
        box.CaretBrush = p.SignalAmberBright.ToBrush();
    }
}
