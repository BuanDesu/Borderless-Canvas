using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.Controls;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Views;

public sealed partial class TerminalShellView
{
    private readonly RhineButton startBtn = new()
    {
        Tone = RhineButtonTone.PrimaryAmber,
        Content = "开始画布",
        MinWidth = 112,
        Padding = new Thickness(16, 8, 16, 8),
        FontWeight = FontWeights.Bold
    };
    private readonly RhineButton overviewBtn = new()
    {
        Tone = RhineButtonTone.Phosphor,
        Content = "空间总览",
        MinWidth = 96,
        Padding = new Thickness(14, 8, 14, 8)
    };
    private readonly RhineButton freeModeBtn = new()
    {
        Content = "自由画布",
        Padding = new Thickness(11, 8, 11, 8),
        FontSize = 11.5,
        ClickCue = RhineAudioCue.Lock
    };
    private readonly RhineButton pagingModeBtn = new()
    {
        Content = "翻页模式",
        Padding = new Thickness(11, 8, 11, 8),
        FontSize = 11.5,
        ClickCue = RhineAudioCue.Lock
    };
    private readonly RhineButton workspaceMenuBtn = new()
    {
        Content = "构图与布局 ▾",
        Padding = new Thickness(12, 8, 12, 8),
        ClickCue = RhineAudioCue.NavStep
    };
    private readonly RhineButton toolsMenuBtn = new()
    {
        Content = "工具与设置 ▾",
        Padding = new Thickness(12, 8, 12, 8),
        ClickCue = RhineAudioCue.NavStep
    };

    private readonly ContextMenu workspaceMenu = new();
    private readonly MenuItem miTogglePaging = new() { Header = "切换为无限翻页模式" };
    private readonly MenuItem miArrange = new() { Header = "整理与撤销画布..." };
    private readonly MenuItem miAutoTile = new() { Header = "自动平铺策略与编辑..." };
    private readonly MenuItem miTouchNav = new() { Header = "触控板滚动模式" };
    private readonly MenuItem miFitRadar = new() { Header = "适应总览雷达视图" };

    private readonly ContextMenu toolsMenu = new();
    private readonly MenuItem miKeySettings = new() { Header = "导航与键位设置..." };
    private readonly MenuItem miInputReport = new() { Header = "输入诊断报告" };
    private readonly MenuItem miOpenSensory = new() { Header = "转场、壁纸开槽与音效配置 →" };

    private readonly Grid homeSplit = new();
    private readonly ColumnDefinition homeRightCol = new() { Width = new(228) };
    private readonly RowDefinition homeBottomRow = new() { Height = new(0) };
    private readonly RhinePanel radarCard = new() { ShowCornerTicks = false, Margin = new Thickness(0, 0, 10, 10) };
    private readonly RhineRadarPreview managedRadar = new();
    private readonly TextBlock radarMetaText = new() { FontFamily = RhineTheme.MonoMediaFont, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };

    private readonly RhinePanel candidatesCard = new() { Margin = new Thickness(0, 0, 0, 10) };
    private readonly ScrollViewer candidatesScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel candidatesPanel = new() { Orientation = Orientation.Vertical };
    private readonly TextBlock candidatesHeader = new() { Text = "ROSTER // 窗口纳入清单", FontFamily = RhineTheme.DisplayMediaFont, FontSize = 11.5, FontWeight = FontWeights.Bold };

    private readonly RhinePanel telemetryCard = new() { Margin = new Thickness(0) };
    private readonly TextBlock hotkeyBadge = new() { FontFamily = RhineTheme.MonoMediaFont, FontSize = 11, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 0, 0, 2) };
    private readonly TextBlock navStateLabel = new() { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock noticeBanner = new() { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };

    private bool homeStacked;
    private IReadOnlyList<TerminalCandidateEntry> renderedCandidates = [];

    private void BuildHomePage()
    {
        homePage.RowDefinitions.Add(new() { Height = GridLength.Auto });          // Unified Action + Mode Bar
        homePage.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) }); // Spatial Radar Hero + Candidates
        homePage.RowDefinitions.Add(new() { Height = GridLength.Auto });          // Concise Telemetry Strip

        miTogglePaging.Click += (_, _) => actions.SetPagingMode?.Invoke(!state.IsPagingMode);
        miArrange.Click += (_, _) => actions.OpenArrangement?.Invoke();
        miAutoTile.Click += (_, _) => actions.OpenLayoutEditor?.Invoke();
        miTouchNav.Click += (_, _) => actions.ToggleTouchNavigation?.Invoke();
        miFitRadar.Click += (_, _) => { managedRadar.FitToContent(); actions.FitManagedMap?.Invoke(); };
        workspaceMenu.Items.Add(miTogglePaging);
        workspaceMenu.Items.Add(new Separator());
        workspaceMenu.Items.Add(miArrange);
        workspaceMenu.Items.Add(miAutoTile);
        workspaceMenu.Items.Add(miTouchNav);
        workspaceMenu.Items.Add(new Separator());
        workspaceMenu.Items.Add(miFitRadar);
        workspaceMenuBtn.ContextMenu = workspaceMenu;
        workspaceMenuBtn.Click += (_, _) => OpenDropdown(workspaceMenuBtn, workspaceMenu);

        miKeySettings.Click += (_, _) => actions.OpenNavigationSettings?.Invoke();
        miInputReport.Click += (_, _) => actions.ShowInputReport?.Invoke();
        miOpenSensory.Click += (_, _) => SwitchSection(TerminalSection.Settings);
        toolsMenu.Items.Add(miKeySettings);
        toolsMenu.Items.Add(miInputReport);
        toolsMenu.Items.Add(new Separator());
        toolsMenu.Items.Add(miOpenSensory);
        toolsMenuBtn.ContextMenu = toolsMenu;
        toolsMenuBtn.Click += (_, _) => OpenDropdown(toolsMenuBtn, toolsMenu);

        startBtn.Click += (_, _) => actions.ToggleStartPause?.Invoke();
        overviewBtn.Click += (_, _) => actions.OpenOverview?.Invoke();
        freeModeBtn.Click += (_, _) => actions.SetPagingMode?.Invoke(false);
        pagingModeBtn.Click += (_, _) => actions.SetPagingMode?.Invoke(true);
        AutomationProperties.SetName(freeModeBtn, "切换自由画布模式");
        AutomationProperties.SetName(pagingModeBtn, "切换无限翻页模式");

        var actionBar = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
        startBtn.Margin = new Thickness(0, 0, 8, 4);
        overviewBtn.Margin = new Thickness(0, 0, 12, 4);
        freeModeBtn.Margin = new Thickness(0, 0, 2, 4);
        pagingModeBtn.Margin = new Thickness(0, 0, 12, 4);
        workspaceMenuBtn.Margin = new Thickness(0, 0, 6, 4);
        toolsMenuBtn.Margin = new Thickness(0, 0, 0, 4);

        actionBar.Children.Add(startBtn);
        actionBar.Children.Add(overviewBtn);
        actionBar.Children.Add(freeModeBtn);
        actionBar.Children.Add(pagingModeBtn);
        actionBar.Children.Add(workspaceMenuBtn);
        actionBar.Children.Add(toolsMenuBtn);

        homePage.Children.Add(actionBar);

        // Dominant Spatial Radar Center + Candidate Roster
        homeSplit.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        homeSplit.ColumnDefinitions.Add(homeRightCol);
        homeSplit.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        homeSplit.RowDefinitions.Add(homeBottomRow);

        BuildRadarCard();
        BuildCandidatesCard();
        homeSplit.Children.Add(radarCard);
        SetColumn(candidatesCard, 1);
        homeSplit.Children.Add(candidatesCard);
        SetRow(homeSplit, 1);
        homePage.Children.Add(homeSplit);

        BuildTelemetryCard();
        SetRow(telemetryCard, 2);
        homePage.Children.Add(telemetryCard);
    }

    private static void OpenDropdown(FrameworkElement target, ContextMenu menu)
    {
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void BuildRadarCard()
    {
        radarCard.SetChamfer(4);
        radarCard.ChamferTopRight = 10;
        radarCard.ChamferBottomLeft = 10;
        radarCard.Elevation = 1;

        var inner = new Grid { Margin = new Thickness(12, 10, 12, 12) };
        inner.RowDefinitions.Add(new() { Height = GridLength.Auto });
        inner.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

        radarMetaText.Margin = new Thickness(0, 0, 0, 8);
        inner.Children.Add(radarMetaText);

        managedRadar.WindowClicked += id => actions.SelectCandidate?.Invoke(id);
        SetRow(managedRadar, 1);
        inner.Children.Add(managedRadar);
        radarCard.Children.Add(inner);
    }

    private void BuildCandidatesCard()
    {
        candidatesCard.SetChamfer(4);
        candidatesCard.ChamferTopRight = 10;
        candidatesCard.Elevation = 1;

        var inner = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        inner.RowDefinitions.Add(new() { Height = GridLength.Auto });
        inner.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

        candidatesHeader.Margin = new Thickness(0, 0, 0, 8);
        inner.Children.Add(candidatesHeader);

        candidatesScroll.Content = candidatesPanel;
        SetRow(candidatesScroll, 1);
        inner.Children.Add(candidatesScroll);
        candidatesCard.Children.Add(inner);
    }

    private void BuildTelemetryCard()
    {
        telemetryCard.SetChamfer(4);
        telemetryCard.ChamferBottomLeft = 8;
        telemetryCard.Elevation = 1;

        var inner = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12, 8, 12, 8) };
        inner.Children.Add(hotkeyBadge);
        inner.Children.Add(navStateLabel);
        noticeBanner.Margin = new Thickness(0, 3, 0, 0);
        inner.Children.Add(noticeBanner);
        telemetryCard.Children.Add(inner);
    }

    private void UpdateHomeResponsiveLayout(bool stackVertically)
    {
        if (homeStacked == stackVertically) return;
        homeStacked = stackVertically;
        if (homeStacked)
        {
            homeRightCol.Width = new(0);
            homeBottomRow.Height = new(156);
            radarCard.Margin = new Thickness(0, 0, 0, 8);
            SetRow(candidatesCard, 1);
            SetColumn(candidatesCard, 0);
            SetColumnSpan(candidatesCard, 2);
        }
        else
        {
            homeRightCol.Width = new(228);
            homeBottomRow.Height = new(0);
            radarCard.Margin = new Thickness(0, 0, 10, 10);
            SetRow(candidatesCard, 0);
            SetColumn(candidatesCard, 1);
            SetColumnSpan(candidatesCard, 1);
        }
    }

    private void ApplyHomeState(TerminalState next)
    {
        startBtn.Content = next.PrimaryButtonText;
        AutomationProperties.SetName(startBtn, next.PrimaryButtonAccessibleName);
        startBtn.Tone = next.IsRecoveryAttention ? RhineButtonTone.Alert : RhineButtonTone.PrimaryAmber;
        startBtn.IsEnabled = next.IsRunning ? next.CanPause : next.CanStart;
        overviewBtn.IsEnabled = next.CanOverview;

        freeModeBtn.Selected = !next.IsPagingMode;
        pagingModeBtn.Selected = next.IsPagingMode;
        freeModeBtn.IsEnabled = pagingModeBtn.IsEnabled = next.CanUsePanelCommands;

        miTogglePaging.Header = next.IsPagingMode ? "切换为自由画布模式" : "切换为无限翻页模式";
        miTogglePaging.IsEnabled = next.CanUsePanelCommands;
        miArrange.IsEnabled = next.CanUsePanelCommands;
        miAutoTile.IsEnabled = next.CanUsePanelCommands && next.IsRunning;
        miTouchNav.IsEnabled = next.CanUsePanelCommands && next.IsRunning;

        var modeTag = next.IsPagingMode ? "PAGING" : "CANVAS";
        radarMetaText.Text = next.IsRunning
            ? $"SPATIAL RADAR [{modeTag}] // {(next.ManagedWorkspace?.Windows.Count ?? 0):00} ACTIVE"
            : $"SPATIAL RADAR [{modeTag}] // STANDBY";
        managedRadar.ActiveWindowId = next.ManagedActiveWindowId;
        managedRadar.BindWorkspace(next.ManagedWorkspace, next.ManagedViewports);

        hotkeyBadge.Text = $"HOTKEY // {next.OverviewShortcutText}";
        navStateLabel.Text = next.NavigationStatusText;
        noticeBanner.Text = next.NoticeText;
        noticeBanner.Visibility = string.IsNullOrWhiteSpace(next.NoticeText) ? Visibility.Collapsed : Visibility.Visible;
        telemetryCard.LeftStripeColor = (next.IsRecoveryAttention ? palette.SignalAlert : next.IsRunning ? palette.SignalPhosphor : palette.StructureBorderStrong).ToMedia();

        SyncCandidateList(next.Candidates);
        ApplyHomeTheme(palette, palette.IsHighContrast || SystemParameters.HighContrast);
    }

    private void SyncCandidateList(IReadOnlyList<TerminalCandidateEntry> items)
    {
        if (CandidatesEqual(renderedCandidates, items)) return;
        renderedCandidates = items;
        candidatesPanel.Children.Clear();
        foreach (var item in items)
        {
            var entry = item;
            var cb = new CheckBox
            {
                Content = entry.Title,
                IsChecked = entry.Checked,
                FontFamily = RhineTheme.PrimaryMediaFont,
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 5),
                ToolTip = entry.Title
            };
            cb.Checked += (_, _) => actions.ToggleCandidate?.Invoke(entry.Id, true);
            cb.Unchecked += (_, _) => actions.ToggleCandidate?.Invoke(entry.Id, false);
            candidatesPanel.Children.Add(cb);
        }
    }

    private static bool CandidatesEqual(IReadOnlyList<TerminalCandidateEntry> a, IReadOnlyList<TerminalCandidateEntry> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    private void ApplyHomeTheme(RhinePalette p, bool highContrast)
    {
        startBtn.ApplyPalette(p);
        overviewBtn.ApplyPalette(p);
        freeModeBtn.ApplyPalette(p);
        pagingModeBtn.ApplyPalette(p);
        workspaceMenuBtn.ApplyPalette(p);
        toolsMenuBtn.ApplyPalette(p);

        StyleContextMenu(workspaceMenu, p, highContrast);
        StyleContextMenu(toolsMenu, p, highContrast);

        radarCard.ApplyPalette(p);
        radarCard.CustomFill = p.SurfaceElevated.ToMedia();
        radarCard.CustomBorder = p.StructureBorderStrong.ToMedia();
        radarMetaText.Foreground = p.InkSecondary.ToBrush();
        managedRadar.ApplyPalette(p);

        candidatesCard.ApplyPalette(p);
        candidatesCard.CustomFill = p.SurfaceElevated.ToMedia();
        candidatesCard.CustomBorder = p.StructureBorderStrong.ToMedia();
        candidatesHeader.Foreground = p.SignalAmber.ToBrush();
        var itemFg = p.InkPrimary.ToBrush();
        foreach (var child in candidatesPanel.Children)
            if (child is CheckBox cb) cb.Foreground = itemFg;

        telemetryCard.ApplyPalette(p);
        telemetryCard.CustomFill = p.SurfaceSubtle.ToMedia();
        telemetryCard.CustomBorder = p.StructureBorder.ToMedia();
        hotkeyBadge.Foreground = p.SignalPhosphor.ToBrush();
        navStateLabel.Foreground = p.InkSecondary.ToBrush();
        noticeBanner.Foreground = p.SignalAmber.ToBrush();
    }

    private static void StyleContextMenu(ContextMenu menu, RhinePalette p, bool highContrast)
    {
        if (highContrast) return;
        menu.Background = p.SurfaceElevated.ToBrush();
        menu.BorderBrush = p.StructureBorderStrong.ToBrush();
        menu.Foreground = p.InkPrimary.ToBrush();
        foreach (var item in menu.Items)
        {
            if (item is MenuItem mi)
                mi.Foreground = p.InkPrimary.ToBrush();
        }
    }
}
