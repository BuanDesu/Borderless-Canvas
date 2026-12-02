using BorderlessFlatWindow.Core.Canvas;

namespace BorderlessFlatWindow.Application.Management;

public sealed class WindowGroup
{
    public WindowGroup(Guid id, string name, WindowLayoutTemplate template, IEnumerable<string?> slots)
    {
        if (id == Guid.Empty) throw new ArgumentException("窗口组标识不能为空。", nameof(id));
        ArgumentNullException.ThrowIfNull(name);
        Id = id;
        Name = name.Trim();
        if (Name.Length is < 1 or > 80 || Name.Any(char.IsControl)) throw new ArgumentException("窗口组名称须为 1–80 个字符。", nameof(name));
        var count = template switch
        {
            WindowLayoutTemplate.EqualColumns => 2,
            WindowLayoutTemplate.MainAndStack => 3,
            WindowLayoutTemplate.Quadrants => 4,
            _ => throw new ArgumentException("请选择多窗布局模板。", nameof(template))
        };
        var copy = slots.ToArray();
        if (copy.Length != count || copy.All(slot => slot is null)
            || copy.Any(slot => slot is not null && (slot.Length != 64 || slot.Any(c => !char.IsAsciiHexDigitUpper(c)))))
            throw new ArgumentException("窗口组需保存有效的应用匹配信息及槽位。", nameof(slots));
        Template = template;
        Slots = Array.AsReadOnly(copy);
    }

    public Guid Id { get; }
    public string Name { get; }
    public WindowLayoutTemplate Template { get; }
    public IReadOnlyList<string?> Slots { get; }

    public IReadOnlyList<WindowGroupSlot> Match(IReadOnlyDictionary<Guid, string> current)
    {
        var matches = current.ToLookup(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);
        var stored = Slots.OfType<string>().ToLookup(token => token, StringComparer.Ordinal);
        return Slots.Select(token =>
        {
            if (token is null) return new WindowGroupSlot(false, [], null);
            var candidates = matches[token].ToArray();
            return new WindowGroupSlot(true, Array.AsReadOnly(candidates),
                candidates.Length == 1 && stored[token].Count() == 1 ? candidates[0] : null);
        }).ToArray();
    }
}

public sealed record WindowGroupSlot(bool SavedApplication, IReadOnlyList<Guid> Candidates, Guid? Default);

public interface IWindowGroupStore : IDisposable
{
    IReadOnlyList<WindowGroup> Load();
    void Save(IReadOnlyList<WindowGroup> groups);
}

/// <summary>Updates the in-memory list only after a successful durable write.</summary>
public sealed class WindowGroupLibrary(Func<IWindowGroupStore> openStore) : IDisposable
{
    private IWindowGroupStore? store;
    public const int MaximumGroups = 256;
    public IReadOnlyList<WindowGroup> Groups { get; private set; } = [];
    public bool CanWrite { get; private set; }
    public string? Error { get; private set; }

    public void Reload()
    {
        store?.Dispose(); store = null;
        try
        {
            store = openStore();
            Groups = store.Load();
            CanWrite = true; Error = null;
        }
        catch (Exception error) when (Expected(error))
        {
            CanWrite = false;
            Error = "无法读取窗口组。已保留本地文件，可重新打开布局重试。";
        }
    }

    public bool Add(WindowGroup group)
    {
        if (!CanWrite || store is null) return false;
        if (Groups.Count >= MaximumGroups)
        { Error = "最多可保存 256 个窗口组。"; return false; }
        if (Groups.Any(existing => string.Equals(existing.Name, group.Name, StringComparison.OrdinalIgnoreCase)))
        { Error = "已有同名窗口组，请换一个名称。"; return false; }
        var next = Array.AsReadOnly(Groups.Append(group).ToArray());
        try
        {
            store.Save(next);
            Groups = next; Error = null; return true;
        }
        catch (Exception error) when (Expected(error))
        { CanWrite = false; Error = "未保存窗口组。已保留原文件，可重新打开布局重试。"; return false; }
    }

    private static bool Expected(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException;

    public void Dispose() { store?.Dispose(); store = null; CanWrite = false; }
}
