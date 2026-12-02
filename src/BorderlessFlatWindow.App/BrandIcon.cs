namespace BorderlessFlatWindow.App;

internal static class BrandIcon
{
    private static readonly Lazy<System.Windows.Media.ImageSource> overview = new(CreateOverview);
    internal static Icon Load(int size) => Load("Borderless", size);
    internal static Icon LoadTray(int size) => Load("Tray", size);
    internal static System.Windows.Media.ImageSource LoadOverview() => overview.Value;

    private static System.Windows.Media.ImageSource CreateOverview()
    {
        using var icon = Load(32);
        var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, System.Windows.Int32Rect.Empty,
            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        return source;
    }

    private static Icon Load(string asset, int size)
    {
        using var source = typeof(BrandIcon).Assembly.GetManifestResourceStream($"BorderlessFlatWindow.App.Assets.{asset}.ico")
            ?? throw new InvalidOperationException("应用图标资源缺失。");
        using var icon = new Icon(source, new Size(size, size));
        return (Icon)icon.Clone();
    }
}
