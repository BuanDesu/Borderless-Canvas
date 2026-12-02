using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.Controls;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Views;

/// <summary>Main Rhine Lab WPF Control Terminal shell unifying console home, spatial diagnostics, recovery, and settings.</summary>
public sealed partial class TerminalShellView : Grid, IDisposable
{
    private readonly TerminalActions actions;
    private readonly bool synthetic;
    private readonly Grid root = new() { ClipToBounds = true };
    private readonly RhinePanel shellFrame = new() { BorderStrokeThickness = 1, ShowCornerTicks = true, Elevation = 2 };
    private readonly Border prismBackdrop = new() { IsHitTestVisible = false };
    private readonly Grid bodyGrid = new();
    private readonly ColumnDefinition railColumn = new() { Width = new(196) };
    private readonly RowDefinition compactRailRow = new() { Height = GridLength.Auto };
    private readonly Grid sidebarHost = new();
    private readonly RhineNavRail navRail = new();
    private readonly RhinePanel sidebarAnchor = new() { Margin = new Thickness(10, 0, 10, 12), Elevation = 1, ChamferTopLeft = 4, ChamferTopRight = 10, ChamferBottomRight = 4, ChamferBottomLeft = 10 };
    private readonly TextBlock sidebarAnchorTitle = new() { Text = "TELEMETRY // 状态摘要", FontFamily = RhineTheme.MonoMediaFont, FontSize = 9.5, FontWeight = FontWeights.Bold };
    private readonly TextBlock sidebarAnchorState = new() { FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock sidebarAnchorHint = new() { Text = "Tab 总览\nCtrl+Alt+滚轮 平移", FontFamily = RhineTheme.MonoMediaFont, FontSize = 10, LineHeight = 15, Margin = new Thickness(0, 0, 0, 8) };
    private readonly RhineButton sidebarOverviewBtn = new() { Tone = RhineButtonTone.Phosphor, Content = "打开空间总览", Padding = new Thickness(10, 6, 10, 6), FontSize = 11.5 };

    private readonly Grid headerBar = new() { Margin = new Thickness(14, 10, 14, 8) };
    private readonly Image brandMarkImage = new() { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock headerCode = new() { Text = "RHINE LAB //", FontFamily = RhineTheme.DisplayMediaFont, FontSize = 11.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock headerTitle = new() { Text = "斐波那契构图", FontFamily = RhineTheme.PrimaryMediaFont, FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 10, 0) };
    private readonly RhineStatusLamp headerLamp = new() { Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock headerTelemetry = new() { FontFamily = RhineTheme.MonoMediaFont, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly RollingCounter activeCounter = new() { Prefix = "WIN ", Format = "00", FontSize = 11.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0) };
    private readonly RhineButton themeSystemBtn = new() { Content = "SYS", Padding = new Thickness(7, 3, 7, 3), FontSize = 10.5, Margin = new Thickness(0, 0, 3, 0), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton themeLightBtn = new() { Content = "LIGHT", Padding = new Thickness(7, 3, 7, 3), FontSize = 10.5, Margin = new Thickness(0, 0, 3, 0), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton themeDarkBtn = new() { Content = "DARK", Padding = new Thickness(7, 3, 7, 3), FontSize = 10.5, Margin = new Thickness(0, 0, 6, 0), ClickCue = RhineAudioCue.Lock };
    private readonly RhineButton collapseBtn = new() { Content = "收起", Padding = new Thickness(9, 4, 9, 4), FontSize = 11, ClickCue = RhineAudioCue.Back };

    private readonly Grid stageHost = new() { Margin = new Thickness(12, 8, 14, 12), ClipToBounds = true };
    private readonly RhineTransitionOverlay stageTransition = new();
    private readonly Grid homePage = new();
    private readonly Grid diagnosticsPage = new();
    private readonly Grid recoveryPage = new();
    private readonly Grid settingsPage = new();

    private RhinePalette palette = RhineTheme.Current;
    private TerminalState state = new();
    private TerminalSection currentSection = TerminalSection.Home;
    private DiagnosticsSubView currentSubView = DiagnosticsSubView.Windows;
    private bool nativeBackdrop;
    private bool compactMode;
    private bool released;
    private int pixelWidth = 1080, pixelHeight = 720;
    private double scale = 1;
    private double configuredScale = 1;

    private EventHandler? revealHandler;
    private long revealStarted;

    public TerminalShellView(TerminalActions actions, bool synthetic = false, RhinePalette? initialPalette = null)
    {
        this.actions = actions;
        this.synthetic = synthetic;
        palette = initialPalette ?? RhineTheme.Current;

        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Focusable = true;
        ShellSetup();

        if (initialPalette is null)
            RhineTheme.Changed += OnThemeChanged;

        ApplyTheme();
    }

    public TerminalSection CurrentSection => currentSection;
    public DiagnosticsSubView CurrentDiagnosticsSubView => currentSubView;

    private void ShellSetup()
    {
        shellFrame.ChamferTopLeft = 4;
        shellFrame.ChamferTopRight = 14;
        shellFrame.ChamferBottomRight = 4;
        shellFrame.ChamferBottomLeft = 14;

        shellFrame.RowDefinitions.Add(new() { Height = GridLength.Auto }); // Header
        shellFrame.RowDefinitions.Add(new() { Height = new(1) });          // Hairline
        shellFrame.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) }); // Body

        BuildHeader();
        shellFrame.Children.Add(headerBar);

        var divider = new Border { Height = 1, Opacity = 0.85, Tag = "HeaderDivider" };
        SetRow(divider, 1);
        shellFrame.Children.Add(divider);

        bodyGrid.ColumnDefinitions.Add(railColumn);
        bodyGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        bodyGrid.RowDefinitions.Add(compactRailRow);
        bodyGrid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

        navRail.SetItems([
            new("home", "01 //", "控制台"),
            new("diag", "02 //", "空间诊断"),
            new("recovery", "03 //", "恢复协议"),
            new("settings", "04 //", "系统配置")
        ]);
        navRail.BorderThickness = new Thickness(0);
        navRail.SelectedIndexChanged += idx => SwitchSection((TerminalSection)idx);

        sidebarHost.RowDefinitions.Add(new() { Height = GridLength.Auto });
        sidebarHost.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        sidebarHost.RowDefinitions.Add(new() { Height = GridLength.Auto });
        sidebarHost.Children.Add(navRail);

        var anchorInner = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(11, 10, 11, 10) };
        sidebarOverviewBtn.Click += (_, _) => actions.OpenOverview?.Invoke();
        anchorInner.Children.Add(sidebarAnchorTitle);
        anchorInner.Children.Add(sidebarAnchorState);
        anchorInner.Children.Add(sidebarAnchorHint);
        anchorInner.Children.Add(sidebarOverviewBtn);
        sidebarAnchor.Children.Add(anchorInner);
        SetRow(sidebarAnchor, 2);
        sidebarHost.Children.Add(sidebarAnchor);

        var railDivider = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Right, Tag = "RailDivider" };
        SetRowSpan(railDivider, 3);
        sidebarHost.Children.Add(railDivider);

        SetRow(sidebarHost, 0);
        SetRowSpan(sidebarHost, 2);
        SetColumn(sidebarHost, 0);
        bodyGrid.Children.Add(sidebarHost);

        BuildHomePage();
        BuildDiagnosticsPage();
        BuildRecoveryPage();
        BuildSettingsPage();

        stageHost.Children.Add(homePage);
        stageHost.Children.Add(diagnosticsPage);
        stageHost.Children.Add(recoveryPage);
        stageHost.Children.Add(settingsPage);
        SetZIndex(stageTransition, 50);
        stageHost.Children.Add(stageTransition);
        SetRow(stageHost, 1);
        SetColumn(stageHost, 1);
        SetRowSpan(stageHost, 1);
        bodyGrid.Children.Add(stageHost);

        SetRow(bodyGrid, 2);
        shellFrame.Children.Add(bodyGrid);

        root.Children.Add(prismBackdrop);
        root.Children.Add(shellFrame);
        Children.Add(root);

        root.SizeChanged += (_, _) => UpdateResponsiveLayout();
        UpdateSectionVisibility();
    }

    private void BuildHeader()
    {
        headerBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        headerBar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        headerBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(brandMarkImage);
        left.Children.Add(headerCode);
        left.Children.Add(headerTitle);
        headerBar.Children.Add(left);

        var mid = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
        mid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        mid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        mid.Children.Add(headerLamp);
        SetColumn(headerTelemetry, 1);
        mid.Children.Add(headerTelemetry);
        SetColumn(activeCounter, 2);
        mid.Children.Add(activeCounter);
        SetColumn(mid, 1);
        headerBar.Children.Add(mid);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        themeSystemBtn.Click += (_, _) => ApplyThemePreference(RhineThemePreference.System);
        themeLightBtn.Click += (_, _) => ApplyThemePreference(RhineThemePreference.Light);
        themeDarkBtn.Click += (_, _) => ApplyThemePreference(RhineThemePreference.Dark);
        AutomationProperties.SetName(themeSystemBtn, "跟随系统主题");
        AutomationProperties.SetName(themeLightBtn, "日间实验主题");
        AutomationProperties.SetName(themeDarkBtn, "暗黑终端主题");

        collapseBtn.Click += (_, _) => actions.CollapseToTray?.Invoke();
        AutomationProperties.SetName(collapseBtn, "收起面板");

        right.Children.Add(themeSystemBtn);
        right.Children.Add(themeLightBtn);
        right.Children.Add(themeDarkBtn);
        right.Children.Add(collapseBtn);
        SetColumn(right, 2);
        headerBar.Children.Add(right);
    }

    private void ApplyThemePreference(RhineThemePreference pref)
    {
        RhineTheme.Preference = pref;
        actions.SetThemePreference?.Invoke(pref);
    }

    public void SwitchSection(TerminalSection section, DiagnosticsSubView? subView = null)
    {
        var changed = currentSection != section || (subView is { } subCheck && currentSubView != subCheck);
        currentSection = section;
        if (subView is { } sub) currentSubView = sub;
        navRail.SelectedIndex = (int)section;
        UpdateSectionVisibility();
        if (changed && !synthetic && IsLoaded)
            stageTransition.Play(state.TransitionStyle, palette, state.AnimateOverview, 320);
        actions.NavigationChanged?.Invoke(currentSection, currentSubView);
    }

    private void UpdateSectionVisibility()
    {
        homePage.Visibility = currentSection == TerminalSection.Home ? Visibility.Visible : Visibility.Collapsed;
        diagnosticsPage.Visibility = currentSection == TerminalSection.Diagnostics ? Visibility.Visible : Visibility.Collapsed;
        recoveryPage.Visibility = currentSection == TerminalSection.Recovery ? Visibility.Visible : Visibility.Collapsed;
        settingsPage.Visibility = currentSection == TerminalSection.Settings ? Visibility.Visible : Visibility.Collapsed;
        UpdateDiagnosticsSubViewVisibility();
    }

    private void UpdateResponsiveLayout()
    {
        if (root.ActualWidth < 1) return;
        var nextCompact = root.ActualWidth < 620;
        if (nextCompact != compactMode)
        {
            compactMode = nextCompact;
            navRail.CompactHorizontal = compactMode;
            headerCode.Visibility = compactMode ? Visibility.Collapsed : Visibility.Visible;
            if (compactMode)
            {
                railColumn.Width = new(0);
                sidebarAnchor.Visibility = Visibility.Collapsed;
                foreach (var child in sidebarHost.Children)
                    if (child is Border b && Equals(b.Tag, "RailDivider")) b.Visibility = Visibility.Collapsed;
                SetRow(sidebarHost, 0);
                SetRowSpan(sidebarHost, 1);
                SetColumn(sidebarHost, 0);
                SetColumnSpan(sidebarHost, 2);
                SetRow(stageHost, 1);
                SetColumn(stageHost, 0);
                SetColumnSpan(stageHost, 2);
            }
            else
            {
                railColumn.Width = new(196);
                sidebarAnchor.Visibility = Visibility.Visible;
                foreach (var child in sidebarHost.Children)
                    if (child is Border b && Equals(b.Tag, "RailDivider")) b.Visibility = Visibility.Visible;
                SetRow(sidebarHost, 0);
                SetRowSpan(sidebarHost, 2);
                SetColumn(sidebarHost, 0);
                SetColumnSpan(sidebarHost, 1);
                SetRow(stageHost, 0);
                SetRowSpan(stageHost, 2);
                SetColumn(stageHost, 1);
                SetColumnSpan(stageHost, 1);
            }
        }
        UpdateHomeResponsiveLayout(compactMode);
    }

    public void UpdateState(TerminalState next)
    {
        state = next;
        ApplyHomeState(next);
        ApplyDiagnosticsState(next);
        ApplyRecoveryState(next);
        ApplySettingsState(next);
        ApplyHeaderState(next);
    }

    private void ApplyHeaderState(TerminalState next)
    {
        headerTelemetry.Text = next.CameraStatusText;
        activeCounter.SetValue(next.ManagedWorkspace?.Windows.Count ?? 0, allowAnimation: !synthetic && IsLoaded);
        var lampState = next.IsRecoveryAttention ? 3 : next.IsRunning ? 1 : 0;
        headerLamp.SetState(lampState, palette);
        collapseBtn.Visibility = next.ShowCollapseButton ? Visibility.Visible : Visibility.Collapsed;
        navRail.UpdateAttention((int)TerminalSection.Recovery, next.IsRecoveryAttention, next.IsRecoveryAttention ? "ALERT" : null);

        themeSystemBtn.Selected = next.ThemePreference == RhineThemePreference.System;
        themeLightBtn.Selected = next.ThemePreference == RhineThemePreference.Light;
        themeDarkBtn.Selected = next.ThemePreference == RhineThemePreference.Dark;

        sidebarAnchorState.Text = next.IsRecoveryAttention
            ? "等待恢复旧会话"
            : next.IsRunning
                ? $"画布运行中 · {(next.ManagedWorkspace?.Windows.Count ?? 0)} 窗"
                : "准备就绪 · 待开始";
        sidebarOverviewBtn.IsEnabled = next.CanOverview;
        sidebarAnchor.LeftStripeColor = (next.IsRecoveryAttention ? palette.SignalAlert : next.IsRunning ? palette.SignalPhosphor : palette.SignalAmber).ToMedia();
    }

    internal void ConfigureBackdrop(bool native, bool highContrast)
    {
        nativeBackdrop = native;
        if (highContrast) palette = RhinePalette.CreateHighContrast();
        ApplyTheme();
    }

    public void SetViewport(int width, int height, double pixelsPerDip)
    {
        if (width <= 0 || height <= 0 || !double.IsFinite(pixelsPerDip) || pixelsPerDip <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        pixelWidth = width;
        pixelHeight = height;
        configuredScale = pixelsPerDip;
        scale = PresentationSource.FromVisual(root) is null ? configuredScale : VisualTreeHelper.GetDpi(root).DpiScaleX;
        var size = new Size(pixelWidth / scale, pixelHeight / scale);
        Measure(size);
        Arrange(new Rect(new Point(), size));
        UpdateLayout();
        UpdateResponsiveLayout();
    }

    public void PlayRevealAnimation(bool allowAnimation)
    {
        StopReveal();
        if (synthetic || !allowAnimation || !SystemParameters.ClientAreaAnimation || RenderCapability.Tier == 0)
        {
            root.OpacityMask = null;
            return;
        }
        revealStarted = Stopwatch.GetTimestamp();
        root.OpacityMask = RhineMotion.CreateDiagonalRevealMask(0.05);
        revealHandler = OnRevealTick;
        CompositionTarget.Rendering += revealHandler;
        stageTransition.Play(state.TransitionStyle, palette, allowAnimation, 380);
        RhineAudioEngine.Play(RhineAudioCue.Confirm);
    }

    private void OnRevealTick(object? sender, EventArgs args)
    {
        var t = Math.Clamp(Stopwatch.GetElapsedTime(revealStarted).TotalMilliseconds / 210.0, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        root.OpacityMask = RhineMotion.CreateDiagonalRevealMask(eased);
        if (t >= 1) StopReveal();
    }

    private void StopReveal()
    {
        if (revealHandler is not null)
        {
            CompositionTarget.Rendering -= revealHandler;
            revealHandler = null;
        }
        root.OpacityMask = null;
        stageTransition.Stop();
    }

    private void OnThemeChanged()
    {
        if (released) return;
        if (Dispatcher.CheckAccess())
        {
            palette = RhineTheme.Current;
            ApplyTheme();
            return;
        }
        Dispatcher.BeginInvoke(() =>
        {
            if (released) return;
            palette = RhineTheme.Current;
            ApplyTheme();
        });
    }

    private void ApplyTheme()
    {
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;

        root.Background = nativeBackdrop && !highContrast ? p.CanvasBackdrop.ToBrush() : p.CanvasBackdropSolid.ToBrush();
        prismBackdrop.Visibility = Visibility.Collapsed;
        shellFrame.ApplyPalette(p);
        shellFrame.CustomFill = highContrast ? SystemColors.WindowColor
            : (nativeBackdrop ? p.CanvasBackdrop.ToMedia() : p.CanvasBackdropSolid.ToMedia());
        shellFrame.CustomBorder = p.StructureBorderStrong.ToMedia();
        shellFrame.LeftStripeColor = p.SignalPhosphor.ToMedia();

        brandMarkImage.Source = RhineGeometries.CreateBrandMark(p);
        headerCode.Foreground = p.SignalAmber.ToBrush();
        headerTitle.Foreground = p.InkPrimary.ToBrush();
        headerTelemetry.Foreground = p.InkMuted.ToBrush();
        activeCounter.Foreground = p.SignalPhosphor.ToBrush();

        foreach (var child in shellFrame.Children)
        {
            if (child is Border b && Equals(b.Tag, "HeaderDivider"))
                b.Background = p.StructureBorder.ToBrush();
        }
        foreach (var child in sidebarHost.Children)
        {
            if (child is Border b && Equals(b.Tag, "RailDivider"))
                b.Background = p.StructureBorder.ToBrush();
        }

        navRail.ApplyPalette(p);
        sidebarAnchor.ApplyPalette(p);
        sidebarAnchor.CustomFill = p.SurfaceElevated.ToMedia();
        sidebarAnchor.CustomBorder = p.StructureBorder.ToMedia();
        sidebarAnchorTitle.Foreground = p.SignalAmber.ToBrush();
        sidebarAnchorState.Foreground = p.InkPrimary.ToBrush();
        sidebarAnchorHint.Foreground = p.InkMuted.ToBrush();
        sidebarOverviewBtn.ApplyPalette(p);

        themeSystemBtn.ApplyPalette(p);
        themeLightBtn.ApplyPalette(p);
        themeDarkBtn.ApplyPalette(p);
        collapseBtn.ApplyPalette(p);

        ApplyHomeTheme(p, highContrast);
        ApplyDiagnosticsTheme(p, highContrast);
        ApplyRecoveryTheme(p, highContrast);
        ApplySettingsTheme(p, highContrast);
    }

    public byte[] RenderSyntheticPng()
    {
        if (!synthetic) throw new InvalidOperationException("Only explicitly synthetic views can be exported.");
        UpdateLayout();
        var targetScale = PresentationSource.FromVisual(root) is null ? configuredScale : VisualTreeHelper.GetDpi(root).DpiScaleX;
        var w = Math.Max(1, pixelWidth);
        var h = Math.Max(1, pixelHeight);
        var dpi = 96 * targetScale;
        var bitmap = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public void Dispose()
    {
        if (released) return;
        released = true;
        RhineTheme.Changed -= OnThemeChanged;
        StopReveal();
    }
}
