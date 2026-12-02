using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;

namespace BorderlessFlatWindow.Windows.WindowGroups;

public sealed class JsonWindowGroupStore : IWindowGroupStore
{
    private const int MaxBytes = 512 * 1024;
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BorderlessFlatWindow", "window-groups.json");
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false, MaxDepth = 12
    };
    private readonly string path;
    private readonly FileStream lease;
    private byte[]? signature;
    private bool loaded, disposed;

    public JsonWindowGroupStore(string path)
    {
        this.path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(this.path)!);
        lease = new(this.path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    // Executable paths are used only in memory and never serialized or printed.
    public static string ApplicationToken(string executable)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(executable).ToUpperInvariant())));

    public IReadOnlyList<WindowGroup> Load()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        loaded = false;
        var current = Read();
        try
        {
            var groups = current is null ? [] : Parse(current);
            signature = current is null ? null : SHA256.HashData(current);
            loaded = true;
            return Array.AsReadOnly(groups);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidDataException)
        { throw new InvalidDataException("窗口组文件无效。", error); }
    }

    private static WindowGroup[] Parse(byte[] current)
    {
        var dto = JsonSerializer.Deserialize<Document>(current, Options);
        if (dto?.Version != 1 || dto.Groups is null || dto.Groups.Length > WindowGroupLibrary.MaximumGroups)
            throw new InvalidDataException("窗口组格式无效。");
        var groups = dto.Groups.Select(entry => entry is { Id: { } id, Name: { } name, Template: { } template, Slots: { } slots }
            ? new WindowGroup(id, name, template, slots) : throw new InvalidDataException("窗口组缺少字段。")).ToArray();
        ValidateSet(groups);
        return groups;
    }

    private static void ValidateSet(IReadOnlyList<WindowGroup> groups)
    {
        if (groups.Count > WindowGroupLibrary.MaximumGroups || groups.Select(group => group.Id).Distinct().Count() != groups.Count
            || groups.Select(group => group.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != groups.Count)
            throw new InvalidDataException("窗口组数量或名称无效。");
    }

    private byte[]? Read()
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes) throw new InvalidDataException("窗口组文件过大。");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new IOException("窗口组在读取期间已修改。");
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
    }

    private void CheckSource()
    {
        if (!loaded) throw new InvalidOperationException("保存前须成功读取窗口组。");
        var current = Read();
        if (current is null ? signature is not null : signature is null || !SHA256.HashData(current).SequenceEqual(signature))
            throw new IOException("窗口组文件已由外部修改。");
    }

    public void Save(IReadOnlyList<WindowGroup> groups)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ValidateSet(groups); CheckSource();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1,
            groups.Select(group => new Entry(group.Id, group.Name, group.Template, group.Slots.ToArray())).ToArray()), Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("窗口组文件过大。");
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            CheckSource();
            File.Move(temporary, path, overwrite: true);
            signature = SHA256.HashData(bytes);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public void Dispose() { if (disposed) return; disposed = true; lease.Dispose(); }

    private sealed record Document(int? Version, Entry?[]? Groups);
    private sealed record Entry(Guid? Id, string? Name, WindowLayoutTemplate? Template, string?[]? Slots);
}
