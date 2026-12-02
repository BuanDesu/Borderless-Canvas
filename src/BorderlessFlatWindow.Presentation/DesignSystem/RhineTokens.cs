using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;
using MediaBrush = System.Windows.Media.SolidColorBrush;
using MediaColor = System.Windows.Media.Color;
using MediaFontFamily = System.Windows.Media.FontFamily;

namespace BorderlessFlatWindow.Presentation.DesignSystem;

public enum RhineThemePreference
{
    System,
    Light,
    Dark
}

/// <summary>Semantic visual tokens for the Rhine Lab terminal and spatial overview aesthetic.</summary>
public sealed record RhinePalette(
    bool IsDark,
    bool IsHighContrast,
    Color CanvasBackdrop,
    Color CanvasBackdropSolid,
    Color SurfaceGlass,
    Color SurfaceElevated,
    Color SurfaceSubtle,
    Color GridHairline,
    Color StructureBorder,
    Color StructureBorderStrong,
    Color InkPrimary,
    Color InkSecondary,
    Color InkMuted,
    Color SignalAmber,
    Color SignalAmberBright,
    Color SignalAmberSurface,
    Color OnSignalAmber,
    Color SignalPhosphor,
    Color SignalPhosphorBright,
    Color OnSignalPhosphor,
    Color SignalAlert,
    Color OnSignalAlert,
    Color HatchInk)
{
    public Color SignalFiber => IsHighContrast ? SignalAmber : IsDark ? Color.FromArgb(76, 192, 186) : Color.FromArgb(44, 158, 152);
    public Color WellBacking => IsHighContrast ? CanvasBackdropSolid : IsDark ? Color.FromArgb(17, 16, 15) : Color.FromArgb(241, 237, 229);
    public Color BevelHighlight => IsHighContrast ? StructureBorder : IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(230, 255, 255, 255);
    public Color BevelShadow => IsHighContrast ? StructureBorder : IsDark ? Color.FromArgb(110, 0, 0, 0) : Color.FromArgb(22, 92, 82, 66);
    public Color DropShadowColor => IsHighContrast ? Color.Transparent : IsDark ? Color.FromArgb(100, 0, 0, 0) : Color.FromArgb(18, 86, 78, 62);
    public Color HeaderBarFill => IsHighContrast ? SystemColors.ControlDark : IsDark ? Color.FromArgb(35, 33, 30) : Color.FromArgb(242, 238, 229);
    public Color HeaderBarInk => IsHighContrast ? SystemColors.ControlLightLight : IsDark ? Color.FromArgb(240, 236, 228) : Color.FromArgb(40, 38, 34);
    public Color PrismLight => IsHighContrast ? Color.Transparent : IsDark ? Color.FromArgb(12, 255, 248, 235) : Color.FromArgb(88, 255, 255, 255);
    public Color PrismShade => IsHighContrast ? Color.Transparent : IsDark ? Color.FromArgb(38, 0, 0, 0) : Color.FromArgb(20, 178, 168, 148);

    public static RhinePalette ClinicalLight { get; } = new(
        IsDark: false,
        IsHighContrast: false,
        CanvasBackdrop: Color.FromArgb(206, 250, 247, 240),
        CanvasBackdropSolid: Color.FromArgb(250, 247, 240),
        SurfaceGlass: Color.FromArgb(238, 255, 253, 249),
        SurfaceElevated: Color.FromArgb(255, 255, 254, 251),
        SurfaceSubtle: Color.FromArgb(242, 238, 230),
        GridHairline: Color.FromArgb(208, 202, 190),
        StructureBorder: Color.FromArgb(210, 204, 192),
        StructureBorderStrong: Color.FromArgb(156, 149, 136),
        InkPrimary: Color.FromArgb(40, 38, 34),
        InkSecondary: Color.FromArgb(92, 87, 79),
        InkMuted: Color.FromArgb(110, 104, 94),
        SignalAmber: Color.FromArgb(232, 118, 44),
        SignalAmberBright: Color.FromArgb(244, 165, 76),
        SignalAmberSurface: Color.FromArgb(28, 244, 165, 76),
        OnSignalAmber: Color.FromArgb(38, 32, 26),
        SignalPhosphor: Color.FromArgb(20, 132, 106),
        SignalPhosphorBright: Color.FromArgb(42, 174, 142),
        OnSignalPhosphor: Color.FromArgb(255, 255, 255),
        SignalAlert: Color.FromArgb(206, 68, 54),
        OnSignalAlert: Color.FromArgb(255, 255, 255),
        HatchInk: Color.FromArgb(64, 232, 118, 44));

    public static RhinePalette TerminalDark { get; } = new(
        IsDark: true,
        IsHighContrast: false,
        CanvasBackdrop: Color.FromArgb(212, 22, 21, 19),
        CanvasBackdropSolid: Color.FromArgb(22, 21, 19),
        SurfaceGlass: Color.FromArgb(236, 30, 29, 26),
        SurfaceElevated: Color.FromArgb(40, 38, 34),
        SurfaceSubtle: Color.FromArgb(18, 17, 15),
        GridHairline: Color.FromArgb(48, 46, 41),
        StructureBorder: Color.FromArgb(66, 63, 56),
        StructureBorderStrong: Color.FromArgb(106, 101, 91),
        InkPrimary: Color.FromArgb(238, 234, 225),
        InkSecondary: Color.FromArgb(190, 185, 175),
        InkMuted: Color.FromArgb(142, 137, 128),
        SignalAmber: Color.FromArgb(230, 130, 58),
        SignalAmberBright: Color.FromArgb(245, 166, 78),
        SignalAmberSurface: Color.FromArgb(38, 245, 166, 78),
        OnSignalAmber: Color.FromArgb(22, 20, 17),
        SignalPhosphor: Color.FromArgb(46, 206, 162),
        SignalPhosphorBright: Color.FromArgb(88, 228, 190),
        OnSignalPhosphor: Color.FromArgb(14, 26, 21),
        SignalAlert: Color.FromArgb(236, 94, 76),
        OnSignalAlert: Color.FromArgb(20, 16, 14),
        HatchInk: Color.FromArgb(74, 240, 137, 62));

    public static RhinePalette CreateHighContrast() => new(
        IsDark: SystemColors.Window.GetBrightness() < 0.5f,
        IsHighContrast: true,
        CanvasBackdrop: SystemColors.Window,
        CanvasBackdropSolid: SystemColors.Window,
        SurfaceGlass: SystemColors.Window,
        SurfaceElevated: SystemColors.Control,
        SurfaceSubtle: SystemColors.Control,
        GridHairline: SystemColors.GrayText,
        StructureBorder: SystemColors.WindowText,
        StructureBorderStrong: SystemColors.WindowText,
        InkPrimary: SystemColors.WindowText,
        InkSecondary: SystemColors.WindowText,
        InkMuted: SystemColors.GrayText,
        SignalAmber: SystemColors.Highlight,
        SignalAmberBright: SystemColors.Highlight,
        SignalAmberSurface: SystemColors.Control,
        OnSignalAmber: SystemColors.HighlightText,
        SignalPhosphor: SystemColors.Highlight,
        SignalPhosphorBright: SystemColors.Highlight,
        OnSignalPhosphor: SystemColors.HighlightText,
        SignalAlert: SystemColors.Highlight,
        OnSignalAlert: SystemColors.HighlightText,
        HatchInk: SystemColors.GrayText);
}

public static class RhineTheme
{
    public const string PrimaryFontName = "Microsoft YaHei UI";
    public const string DisplayFontName = "Bahnschrift";
    public const string MonoFontName = "Cascadia Mono";
    public const string MonoFallbackFontName = "Consolas";

    public static MediaFontFamily PrimaryMediaFont { get; } = new(PrimaryFontName);
    public static MediaFontFamily DisplayMediaFont { get; } = new($"{DisplayFontName}, {PrimaryFontName}");
    public static MediaFontFamily MonoMediaFont { get; } = new($"{MonoFontName}, {MonoFallbackFontName}, {PrimaryFontName}");

    public const double ChamferSmall = 4;
    public const double ChamferMedium = 8;
    public const double ChamferLarge = 12;

    private static RhineThemePreference preference = RhineThemePreference.System;
    private static RhinePalette? overridePalette;

    public static event Action? Changed;

    public static RhineThemePreference Preference
    {
        get => preference;
        set
        {
            if (preference == value) return;
            preference = value;
            Changed?.Invoke();
        }
    }

    public static RhinePalette Current => Resolve(preference);

    public static void SetOverrideForChecks(RhinePalette? palette)
    {
        if (Equals(overridePalette, palette)) return;
        overridePalette = palette;
        Changed?.Invoke();
    }

    public static void NotifySystemChanged() => Changed?.Invoke();

    public static RhinePalette Resolve(RhineThemePreference mode)
    {
        if (SystemInformation.HighContrast) return RhinePalette.CreateHighContrast();
        if (overridePalette is { } forced) return forced;
        var dark = mode switch
        {
            RhineThemePreference.Dark => true,
            RhineThemePreference.Light => false,
            _ => IsWindowsDarkMode()
        };
        return dark ? RhinePalette.TerminalDark : RhinePalette.ClinicalLight;
    }

    public static bool IsWindowsDarkMode()
    {
        try
        {
            return Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }

    public static MediaColor ToMedia(this Color color, byte? alpha = null)
        => MediaColor.FromArgb(alpha ?? color.A, color.R, color.G, color.B);

    public static MediaBrush ToBrush(this Color color, byte? alpha = null)
    {
        var brush = new MediaBrush(color.ToMedia(alpha));
        brush.Freeze();
        return brush;
    }

    public static Color WithAlpha(this Color color, byte alpha)
        => Color.FromArgb(alpha, color.R, color.G, color.B);

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static FontFamily ResolveMonoGdiFamily()
    {
        foreach (var name in new[] { MonoFontName, MonoFallbackFontName })
        {
            try
            {
                var family = new FontFamily(name);
                if (family.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return family;
                family.Dispose();
            }
            catch (ArgumentException) { }
        }
        return FontFamily.GenericMonospace;
    }
}
