namespace BorderlessFlatWindow.Application.Navigation;

public sealed record KeyChord([property: System.Text.Json.Serialization.JsonRequired] uint Modifiers,
    [property: System.Text.Json.Serialization.JsonRequired] uint Key)
{
    public bool Matches(uint key, uint modifiers) => Key == key && Modifiers == modifiers;
}

/// <summary>Global commands require Ctrl+Alt. Page commands may also use Win.</summary>
public sealed record NavigationKeyBindings
{
    [System.Text.Json.Serialization.JsonRequired] public KeyChord Overview { get; init; } = new(3, 0x4F);
    [System.Text.Json.Serialization.JsonRequired] public KeyChord Crosshair { get; init; } = new(3, 0x43);
    [System.Text.Json.Serialization.JsonRequired] public KeyChord Touch { get; init; } = new(3, 0x56);
    [System.Text.Json.Serialization.JsonRequired] public KeyChord Pin { get; init; } = new(3, 0x50);
    [System.Text.Json.Serialization.JsonRequired] public KeyChord Home { get; init; } = new(0, 0x24);
    [System.Text.Json.Serialization.JsonRequired] public KeyChord Back { get; init; } = new(0, 0x08);
    public KeyChord Layout { get; init; } = new(3, 0x4C);
    public KeyChord CyclePrevious { get; init; } = new(3, 0xDB);
    public KeyChord CycleNext { get; init; } = new(3, 0xDD);
    public KeyChord PageLeft { get; init; } = new(7, 0x25);
    public KeyChord PageRight { get; init; } = new(7, 0x27);
    public KeyChord PageUp { get; init; } = new(7, 0x26);
    public KeyChord PageDown { get; init; } = new(7, 0x28);
    public uint OperationWheelModifiers { get; init; } = 3;
    public static NavigationKeyBindings Default { get; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<KeyChord> Global => [Overview, Crosshair, Touch, Pin, CyclePrevious, CycleNext, PageLeft, PageRight, PageUp, PageDown];
    public void Validate()
    {
        if (OperationWheelModifiers is not (0 or 3 or 6 or 7))
            throw new ArgumentException("操作轮盘须使用 Ctrl＋Alt、Ctrl＋Shift 或 Ctrl＋Alt＋Shift 配合右键，也可以关闭。");
        // Kept for migration; the retired manual layout chord is never registered.
        if (Layout is null) throw new ArgumentException("快捷键不能为空。");
        var all = Global.Concat([Home, Back]).ToArray();
        if (all.Any(chord => chord is null)) throw new ArgumentException("快捷键不能为空。");
        foreach (var chord in all)
        {
            if (chord == Home && chord == new KeyChord(0, 0x24) || chord == Back && chord == new KeyChord(0, 0x08)) continue;
            var page = chord == PageLeft || chord == PageRight || chord == PageUp || chord == PageDown;
            var ordinaryKey = chord.Key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or 0xDB or 0xDD
                || chord.Key is >= 0x70 and <= 0x7A && chord.Key != 0x73;
            var pageKey = page && chord.Key is >= 0x25 and <= 0x28;
            if (!(chord.Modifiers is 3 or 7 || page && chord.Modifiers is 11 or 15) || !(ordinaryKey || pageKey))
                throw new ArgumentException("快捷键须含 Ctrl+Alt，可加 Shift。翻页还可使用 Win 和方向键。Home / Backspace 可单独用于原点和返回。");
        }
        if (all.Distinct().Count() != all.Length) throw new ArgumentException("不同操作不能使用相同快捷键。");
    }
}
