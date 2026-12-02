using BorderlessFlatWindow.Core.Appearance;
using Microsoft.Win32;

namespace BorderlessFlatWindow.App;

// Published on the UI thread. Painting and pointer movement only consult resolved roles.
internal static class DesktopColors
{
    private static readonly MonetPalette accessible = new(SystemColors.Control, SystemColors.Window, SystemColors.Control,
        SystemColors.WindowText, SystemColors.WindowText, SystemColors.WindowText, SystemColors.Highlight,
        SystemColors.HighlightText, SystemColors.Highlight, SystemColors.HighlightText);
    private static Dictionary<string, MonetPalette> monitors = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, uint?> previousSeeds = new(StringComparer.OrdinalIgnoreCase);
    private static MonetPalette fallback = MonetPalette.FromSeed(0xff0078d4, false);
    private static (uint Seed, bool Dark)? lastSystem;
    internal static MonetPalette For(string device) => SystemInformation.HighContrast ? accessible : monitors.GetValueOrDefault(device, fallback);
    internal static MonetPalette At(Rectangle bounds) => For(Screen.FromRectangle(bounds).DeviceName);

    internal static bool Publish(IReadOnlyDictionary<string, uint?> seeds)
    {
        var dark = false;
        try
        {
            dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        var accent = System.Windows.SystemParameters.WindowGlassColor;
        var systemSeed = (uint)Color.FromArgb(accent.R, accent.G, accent.B).ToArgb();
        if (lastSystem == (systemSeed, dark) && previousSeeds.Count == seeds.Count
            && previousSeeds.All(pair => seeds.TryGetValue(pair.Key, out var other) && other == pair.Value)) return false;
        if (lastSystem != (systemSeed, dark))
            fallback = MonetPalette.FromSeed(systemSeed, dark);
        var next = seeds.ToDictionary(pair => pair.Key, pair => pair.Value is { } seed
            ? MonetPalette.FromSeed(seed, dark) : fallback, StringComparer.OrdinalIgnoreCase);
        var changed = lastSystem != (systemSeed, dark) || next.Count != monitors.Count
            || next.Any(pair => monitors.GetValueOrDefault(pair.Key) != pair.Value);
        monitors = next;
        previousSeeds = new(seeds, StringComparer.OrdinalIgnoreCase);
        lastSystem = (systemSeed, dark);
        return changed;
    }
}
