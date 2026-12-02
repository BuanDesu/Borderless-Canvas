using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Windows.Preferences;

/// <summary>Versioned page and area shapes. Loading creates empty slots that can be filled by window-group rules.</summary>
public sealed class JsonTilingStore : IDisposable
{
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BorderlessFlatWindow", "tiling.json");
    public static string PathForSettings(string? settingsPath) => settingsPath is null
        ? DefaultPath : Path.ChangeExtension(Path.GetFullPath(settingsPath), ".tiling.json");

    private const int MaxBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private sealed record Document(int Version, List<Region>? Regions, bool Paging = false, List<DisplayPage>? Pages = null);
    private sealed record DisplayPage(string Display, long Column, long Row, string? CanvasId = null);
    private sealed record Area(double X, double Y, double Width, double Height)
    {
        internal RectD ToRect() => new(new(X, Y), new(Width, Height));
    }
    private sealed record Region(string Key, string Name, List<TileShape> Shape,
        Area? Area = null, Dictionary<Guid, string>? Matches = null, bool Enabled = true,
        AutomaticTilingStrategy Strategy = AutomaticTilingStrategy.RecursiveHalves);

    private readonly string path;
    private byte[]? signature;
    private bool loaded, disposed;
    public bool Paging { get; private set; }
    public IReadOnlyDictionary<string, CanvasPage> Pages { get; private set; } = new Dictionary<string, CanvasPage>();

    public JsonTilingStore(string path) => this.path = Path.GetFullPath(path);

    private byte[]? Read()
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MaxBytes) throw new InvalidDataException("平铺布局文件太大。");
            var bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new IOException("布局文件在读取期间发生变化。");
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public Dictionary<string, TilingRegion> Load()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        loaded = false;
        var result = new Dictionary<string, TilingRegion>(StringComparer.Ordinal);
        var pages = new Dictionary<string, CanvasPage>(StringComparer.OrdinalIgnoreCase);
        var paging = false;
        var bytes = Read();
        if (bytes is not null)
        {
            try
            {
                var data = JsonSerializer.Deserialize<Document>(bytes, Options);
                if (data is not { Version: 1 or 2 or 3, Regions: not null } || data.Regions.Count > 4096 || data.Pages is { Count: > 128 })
                    throw new InvalidDataException("平铺布局版本或内容无效。");
                paging = data.Paging;
                foreach (var page in data.Pages ?? [])
                    if (page is null || new CanvasPage(page.Column, page.Row, page.CanvasId) is not { IsValid: true } coordinate
                        || !ValidPageKey(page.Display, coordinate)
                        || !pages.TryAdd(page.Display, coordinate))
                        throw new InvalidDataException("保存的显示器或页坐标无效。");
                foreach (var item in data.Regions)
                {
                    if (item is null || !ValidKey(item.Key) || !ValidName(item.Name) || item.Shape is null
                        || item.Area is { } area && !ValidArea(area.ToRect()) || !ValidMatches(item.Shape, item.Matches) || !Enum.IsDefined(item.Strategy)
                        || !result.TryAdd(item.Key, new(item.Name, FibonacciTiling.FromShape(item.Shape),
                            item.Area?.ToRect(), item.Matches, item.Enabled, item.Strategy)))
                        throw new InvalidDataException("平铺区域名称或标识无效。");
                }
            }
            catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
            { throw new InvalidDataException("平铺布局文件损坏，原文件已保留。", error); }
        }
        Paging = paging;
        Pages = pages;
        signature = bytes is null ? null : SHA256.HashData(bytes);
        loaded = true;
        return result;
    }

    public void Save(IReadOnlyDictionary<string, TilingRegion> regions, bool paging, IReadOnlyDictionary<string, CanvasPage> pages)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!loaded) throw new InvalidOperationException("保存前必须成功读取平铺布局。");
        if (regions.Count > 4096 || pages.Count > 128 || pages.Any(page => !ValidPageKey(page.Key, page.Value) || !page.Value.IsValid))
            throw new InvalidDataException("平铺区域或屏幕数量超过限制。");
        var entries = new List<Region>(regions.Count);
        foreach (var (key, region) in regions.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            if (!ValidKey(key) || region?.Layout is null || !ValidName(region.Name) || !Enum.IsDefined(region.Strategy))
                throw new InvalidDataException("平铺区域无效。");
            var shape = region.Layout.ExportShape();
            if (!ValidMatches(shape, region.ApplicationMatches) || region.Area is { } area && !ValidArea(area))
                throw new InvalidDataException("平铺区域位置或应用匹配无效。");
            var bounds = region.Area is { } value ? new Area(value.Position.X, value.Position.Y, value.Size.Width, value.Size.Height) : null;
            entries.Add(new(key, region.Name, [.. shape], bounds, region.ApplicationMatches?.OrderBy(pair => pair.Key).ToDictionary(),
                region.Enabled, region.Strategy));
        }
        var savedPages = pages.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new DisplayPage(pair.Key, pair.Value.Column, pair.Value.Row,
                pair.Value.CanvasId == CanvasWorkspace.SharedCanvasId ? null : pair.Value.CanvasId)).ToList();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(3, entries, paging, savedPages), Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("平铺布局文件太大。");
        var nextSignature = SHA256.HashData(bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var current = Read();
        if (current is null ? signature is not null : signature is null || !SHA256.HashData(current).SequenceEqual(signature))
            throw new IOException("布局文件已被其他实例修改，请重新读取。");
        if (signature is not null && nextSignature.SequenceEqual(signature)) return;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            signature = nextSignature;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static bool ValidKey(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 512 && !text.Any(char.IsControl);
    private static bool ValidPageKey(string text, CanvasPage page) => ValidKey(text)
        && (page.CanvasId == CanvasWorkspace.SharedCanvasId || text == $"canvas/{page.CanvasId}");
    private static bool ValidName(string? text) => text is { Length: <= 256 } && !text.Any(char.IsControl);
    private static bool ValidArea(RectD area) => area.Size.IsPositive && area.Right > area.Position.X && area.Bottom > area.Position.Y
        && double.IsFinite(area.Right) && double.IsFinite(area.Bottom);
    private static bool ValidMatches(IReadOnlyList<TileShape> shape, IReadOnlyDictionary<Guid, string>? matches)
    {
        if (matches is null || matches.Count == 0) return true;
        var slots = shape.Select(node => node?.Slot).OfType<Guid>().ToHashSet();
        return matches.All(pair => slots.Contains(pair.Key) && pair.Value is { Length: 64 } && pair.Value.All(Uri.IsHexDigit));
    }

    public void Dispose() => disposed = true;
}
