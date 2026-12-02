using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Core.Appearance;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Controls;
using BorderlessFlatWindow.Presentation.DesignSystem;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using Keys = System.Windows.Forms.Keys;
using Point = System.Windows.Point;
using SystemColors = System.Windows.SystemColors;

namespace BorderlessFlatWindow.Presentation;

public sealed record SceneWorkspace(Guid? Id, string Name, PointD Position, int? Members = null);
public sealed record ScenePreview(Guid Id, Guid Window, PixelRect? Bounds, PreviewState? Fallback = null, RectD? Fraction = null, Guid? Workspace = null);

/// <summary>Retained Rhine Lab WPF spatial overview visual tree with archive-cassette cards and blueprint grid.</summary>
public sealed partial class SpatialOverviewView : Grid, IDisposable
{
    private readonly SpatialOverviewSession model;
    private readonly PointD camera;
    private readonly SizeD viewport;
    private readonly RectD[] monitorOffsets;
    private readonly IReadOnlyList<PointD> canvasOffsets;
    private readonly Grid root = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Image sharp = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Image blurred = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Opacity = 0 };
    private readonly Grid content = new() { Opacity = 0 };
    private readonly Canvas map = new() { Background = Brushes.Transparent, ClipToBounds = true };
    private readonly StackPanel cards = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBox search = new()
    {
        BorderThickness = new(0),
        Background = Brushes.Transparent,
        FontFamily = RhineTheme.PrimaryMediaFont,
        FontSize = 13,
        VerticalContentAlignment = VerticalAlignment.Center,
        Padding = new(4, 3, 6, 3)
    };
    private readonly TextBlock searchHint = new()
    {
        Text = "搜索窗口标题...",
        FontFamily = RhineTheme.PrimaryMediaFont,
        FontSize = 12.5,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new(6, 0, 0, 0),
        IsHitTestVisible = false
    };
    private readonly TextBlock queryPrefix = new()
    {
        Text = "QUERY //",
        FontFamily = RhineTheme.MonoMediaFont,
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new(8, 0, 2, 0),
        IsHitTestVisible = false
    };
    private readonly TextBlock summary = new()
    {
        FontFamily = RhineTheme.PrimaryMediaFont,
        FontSize = 13,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly TextBlock headerTitle = new()
    {
        Text = "空间总览",
        FontFamily = RhineTheme.PrimaryMediaFont,
        FontSize = 14,
        FontWeight = FontWeights.Bold,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock headerTag = new()
    {
        Text = "SPATIAL //",
        FontFamily = RhineTheme.MonoMediaFont,
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new(0, 1, 6, 0)
    };
    private readonly RollingCounter matchCounter = new()
    {
        Format = "00",
        Prefix = "MATCH ",
        FontSize = 10.5,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new(8, 0, 0, 0)
    };
    private readonly TextBlock notice = new()
    {
        Visibility = Visibility.Collapsed,
        FontFamily = RhineTheme.PrimaryMediaFont,
        FontSize = 11.5,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new(2, 4, 2, 0)
    };
    private readonly Dictionary<Guid, CardVisual> mapCards = new();
    private readonly Dictionary<Guid, RectD> mapAreas = new();
    private readonly Dictionary<(Guid Workspace, Guid Window, int Monitor), Guid> sliceIds = new();
    private readonly List<WorkspaceVisual> workspaceScreens = new();
    private readonly List<FrameworkElement> viewportLines = new();
    private readonly int primaryViewport;
    private readonly bool synthetic;
    private readonly bool independentViewports;
    private readonly TransitionEffectKind transitionStyle;
    private readonly bool wallpaperPortals;
    private readonly Grid atmosphere = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly WallpaperPortalLayer portalLayer = new();
    private readonly RhineTransitionOverlay transitionAdorner = new() { IsHitTestVisible = false };
    private readonly RowDefinition footerRow = new();
    private readonly List<RhineButton> footerButtons = new();
    private RhinePalette palette;
    private RhinePanel? footerShell;
    private RhinePanel? searchShell;
    private bool nativeBackdrop;
    private BitmapSource? wallpaper;
    private bool layingOut, released, showViewports, updatingSearch;
    private double scale = 1;
    private int pixelWidth = 1, pixelHeight = 1;
    private double configuredScale = 1;
    private OverviewPageCell[] pages = [];
    private RectD[] tiling = [];
    private System.Windows.Rect? focusCardRectDip;

    private sealed record CardVisual(
        SceneCard Card,
        RhinePanel Shell,
        Border HeaderStrip,
        TextBlock Title,
        TextBlock FocusTag);

    private sealed record WorkspaceVisual(
        SceneWorkspace Workspace,
        Border Screen,
        RhinePanel Casing,
        Border IndexBar,
        TextBlock Label);

    public event Action? GeometryChanged;
    public event Action? ConfirmRequested;
    public event Action<PointD>? WorkspaceRequested;
    public event Action<Guid>? WorkspaceOpenRequested;
    public event Action<Guid, System.Drawing.Point>? WorkspaceMenuRequested;
    public event Action? SaveRequested;
    public event Action? ManageRequested;
    public event Action? ViewportChanged;
    public event Action? OptionsRequested;
    public event Action? CancelRequested;
    public event Func<Keys, bool>? Command;

    // Read the animated dependency property: retargets and native opacity must
    // follow WPF's evaluated frame, not a separate wall clock racing ahead of it.
    public double Position => content.Opacity;
    public bool HasFocusImage => focusImage?.Visibility == Visibility.Visible;
    public bool IsAnimating => frameHandler is not null;
    public int SelectedViewport { get; private set; }

    public SpatialOverviewView(SpatialOverviewSession model, PointD camera, SizeD viewport, RectD[] monitorOffsets,
        System.Drawing.Color[]? colors = null, bool synthetic = false, bool simple = true, bool independentViewports = false,
        IReadOnlyList<PointD>? canvasOffsets = null, IReadOnlyList<MonetPalette>? palettes = null, int primaryViewport = 0,
        RhinePalette? rhinePalette = null,
        TransitionEffectKind transitionStyle = TransitionEffectKind.Scan, bool wallpaperPortals = true)
    {
        _ = colors;
        _ = simple;
        _ = palettes;
        this.model = model;
        this.camera = camera;
        this.viewport = viewport;
        this.monitorOffsets = monitorOffsets;
        this.canvasOffsets = canvasOffsets ?? [];
        this.synthetic = synthetic;
        this.independentViewports = independentViewports;
        this.primaryViewport = primaryViewport;
        this.transitionStyle = transitionStyle;
        this.wallpaperPortals = wallpaperPortals;
        palette = rhinePalette ?? RhineTheme.Current;

        Focusable = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        if (independentViewports) model.SetReferenceBounds(Enumerable.Range(0, monitorOffsets.Length).Select(ViewportAt));

        root.Children.Add(sharp);
        root.Children.Add(blurred);
        atmosphere.Children.Add(portalLayer);
        content.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        content.RowDefinitions.Add(footerRow);
        content.Children.Add(atmosphere);
        content.Children.Add(map);
        var footer = BuildFooter();
        Grid.SetRow(footer, 1);
        content.Children.Add(footer);
        root.Children.Add(content);
        Panel.SetZIndex(transitionAdorner, 50);
        root.Children.Add(transitionAdorner);
        Children.Add(root);

        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Cycle);
        root.PreviewKeyDown += SceneKeyDown;
        root.SizeChanged += (_, _) => LayoutScene();
        map.SizeChanged += (_, _) => LayoutScene();
        scroll.ScrollChanged += (_, _) => { if (!layingOut) GeometryChanged?.Invoke(); };
        search.TextChanged += (_, _) =>
        {
            searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            if (!updatingSearch) { model.Search(search.Text); RefreshWindows(); }
        };
        AutomationProperties.SetName(search, "搜索窗口");
        AutomationProperties.SetName(map, "空间地图");

        if (rhinePalette is null) RhineTheme.Changed += OnThemeChanged;
        ApplyTheme(nativeBackdrop);
    }

    private void OnThemeChanged()
    {
        if (released) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (released) return;
            palette = RhineTheme.Current;
            ApplyTheme(nativeBackdrop);
            DrawMap();
            RefreshWorkspaceTheme();
        });
    }

    internal void ConfigureBackdrop(bool native, bool highContrast)
    {
        nativeBackdrop = native;
        if (highContrast) palette = RhinePalette.CreateHighContrast();
        ApplyTheme(native);
    }

    private void ApplyTheme(bool native)
    {
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;

        root.Background = highContrast ? SystemColors.WindowBrush
            : (native ? p.CanvasBackdrop.ToBrush() : p.CanvasBackdropSolid.ToBrush());
        map.Background = highContrast ? Brushes.Transparent
            : RhineGeometries.DotGridBrush(p.GridHairline.ToMedia(), 18, 0.9);
        UpdateAtmosphere();

        summary.Foreground = search.Foreground = headerTitle.Foreground =
            highContrast ? SystemColors.WindowTextBrush : p.InkPrimary.ToBrush();
        searchHint.Foreground = notice.Foreground = headerTag.Foreground =
            highContrast ? SystemColors.WindowTextBrush : p.InkMuted.ToBrush();
        queryPrefix.Foreground = highContrast ? SystemColors.WindowTextBrush : p.SignalAmber.ToBrush();
        matchCounter.Foreground = highContrast ? SystemColors.WindowTextBrush : p.SignalPhosphor.ToBrush();

        if (footerShell is not null)
        {
            footerShell.Elevation = 2;
            footerShell.ApplyPalette(p);
            footerShell.CustomFill = highContrast ? SystemColors.WindowColor
                : p.SurfaceGlass.ToMedia(native ? (byte)236 : (byte)255);
            footerShell.CustomBorder = highContrast ? SystemColors.WindowTextColor : p.StructureBorderStrong.ToMedia();
            footerShell.LeftStripeColor = highContrast ? SystemColors.HighlightColor : p.SignalPhosphor.ToMedia();
        }
        if (searchShell is not null)
        {
            searchShell.RecessedWell = true;
            searchShell.ApplyPalette(p);
            searchShell.CustomFill = highContrast ? SystemColors.WindowColor : p.WellBacking.ToMedia();
            searchShell.CustomBorder = highContrast ? SystemColors.WindowTextColor : p.StructureBorder.ToMedia();
        }
        foreach (var button in footerButtons) button.ApplyPalette(p);
    }

    private FrameworkElement BuildFooter()
    {
        footerShell = new RhinePanel
        {
            MaxWidth = 900,
            Margin = new(14, 0, 14, 10),
            ChamferTopLeft = 4,
            ChamferTopRight = 10,
            ChamferBottomRight = 4,
            ChamferBottomLeft = 10,
            ShowCornerTicks = true
        };

        var layout = new Grid { Margin = new(14, 8, 12, 8) };
        layout.RowDefinitions.Add(new() { Height = new(36) });
        layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var toolbar = new Grid();
        toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new() { Width = new(280) });
        toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(headerTag);
        left.Children.Add(headerTitle);
        left.Children.Add(new Border { Width = 10 });
        left.Children.Add(ActionButton("+", "保存窗口布局", () => SaveRequested?.Invoke()));
        left.Children.Add(ActionButton("⋯", "管理工作区", () => ManageRequested?.Invoke()));
        toolbar.Children.Add(left);

        var center = new Grid { Margin = new(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        center.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        center.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        center.Children.Add(summary);
        Grid.SetColumn(matchCounter, 1);
        center.Children.Add(matchCounter);
        Grid.SetColumn(center, 1);
        toolbar.Children.Add(center);

        searchShell = new RhinePanel
        {
            ChamferTopLeft = 2,
            ChamferTopRight = 6,
            ChamferBottomRight = 2,
            ChamferBottomLeft = 6,
            Margin = new(0, 2, 8, 2)
        };
        searchShell.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        searchShell.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        searchShell.Children.Add(queryPrefix);
        var searchLayers = new Grid();
        searchLayers.Children.Add(search);
        searchLayers.Children.Add(searchHint);
        Grid.SetColumn(searchLayers, 1);
        searchShell.Children.Add(searchLayers);
        Grid.SetColumn(searchShell, 2);
        toolbar.Children.Add(searchShell);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(ActionButton("⋯", "总览选项", () => OptionsRequested?.Invoke()));
        right.Children.Add(ActionButton("×", "关闭总览", () => CancelRequested?.Invoke()));
        Grid.SetColumn(right, 3);
        toolbar.Children.Add(right);

        bool? compactMode = null;
        toolbar.SizeChanged += (_, _) =>
        {
            var compact = toolbar.ActualWidth < 740;
            if (compactMode == compact) return;
            compactMode = compact;
            center.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            toolbar.ColumnDefinitions[1].Width = compact ? new(0) : new(1, GridUnitType.Star);
            toolbar.ColumnDefinitions[2].Width = compact ? new(1, GridUnitType.Star) : new(280);
        };

        layout.Children.Add(toolbar);
        scroll.Content = cards;
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        Grid.SetRow(notice, 2);
        layout.Children.Add(notice);
        footerShell.Children.Add(layout);
        return footerShell;
    }

    private RhineButton ActionButton(string glyph, string name, Action action)
    {
        var button = new RhineButton
        {
            Content = glyph,
            Width = 34,
            Height = 30,
            Margin = new(2, 0, 2, 0),
            Padding = new(0),
            FontFamily = RhineTheme.DisplayMediaFont,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold
        };
        KeyboardNavigation.SetAcceptsReturn(button, true);
        AutomationProperties.SetName(button, name);
        button.ToolTip = name;
        button.Click += (_, _) => action();
        footerButtons.Add(button);
        return button;
    }

    public void SetViewport(int width, int height, double pixelsPerDip)
    {
        if (width <= 0 || height <= 0 || !double.IsFinite(pixelsPerDip) || pixelsPerDip <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        pixelWidth = width;
        pixelHeight = height;
        configuredScale = pixelsPerDip;
        EnsureLayout();
    }

    private double CurrentScale => PresentationSource.FromVisual(root) is null ? configuredScale : VisualTreeHelper.GetDpi(root).DpiScaleX;

    private void EnsureLayout()
    {
        scale = CurrentScale;
        var size = new System.Windows.Size(pixelWidth / scale, pixelHeight / scale);
        Measure(size);
        Arrange(new(new Point(), size));
        UpdateLayout();
        LayoutScene();
    }

    private void LayoutScene()
    {
        if (layingOut || released || root.ActualWidth < 1 || root.ActualHeight < 1) return;
        layingOut = true;
        try
        {
            scale = CurrentScale;
            var shelf = workspaceScreens.Count == 0 ? 0 : Math.Clamp(root.ActualHeight * 0.145, 92, 114);
            var desiredFooter = 58 + shelf + (notice.Visibility == Visibility.Visible ? 20 : 0);
            if (!footerRow.Height.IsAbsolute || Math.Abs(footerRow.Height.Value - desiredFooter) > 0.25)
                footerRow.Height = new(desiredFooter);
            if (map.ActualWidth > 128 && map.ActualHeight > 128)
            {
                model.Refit(new(map.ActualWidth * scale, map.ActualHeight * scale));
                DrawMap();
                UpdateAtmosphere();
            }
            foreach (var item in workspaceScreens)
            {
                var height = Math.Clamp(scroll.ViewportHeight - 38, 18, 66);
                if (double.IsNaN(item.Screen.Height) || Math.Abs(item.Screen.Height - height) > 0.25)
                    item.Screen.Height = height;
                if (item.Screen.Parent is FrameworkElement casing && casing.Parent is StackPanel column)
                {
                    var targetCol = (height + 54) * 1.18;
                    var targetWidth = Math.Max(32, targetCol - 18);
                    if (double.IsNaN(column.Width) || Math.Abs(column.Width - targetCol) > 0.25)
                        column.Width = targetCol;
                    if (double.IsNaN(item.Screen.Width) || Math.Abs(item.Screen.Width - targetWidth) > 0.25)
                        item.Screen.Width = targetWidth;
                }
            }
        }
        finally { layingOut = false; }
        GeometryChanged?.Invoke();
    }

    public void RefreshWindows()
    {
        DrawMap();
        var count = model.Matches.Count;
        matchCounter.SetValue(count, allowAnimation: false);
        summary.Text = count == 0
            ? "NO MATCH // 没有匹配的窗口"
            : model.Windows.FirstOrDefault(w => w.Id == model.SelectedId)?.Title ?? "";
        GeometryChanged?.Invoke();
    }

    private void DrawMap()
    {
        if (map.ActualWidth < 1) return;
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;
        var ids = model.Windows.Select(w => w.Id).ToHashSet();
        foreach (var id in mapCards.Keys.Where(id => !ids.Contains(id)).ToArray())
        {
            map.Children.Remove(mapCards[id].Card);
            mapCards.Remove(id);
        }
        mapAreas.Clear();
        focusCardRectDip = null;
        var cardIndex = 0;

        foreach (var window in model.Windows)
        {
            cardIndex++;
            if (!mapCards.TryGetValue(window.Id, out var visual))
            {
                var shell = new RhinePanel
                {
                    ChamferTopLeft = 2,
                    ChamferTopRight = 8,
                    ChamferBottomRight = 2,
                    ChamferBottomLeft = 2
                };
                shell.RowDefinitions.Add(new() { Height = GridLength.Auto });
                shell.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });

                var headerGrid = new Grid { Margin = new(8, 2, 6, 2) };
                headerGrid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                headerGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                var titleBlock = new TextBlock
                {
                    FontFamily = RhineTheme.PrimaryMediaFont,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var focusTag = new TextBlock
                {
                    Text = "FOCUS",
                    FontFamily = RhineTheme.MonoMediaFont,
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new(6, 0, 2, 0),
                    Visibility = Visibility.Collapsed
                };
                Grid.SetColumn(focusTag, 1);
                headerGrid.Children.Add(titleBlock);
                headerGrid.Children.Add(focusTag);

                var headerStrip = new Border
                {
                    BorderThickness = new(0, 0, 0, 1),
                    Child = headerGrid
                };
                shell.Children.Add(headerStrip);

                var card = new SceneCard(() => { if (model.Select(window.Id)) ConfirmRequested?.Invoke(); })
                {
                    Child = shell,
                    Cursor = Cursors.Hand
                };
                card.MouseLeftButtonDown += (_, e) => { if (model.Select(window.Id)) { ConfirmRequested?.Invoke(); e.Handled = true; } };
                visual = new CardVisual(card, shell, headerStrip, titleBlock, focusTag);
                mapCards.Add(window.Id, visual);
                map.Children.Add(card);
            }

            var r = model.Projection.ToMap(window.Bounds);
            var selected = model.SelectedId == window.Id;
            var matched = model.IsMatch(window.Id);
            var widthDip = Math.Max(1, r.Size.Width / scale);
            var heightDip = Math.Max(1, r.Size.Height / scale);

            visual.Card.Width = widthDip;
            visual.Card.Height = heightDip;
            Canvas.SetLeft(visual.Card, r.Position.X / scale);
            Canvas.SetTop(visual.Card, r.Position.Y / scale);
            visual.Card.Opacity = matched ? 1.0 : 0.72;
            Panel.SetZIndex(visual.Card, selected ? 3 : matched ? 2 : 1);

            visual.Shell.Elevation = selected ? 2 : 1;
            visual.Shell.ShowCornerTicks = selected;
            visual.Shell.ApplyPalette(p);
            visual.Shell.CustomFill = (matched ? p.SurfaceGlass : p.SurfaceSubtle).ToMedia();
            visual.Shell.CustomBorder = (selected ? p.SignalAmberBright : matched ? p.StructureBorderStrong : p.StructureBorder).ToMedia();
            visual.Shell.BorderStrokeThickness = selected ? 1.8 : 1.0;
            visual.Shell.LeftStripeColor = (selected ? p.SignalAmberBright : matched ? p.SignalPhosphor : p.InkMuted).ToMedia();
            visual.Shell.ShowHatch = !matched && !highContrast;

            var showHeader = widthDip > 44 && heightDip > 48;
            visual.HeaderStrip.Visibility = showHeader ? Visibility.Visible : Visibility.Collapsed;
            if (highContrast)
            {
                visual.HeaderStrip.Background = selected ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
                visual.HeaderStrip.BorderBrush = SystemColors.WindowTextBrush;
                visual.Title.Foreground = selected ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush;
                visual.FocusTag.Foreground = SystemColors.HighlightTextBrush;
            }
            else if (selected)
            {
                visual.HeaderStrip.Background = p.SignalAmberSurface.ToBrush();
                visual.HeaderStrip.BorderBrush = p.SignalAmberBright.ToBrush();
                visual.Title.Foreground = p.InkPrimary.ToBrush();
                visual.FocusTag.Text = "FOCUS";
                visual.FocusTag.Foreground = p.SignalAmber.ToBrush();
            }
            else if (matched)
            {
                visual.HeaderStrip.Background = p.HeaderBarFill.ToBrush();
                visual.HeaderStrip.BorderBrush = p.StructureBorder.ToBrush();
                visual.Title.Foreground = p.HeaderBarInk.ToBrush();
                visual.FocusTag.Foreground = p.SignalAmber.ToBrush();
            }
            else
            {
                visual.HeaderStrip.Background = p.SurfaceSubtle.ToBrush();
                visual.HeaderStrip.BorderBrush = p.StructureBorder.ToBrush();
                visual.Title.Foreground = p.InkMuted.ToBrush();
                visual.FocusTag.Foreground = p.InkMuted.ToBrush();
            }
            visual.Title.Text = window.Title;
            visual.FocusTag.Visibility = selected && widthDip > 120 ? Visibility.Visible : Visibility.Collapsed;
            if (selected)
                focusCardRectDip = new System.Windows.Rect(r.Position.X / scale, r.Position.Y / scale, widthDip, heightDip);

            visual.Card.ToolTip = window.Title;
            AutomationProperties.SetName(visual.Card, window.Title);

            var headerPx = showHeader ? 22 * scale : 0;
            var padPx = 4 * scale;
            var body = new RectD(
                new(r.Position.X + padPx, r.Position.Y + headerPx + 2 * scale),
                new(Math.Max(0.001, r.Size.Width - 2 * padPx), Math.Max(0.001, r.Size.Height - headerPx - padPx - 2 * scale)));
            mapAreas[window.Id] = body;
        }
        DrawViewports();
        UpdateAtmosphere();
    }

    public void SetAmbientPortals(bool active)
    {
        if (released || synthetic || !wallpaperPortals) { portalLayer.SetAmbientMotion(false); return; }
        portalLayer.SetAmbientMotion(active && !(palette.IsHighContrast || SystemParameters.HighContrast));
    }

    private void UpdateAtmosphere()
    {
        if (released || map.ActualWidth < 2 || map.ActualHeight < 2) return;
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;
        var size = new System.Windows.Size(map.ActualWidth, map.ActualHeight);
        portalLayer.Update(size, p, wallpaperPortals, wallpaper, focusCardRectDip);
    }

    public void SetTiling(IReadOnlyList<RectD> cells)
    {
        if (tiling.SequenceEqual(cells)) return;
        tiling = cells.ToArray();
        DrawViewports();
    }

    public void SetPages(IReadOnlyList<(RectD Bounds, string Name)> value)
        => SetPageCells(value.Select(page => new OverviewPageCell(page.Bounds, page.Name, page.Bounds.Position)).ToArray());

    public void SetPageCells(IReadOnlyList<OverviewPageCell> value)
    {
        if (pages.SequenceEqual(value)) return;
        pages = value.ToArray();
        model.SetReferenceBounds(pages.Select(page => page.Bounds)
            .Concat(Enumerable.Range(0, monitorOffsets.Length).Select(ViewportAt)));
        RefreshWindows();
    }

    private void DrawPages()
    {
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;
        foreach (var page in pages)
        {
            var projected = model.Projection.ToMap(page.Bounds);
            var width = projected.Size.Width / scale;
            var height = projected.Size.Height / scale;
            if (width < 2 || height < 2) continue;
            var current = page.Bounds.Contains(SelectedView.Center);
            var frame = new Border
            {
                Width = width,
                Height = height,
                BorderThickness = new(current ? 1.5 : 1),
                BorderBrush = highContrast ? (current ? SystemColors.HighlightBrush : SystemColors.WindowTextBrush)
                    : (current ? p.SignalAmber : p.StructureBorder).ToBrush(),
                Background = highContrast ? Brushes.Transparent
                    : p.SurfaceSubtle.ToBrush(current ? (byte)76 : (byte)28),
                IsHitTestVisible = false
            };
            PlaceViewportVisual(frame, projected.Position, -2);
            if (width < 50 || height < 28) continue;

            void Jump()
            {
                if (page.Viewport >= 0 && page.Viewport < monitorOffsets.Length) ActivateViewport(page.Viewport);
                WorkspaceRequested?.Invoke(page.CameraPosition);
            }

            var tagShell = new RhinePanel
            {
                ChamferTopLeft = 2,
                ChamferTopRight = 5,
                ChamferBottomRight = 2,
                ChamferBottomLeft = 2,
                CustomFill = p.SurfaceElevated.ToMedia(),
                CustomBorder = (current ? p.SignalAmber : p.StructureBorderStrong).ToMedia(),
                LeftStripeColor = (current ? p.SignalAmberBright : p.StructureBorderStrong).ToMedia()
            };
            tagShell.Children.Add(new TextBlock
            {
                Text = page.Name,
                Padding = new(8, 2, 7, 2),
                MaxWidth = Math.Max(20, width - 10),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = highContrast ? SystemColors.WindowTextBrush : p.InkPrimary.ToBrush(),
                FontFamily = RhineTheme.MonoMediaFont,
                FontWeight = current ? FontWeights.Bold : FontWeights.Normal,
                FontSize = 10.5
            });
            var label = new SceneCard(Jump)
            {
                Child = tagShell,
                Focusable = true,
                Cursor = Cursors.Hand,
                ToolTip = page.Name
            };
            AutomationProperties.SetName(label, "翻到 " + page.Name);
            label.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Space)) return;
                e.Handled = true;
                Jump();
            };
            label.MouseLeftButtonDown += (_, e) => { e.Handled = true; Jump(); };
            PlaceViewportVisual(label, new(projected.Position.X + 4 * scale, projected.Bottom - 23 * scale), 4);
        }
    }

    public void ShowViewports(bool value) { showViewports = value; DrawViewports(); }
    private RectD ViewportAt(int index) => new(camera + monitorOffsets[index].Position, monitorOffsets[index].Size);
    private RectD SelectedView => independentViewports && monitorOffsets.Length > 0 ? ViewportAt(SelectedViewport) : new(camera, viewport);

    public void StepViewport(int step)
    {
        if (monitorOffsets.Length > 1) ActivateViewport((SelectedViewport + step + monitorOffsets.Length) % monitorOffsets.Length);
    }

    private void ActivateViewport(int index)
    {
        if (index == SelectedViewport) return;
        SelectedViewport = index;
        DrawViewports();
        ViewportChanged?.Invoke();
    }

    private void DrawViewports()
    {
        foreach (var line in viewportLines) map.Children.Remove(line);
        viewportLines.Clear();

        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;

        // Engineering origin crosshair lines
        if (!highContrast && map.ActualWidth > 1 && map.ActualHeight > 1)
        {
            var origin = model.Projection.ToMap(PointD.Zero);
            var ox = origin.X / scale;
            var oy = origin.Y / scale;
            var axisBrush = p.GridHairline.ToBrush(150);
            if (ox >= 0 && ox <= map.ActualWidth)
            {
                var vLine = new Line { X1 = ox, Y1 = 0, X2 = ox, Y2 = map.ActualHeight, Stroke = axisBrush, StrokeThickness = 1, IsHitTestVisible = false };
                Panel.SetZIndex(vLine, -3);
                map.Children.Add(vLine);
                viewportLines.Add(vLine);
            }
            if (oy >= 0 && oy <= map.ActualHeight)
            {
                var hLine = new Line { X1 = 0, Y1 = oy, X2 = map.ActualWidth, Y2 = oy, Stroke = axisBrush, StrokeThickness = 1, IsHitTestVisible = false };
                Panel.SetZIndex(hLine, -3);
                map.Children.Add(hLine);
                viewportLines.Add(hLine);
            }
            if (ox >= 8 && ox <= map.ActualWidth - 80 && oy >= 14 && oy <= map.ActualHeight - 16)
            {
                var originTag = new TextBlock
                {
                    Text = "ORIGIN (0, 0)",
                    FontFamily = RhineTheme.MonoMediaFont,
                    FontSize = 9.5,
                    Foreground = p.InkMuted.ToBrush(190),
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(originTag, ox + 4);
                Canvas.SetTop(originTag, oy + 2);
                Panel.SetZIndex(originTag, -3);
                map.Children.Add(originTag);
                viewportLines.Add(originTag);
            }
        }

        DrawPages();

        foreach (var tile in tiling)
        {
            var projected = model.Projection.ToMap(tile);
            var width = projected.Size.Width / scale;
            var height = projected.Size.Height / scale;
            if (width < 5 || height < 5) continue;
            var guide = new System.Windows.Shapes.Rectangle
            {
                Width = width,
                Height = height,
                StrokeThickness = 1,
                StrokeDashArray = new([4, 3]),
                IsHitTestVisible = false,
                Stroke = highContrast ? SystemColors.HighlightBrush : p.SignalPhosphor.ToBrush(190)
            };
            PlaceViewportVisual(guide, projected.Position, 2);
        }

        if (monitorOffsets.Length > 0 && focusCardRectDip is { Width: > 12, Height: > 12 } focusDip && !highContrast)
        {
            var vpIdx = Math.Clamp(SelectedViewport, 0, monitorOffsets.Length - 1);
            var vp = model.Projection.ToMap(ViewportAt(vpIdx));
            var vpStart = new Point(Math.Clamp(vp.Position.X / scale + 8, 4, map.ActualWidth - 4), Math.Clamp(vp.Position.Y / scale + 8, 4, map.ActualHeight - 4));
            var winTarget = new Point(focusDip.Left, focusDip.Top + Math.Min(16, focusDip.Height * 0.25));
            var midX = Math.Round((vpStart.X + winTarget.X) * 0.5);
            var pts = new PointCollection { vpStart, new(midX, vpStart.Y), new(midX, winTarget.Y), winTarget };
            var leadTrace = new Polyline
            {
                Points = pts,
                Stroke = p.SignalAmber.ToBrush(150),
                StrokeThickness = 1.25,
                StrokeDashArray = [5, 4],
                IsHitTestVisible = false
            };
            Panel.SetZIndex(leadTrace, 4);
            map.Children.Add(leadTrace);
            viewportLines.Add(leadTrace);
        }

        if (!showViewports) return;
        for (var index = 0; index < monitorOffsets.Length; index++)
        {
            var r = model.Projection.ToMap(ViewportAt(index));
            var active = index == SelectedViewport;
            var stroke = highContrast
                ? (active ? SystemColors.HighlightBrush : SystemColors.WindowTextBrush)
                : (active ? p.SignalAmberBright : p.StructureBorderStrong).ToBrush();
            var line = new System.Windows.Shapes.Rectangle
            {
                Width = r.Size.Width / scale,
                Height = r.Size.Height / scale,
                Stroke = stroke,
                StrokeDashArray = active ? null : new() { 4, 4 },
                StrokeThickness = active ? 1.8 : 1,
                IsHitTestVisible = false
            };
            PlaceViewportVisual(line, r.Position, 3);
            if (monitorOffsets.Length == 1 || r.Size.Width / scale < 64) continue;

            var badgeShell = new RhinePanel
            {
                ChamferTopLeft = 2,
                ChamferTopRight = 5,
                ChamferBottomRight = 2,
                ChamferBottomLeft = 2,
                CustomFill = (active ? p.SignalAmberBright : p.SurfaceElevated).ToMedia(),
                CustomBorder = (active ? p.SignalAmber : p.StructureBorderStrong).ToMedia(),
                Cursor = Cursors.Hand
            };
            badgeShell.Children.Add(new TextBlock
            {
                Text = (primaryViewport == index ? "DISP-" : "EXT-") + (index + 1).ToString("00"),
                FontFamily = RhineTheme.MonoMediaFont,
                FontSize = 10.5,
                FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = highContrast
                    ? (active ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush)
                    : (active ? p.OnSignalAmber : p.InkPrimary).ToBrush(),
                Padding = new(6, 2, 6, 2)
            });
            var selected = index;
            badgeShell.MouseLeftButtonDown += (_, e) => { e.Handled = true; ActivateViewport(selected); };
            // Stagger labels so identical overlapping views remain individually selectable.
            PlaceViewportVisual(badgeShell, new(r.Position.X + 5 * scale, r.Position.Y + (5 + 23 * index) * scale), 4);
        }
    }

    private void PlaceViewportVisual(FrameworkElement element, PointD position, int layer)
    {
        Canvas.SetLeft(element, position.X / scale);
        Canvas.SetTop(element, position.Y / scale);
        Panel.SetZIndex(element, layer);
        map.Children.Add(element);
        viewportLines.Add(element);
    }

    public void SetStatus(string? text)
    {
        var next = text ?? "";
        if (notice.Text == next) return;
        notice.Text = next;
        notice.Visibility = next.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        LayoutScene();
    }

    public void FocusSearch(bool selectAll = false) { search.Focus(); if (selectAll) search.SelectAll(); }
    public void AppendSearch(string text) { search.AppendText(text); search.CaretIndex = search.Text.Length; }

    public void SetQuery(string text)
    {
        updatingSearch = true;
        try { search.Text = text; model.Search(text); }
        finally { updatingSearch = false; }
        RefreshWindows();
    }

    private void SceneKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var keys = (Keys)KeyInterop.VirtualKeyFromKey(key);
        if (Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control)) keys |= Keys.Control;
        if (Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift)) keys |= Keys.Shift;
        if (Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Alt)) keys |= Keys.Alt;
        if (keys is Keys.F6 or (Keys.Shift | Keys.F6))
        {
            if (e.OriginalSource is UIElement current)
            {
                var direction = keys == Keys.F6 ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous;
                e.Handled = current.MoveFocus(new TraversalRequest(direction));
            }
            return;
        }
        if (keys == Keys.Enter && e.OriginalSource is Button or SceneCard) return;
        if (Command?.Invoke(keys) == true) e.Handled = true;
    }

    public byte[] RenderSyntheticPng()
    {
        if (!synthetic) throw new InvalidOperationException("Only explicitly synthetic scenes can be exported.");
        EnsureLayout();
        root.UpdateLayout();
        var image = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new System.IO.MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static bool warmed;
    public static void WarmUp()
    {
        if (warmed) return;
        warmed = true;
        var camera = new Camera2D(PointD.Zero, new(800, 600));
        var model = new SpatialOverviewSession([], camera, camera.ViewportSize);
        using var view = new SpatialOverviewView(model, camera.Position, camera.ViewportSize, [camera.Bounds], synthetic: true);
        view.SetWorkspaces([new(null, "", PointD.Zero)]);
        view.SetViewport(800, 600, 1);
    }

    public void Dispose()
    {
        if (released) return;
        RhineTheme.Changed -= OnThemeChanged;
        portalLayer.Dispose();
        transitionAdorner.Stop();
        StopMotion();
        released = true;
        root.PreviewKeyDown -= SceneKeyDown;
        sharp.Source = blurred.Source = null;
        blurred.Effect = null;
        if (focusImage is not null) focusImage.Source = null;
        foreach (var item in workspaceScreens) ((Image)item.Screen.Child).Source = null;
        Children.Clear();
        root.Children.Clear();
        map.Children.Clear();
        cards.Children.Clear();
        mapCards.Clear();
        workspaceScreens.Clear();
        footerButtons.Clear();
        wallpaper = null;
        Frame = null;
        GeometryChanged = null;
        ConfirmRequested = null;
        WorkspaceRequested = null;
        WorkspaceOpenRequested = null;
        WorkspaceMenuRequested = null;
        SaveRequested = null;
        ManageRequested = null;
        ViewportChanged = null;
        OptionsRequested = null;
        CancelRequested = null;
        Command = null;
    }
}
