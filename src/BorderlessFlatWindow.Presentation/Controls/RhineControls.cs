using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Controls;

public enum RhineButtonTone
{
    Default,
    PrimaryAmber,
    Phosphor,
    Alert,
    Ghost
}

/// <summary>Chamfered glass/instrument container with optional Rhine Lab registration ticks and diagonal hatch.</summary>
public class RhinePanel : Grid
{
    public static readonly DependencyProperty ChamferTopLeftProperty = RegisterChamfer(nameof(ChamferTopLeft), RhineTheme.ChamferSmall);
    public static readonly DependencyProperty ChamferTopRightProperty = RegisterChamfer(nameof(ChamferTopRight), RhineTheme.ChamferMedium);
    public static readonly DependencyProperty ChamferBottomRightProperty = RegisterChamfer(nameof(ChamferBottomRight), RhineTheme.ChamferSmall);
    public static readonly DependencyProperty ChamferBottomLeftProperty = RegisterChamfer(nameof(ChamferBottomLeft), RhineTheme.ChamferMedium);

    private static DependencyProperty RegisterChamfer(string name, double defaultValue) =>
        DependencyProperty.Register(name, typeof(double), typeof(RhinePanel),
            new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsRender,
                (obj, _) => ((RhinePanel)obj).UpdateChamferClip()));

    private RhinePalette palette = RhineTheme.Current;
    private Color? customFill;
    private Color? customBorder;
    private Color? leftStripeColor;
    private double borderThickness = 1;
    private int elevation = 1;
    private bool recessedWell;
    private bool showCornerTicks;
    private bool showHatch;
    private bool clipToChamfer = true;

    public RhinePanel()
    {
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        SizeChanged += (_, _) => UpdateChamferClip();
    }

    public double ChamferTopLeft { get => (double)GetValue(ChamferTopLeftProperty); set => SetValue(ChamferTopLeftProperty, value); }
    public double ChamferTopRight { get => (double)GetValue(ChamferTopRightProperty); set => SetValue(ChamferTopRightProperty, value); }
    public double ChamferBottomRight { get => (double)GetValue(ChamferBottomRightProperty); set => SetValue(ChamferBottomRightProperty, value); }
    public double ChamferBottomLeft { get => (double)GetValue(ChamferBottomLeftProperty); set => SetValue(ChamferBottomLeftProperty, value); }
    public double BorderStrokeThickness { get => borderThickness; set { borderThickness = value; InvalidateVisual(); } }
    public int Elevation { get => elevation; set { elevation = value; InvalidateVisual(); } }
    public bool RecessedWell { get => recessedWell; set { recessedWell = value; InvalidateVisual(); } }
    public bool ShowCornerTicks { get => showCornerTicks; set { showCornerTicks = value; InvalidateVisual(); } }
    public bool ShowHatch { get => showHatch; set { showHatch = value; InvalidateVisual(); } }
    public bool ClipToChamfer { get => clipToChamfer; set { clipToChamfer = value; UpdateChamferClip(); } }

    public Color? CustomFill { get => customFill; set { customFill = value; InvalidateVisual(); } }
    public Color? CustomBorder { get => customBorder; set { customBorder = value; InvalidateVisual(); } }
    public Color? LeftStripeColor { get => leftStripeColor; set { leftStripeColor = value; InvalidateVisual(); } }

    public void SetChamfer(double uniform)
    {
        ChamferTopLeft = ChamferTopRight = ChamferBottomRight = ChamferBottomLeft = uniform;
    }

    public void ApplyPalette(RhinePalette next)
    {
        palette = next;
        InvalidateVisual();
    }

    private void UpdateChamferClip()
    {
        if (!clipToChamfer || ActualWidth <= 0 || ActualHeight <= 0)
        {
            Clip = null;
            return;
        }
        Clip = RhineGeometries.ChamferedRect(ActualWidth, ActualHeight, ChamferTopLeft, ChamferTopRight, ChamferBottomRight, ChamferBottomLeft);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth < 2 || ActualHeight < 2) return;

        var inset = borderThickness * 0.5;
        var rect = new Rect(inset, inset, Math.Max(0, ActualWidth - borderThickness), Math.Max(0, ActualHeight - borderThickness));
        var tl = ChamferTopLeft;
        var tr = ChamferTopRight;
        var br = ChamferBottomRight;
        var bl = ChamferBottomLeft;
        var shape = RhineGeometries.ChamferedRect(rect, tl, tr, br, bl);

        if (recessedWell)
        {
            RhineGeometries.DrawRecessedWell(dc, rect, Math.Max(tl, tr), palette);
        }
        else
        {
            var baseFill = customFill ?? palette.SurfaceGlass.ToMedia();
            Brush fillBrush;
            if (!palette.IsHighContrast && elevation > 0 && customFill is null)
            {
                var topColor = palette.SurfaceElevated.ToMedia();
                var grad = new LinearGradientBrush(topColor, baseFill, new Point(0, 0), new Point(0.4, 1));
                grad.Freeze();
                fillBrush = grad;
            }
            else
            {
                fillBrush = baseFill.ToFrozenBrush();
            }

            var border = (customBorder ?? palette.StructureBorder.ToMedia()).ToFrozenBrush();
            var pen = borderThickness > 0 ? new Pen(border, borderThickness) : null;
            pen?.Freeze();
            dc.DrawGeometry(fillBrush, pen, shape);

            RhineGeometries.DrawMachinedBevel(dc, rect, tl, tr, br, bl, palette, elevation);
        }

        if (showHatch)
        {
            var hatch = RhineGeometries.DiagonalHatchBrush(palette.HatchInk.ToMedia());
            dc.DrawGeometry(hatch, null, shape);
        }

        if (leftStripeColor is { } stripe)
        {
            var stripeBrush = stripe.ToFrozenBrush();
            var h = Math.Max(0, ActualHeight - tl - bl - 4);
            if (h > 4)
                dc.DrawRectangle(stripeBrush, null, new Rect(1, tl + 2, 3, h));
        }

        if (showCornerTicks && ActualWidth > 24 && ActualHeight > 24)
        {
            var tickPen = new Pen(palette.StructureBorderStrong.ToBrush(), 1.2);
            tickPen.Freeze();
            var len = 6.0;
            // Top-left L-bracket
            dc.DrawLine(tickPen, new Point(4, 4 + len), new Point(4, 4));
            dc.DrawLine(tickPen, new Point(4, 4), new Point(4 + len, 4));
            // Bottom-right L-bracket
            dc.DrawLine(tickPen, new Point(ActualWidth - 4 - len, ActualHeight - 4), new Point(ActualWidth - 4, ActualHeight - 4));
            dc.DrawLine(tickPen, new Point(ActualWidth - 4, ActualHeight - 4), new Point(ActualWidth - 4, ActualHeight - 4 - len));
        }
    }
}

/// <summary>Chamfered Rhine Lab command button with optional telemetry code prefix and selected indicator.</summary>
public sealed class RhineButton : Button
{
    private RhinePalette palette = RhineTheme.Current;
    private RhineButtonTone tone = RhineButtonTone.Default;
    private bool selected;

    public RhineButtonTone Tone { get => tone; set { tone = value; UpdateVisualState(); } }
    public bool Selected { get => selected; set { selected = value; UpdateVisualState(); } }
    public RhineAudioCue? HoverCue { get; set; } = RhineAudioCue.Tick;
    public RhineAudioCue? ClickCue { get; set; }

    public RhineButton()
    {
        Cursor = Cursors.Hand;
        Focusable = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = RhineTheme.PrimaryMediaFont;
        FontSize = 12.5;
        Padding = new Thickness(10, 5, 10, 5);
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;

        Template = BuildPureTemplate();
        MouseEnter += (_, _) => { UpdateVisualState(); if (IsEnabled && HoverCue is { } hc) RhineAudioEngine.Play(hc); };
        MouseLeave += (_, _) => UpdateVisualState();
        GotKeyboardFocus += (_, _) => UpdateVisualState();
        LostKeyboardFocus += (_, _) => UpdateVisualState();
        IsEnabledChanged += (_, _) => UpdateVisualState();
        Loaded += (_, _) => UpdateVisualState();
        Click += (_, _) =>
        {
            if (ClickCue is { } cc) RhineAudioEngine.Play(cc);
            else if (tone == RhineButtonTone.PrimaryAmber) RhineAudioEngine.Play(RhineAudioCue.Confirm);
            else RhineAudioEngine.Play(RhineAudioCue.Tick);
        };
        UpdateVisualState();
    }

    private ControlTemplate BuildPureTemplate()
    {
        var template = new ControlTemplate(typeof(RhineButton));
        var root = new FrameworkElementFactory(typeof(RhinePanel));
        root.Name = "Chrome";
        root.SetValue(RhinePanel.ChamferTopLeftProperty, 2.0);
        root.SetValue(RhinePanel.ChamferTopRightProperty, 6.0);
        root.SetValue(RhinePanel.ChamferBottomRightProperty, 2.0);
        root.SetValue(RhinePanel.ChamferBottomLeftProperty, 6.0);
        root.SetValue(Panel.BackgroundProperty, Brushes.Transparent);

        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        row.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        row.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(PaddingProperty));

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        row.AppendChild(content);

        root.AppendChild(row);
        template.VisualTree = root;
        return template;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        UpdateVisualState();
    }

    public void ApplyPalette(RhinePalette next)
    {
        palette = next;
        UpdateVisualState();
    }

    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsPressedChanged(e);
        UpdateVisualState();
    }

    private void UpdateVisualState()
    {
        var p = palette;
        var hover = IsMouseOver && IsEnabled;
        var pressed = IsPressed && IsEnabled;
        var focused = IsKeyboardFocused && IsEnabled;

        Color fill;
        Color border;
        Color fg;
        Color? stripe = null;

        if (!IsEnabled)
        {
            fill = p.SurfaceSubtle.ToMedia();
            border = p.StructureBorder.ToMedia();
            fg = p.InkMuted.ToMedia();
        }
        else if (tone == RhineButtonTone.PrimaryAmber)
        {
            var baseFill = p.IsHighContrast ? p.SignalAmber : p.SignalAmberBright;
            fill = (pressed ? RhineTheme.Mix(baseFill, p.InkPrimary, 0.14f)
                : hover ? RhineTheme.Mix(baseFill, System.Drawing.Color.White, 0.12f)
                : baseFill).ToMedia();
            border = (focused ? p.InkPrimary : p.SignalAmber).ToMedia();
            fg = p.OnSignalAmber.ToMedia();
        }
        else if (tone == RhineButtonTone.Phosphor)
        {
            fill = (pressed ? RhineTheme.Mix(p.SignalPhosphor, p.InkPrimary, 0.16f)
                : hover ? p.SignalPhosphorBright
                : p.SignalPhosphor).ToMedia();
            border = (focused ? p.InkPrimary : p.SignalPhosphorBright).ToMedia();
            fg = p.OnSignalPhosphor.ToMedia();
        }
        else if (tone == RhineButtonTone.Alert)
        {
            fill = (pressed ? RhineTheme.Mix(p.SignalAlert, p.InkPrimary, 0.15f) : p.SignalAlert).ToMedia();
            border = (focused ? p.InkPrimary : p.SignalAlert).ToMedia();
            fg = p.OnSignalAlert.ToMedia();
        }
        else if (selected)
        {
            fill = (p.IsHighContrast ? p.SignalAmber : p.SignalAmberSurface).ToMedia();
            border = p.SignalAmber.ToMedia();
            fg = (p.IsHighContrast ? p.OnSignalAmber : p.InkPrimary).ToMedia();
            stripe = p.SignalAmber.ToMedia();
        }
        else if (tone == RhineButtonTone.Ghost)
        {
            fill = hover ? p.SurfaceSubtle.ToMedia() : Colors.Transparent;
            border = hover || focused ? p.StructureBorderStrong.ToMedia() : Colors.Transparent;
            fg = p.InkPrimary.ToMedia();
        }
        else
        {
            fill = (pressed ? p.SurfaceSubtle
                : hover ? p.SurfaceElevated
                : p.SurfaceGlass).ToMedia();
            border = (focused ? p.SignalAmber
                : hover ? p.SignalAmberBright
                : p.StructureBorder).ToMedia();
            fg = p.InkPrimary.ToMedia();
        }

        Foreground = fg.ToFrozenBrush();
        if (Template?.FindName("Chrome", this) is RhinePanel chrome)
        {
            chrome.ApplyPalette(p);
            chrome.CustomFill = fill;
            chrome.CustomBorder = border;
            chrome.LeftStripeColor = stripe;
            chrome.BorderStrokeThickness = focused || selected ? 1.6 : 1.0;
            chrome.ShowHatch = !IsEnabled;
            chrome.Elevation = (!IsEnabled || tone == RhineButtonTone.Ghost || pressed) ? 0 : (hover || selected ? 2 : 1);
            chrome.RenderTransform = pressed ? new TranslateTransform(0, 1) : hover && tone != RhineButtonTone.Ghost ? new TranslateTransform(0, -0.5) : null;
        }
    }
}

/// <summary>Octagonal status beacon used in terminal telemetry bars and headers.</summary>
public sealed class RhineStatusLamp : FrameworkElement
{
    private RhinePalette palette = RhineTheme.Current;
    private int state; // 0 = idle/standby, 1 = phosphor active, 2 = amber standby/warning, 3 = alert

    public RhineStatusLamp()
    {
        Width = 10;
        Height = 10;
        UseLayoutRounding = true;
    }

    public void SetState(int nextState, RhinePalette nextPalette)
    {
        state = nextState;
        palette = nextPalette;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var color = state switch
        {
            1 => palette.SignalPhosphorBright,
            2 => palette.SignalAmberBright,
            3 => palette.SignalAlert,
            _ => palette.InkMuted
        };
        if (state > 0 && !palette.IsHighContrast)
        {
            var glowRect = new Rect(-1.5, -1.5, ActualWidth + 3, ActualHeight + 3);
            dc.DrawGeometry(color.ToBrush(58), null, RhineGeometries.ChamferedRect(glowRect, Math.Min(ActualWidth, ActualHeight) * 0.4));
        }
        var rect = new Rect(0.5, 0.5, Math.Max(1, ActualWidth - 1), Math.Max(1, ActualHeight - 1));
        var geom = RhineGeometries.ChamferedRect(rect, Math.Min(ActualWidth, ActualHeight) * 0.3);
        var brush = color.ToBrush();
        var border = new Pen(palette.StructureBorderStrong.ToBrush(), 0.8);
        border.Freeze();
        dc.DrawGeometry(brush, border, geom);
    }
}

internal static class RhineControlBrushExtensions
{
    internal static SolidColorBrush ToFrozenBrush(this Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
