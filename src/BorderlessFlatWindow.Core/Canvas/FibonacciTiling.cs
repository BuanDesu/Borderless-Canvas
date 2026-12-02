using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Core.Canvas;

public enum TileAxis { Columns, Rows }
public enum TileDrop { Center, Left, Right, Top, Bottom }

/// <summary>Preorder structure. Leaves carry opaque slot IDs, never native identities or assigned windows.</summary>
public sealed record TileShape(Guid? Slot, TileAxis? Axis, double? Ratio);
public sealed record TilePlacement(Guid Slot, Guid? Window, RectD Bounds);

/// <summary>An edit produces a candidate tree. Keep the previous tree until native placement is confirmed.</summary>
public sealed partial class FibonacciTiling
{
    private abstract record Node;
    private sealed record Leaf(Guid Slot, Guid? Window) : Node;
    private sealed record Branch(TileAxis Axis, double Ratio, Node First, Node Second) : Node;

    private const int MaxDepth = 64;
    public const double GoldenRatio = 0.6180339887498948;
    private readonly Node root;
    public static FibonacciTiling Empty => new(NewLeaf());
    private static Leaf NewLeaf(Guid? window = null) => new(Guid.NewGuid(), window);
    private FibonacciTiling(Node root) => this.root = root;

    public bool Contains(Guid window) => Find(root, window) is not null;
    public IEnumerable<(Guid Slot, Guid? Window)> Assignments => Leaves(root).Select(leaf => (leaf.Slot, leaf.Window));
    public IEnumerable<Guid> WindowIds => Assignments.Select(slot => slot.Window).OfType<Guid>();
    public IEnumerable<Guid> EmptySlots => Assignments.Where(slot => slot.Window is null).Select(slot => slot.Slot);

    private static IEnumerable<Leaf> Leaves(Node node) => node is Branch branch
        ? Leaves(branch.First).Concat(Leaves(branch.Second)) : [(Leaf)node];

    public FibonacciTiling Add(Guid window, Guid? focused, RectD area, TileAxis? axis = null, double ratio = .5,
        IReadOnlySet<Guid>? reservedSlots = null)
    {
        if (window == Guid.Empty || Contains(window) || !ValidRatio(ratio) || axis is { } a && !Enum.IsDefined(a)) return this;
        if (!TrySlots(area, null, out var slots)) return this;
        var free = slots.FirstOrDefault(s => s.Window is null && reservedSlots?.Contains(s.Slot) != true);
        if (free is not null)
            return new(Replace(root, free.Slot, new Leaf(free.Slot, window)));
        var target = slots.FirstOrDefault(s => focused is not null && s.Window == focused)
            ?? slots.MaxBy(s => s.Bounds.Size.Width * s.Bounds.Size.Height)!;
        var old = new Leaf(target.Slot, target.Window);
        var direction = axis ?? (target.Bounds.Size.Width >= target.Bounds.Size.Height ? TileAxis.Columns : TileAxis.Rows);
        return Insert(root, old, NewLeaf(window), direction, ratio, before: false);
    }

    public FibonacciTiling Split(Guid window, TileAxis axis, double ratio = .5)
        => Find(root, window) is { } old && ValidRatio(ratio) && Enum.IsDefined(axis)
            ? Insert(root, old, NewLeaf(), axis, ratio, before: false) : this;

    public FibonacciTiling Remove(Guid window)
        => !Contains(window) ? this : new(Prune(root, window) ?? NewLeaf());

    public FibonacciTiling ReplaceWindow(Guid window, Guid replacement)
        => replacement != Guid.Empty && !Contains(replacement) && Find(root, window) is { } leaf
            ? new(Replace(root, leaf.Slot, leaf with { Window = replacement })) : this;

    public FibonacciTiling Vacate(Guid window)
        => Find(root, window) is { } leaf ? new(Replace(root, leaf.Slot, leaf with { Window = null })) : this;

    public FibonacciTiling Drop(Guid window, Guid target, TileDrop zone)
    {
        if (window == Guid.Empty || window == target || !Enum.IsDefined(zone) || Find(root, target) is not { } dest) return this;
        var original = Find(root, window);
        if (zone == TileDrop.Center)
        {
            if (original is null) return this;
            var swapped = Replace(root, original.Slot, original with { Window = target });
            return new(Replace(swapped, dest.Slot, dest with { Window = window }));
        }
        var basis = original is null ? root : Prune(root, window)!;
        return Insert(basis, dest, original ?? NewLeaf(window),
            zone is TileDrop.Left or TileDrop.Right ? TileAxis.Columns : TileAxis.Rows, .5, zone is TileDrop.Left or TileDrop.Top);
    }

    private FibonacciTiling Insert(Node basis, Leaf target, Leaf inserted, TileAxis axis, double ratio, bool before)
    {
        if (PathLength(basis, target.Slot) >= MaxDepth) return this;
        var branch = before ? new Branch(axis, ratio, inserted, target) : new Branch(axis, ratio, target, inserted);
        return new(Replace(basis, target.Slot, branch));
    }

    /// <summary>Positive values enlarge the selected leaf within its parent.</summary>
    public FibonacciTiling Resize(Guid window, double delta)
        => double.IsFinite(delta) ? EditRatio(window, (fraction, first) => fraction + (first ? delta : -delta)) : this;

    public FibonacciTiling WithRatio(Guid window, double ratio)
        => ValidRatio(ratio) ? EditRatio(window, (_, first) => first ? ratio : 1 - ratio) : this;

    private FibonacciTiling EditRatio(Guid window, Func<double, bool, double> edit)
    {
        Node Visit(Node node)
        {
            if (node is not Branch b) return node;
            bool first = b.First is Leaf f && f.Window == window;
            if (first || b.Second is Leaf s && s.Window == window)
            {
                var ratio = Math.Clamp(edit(b.Ratio, first), .05, .95);
                return ratio == b.Ratio ? b : b with { Ratio = ratio };
            }
            return Children(b, Visit(b.First), Visit(b.Second));
        }
        var next = Visit(root);
        return ReferenceEquals(next, root) ? this : new(next);
    }

    public Guid? Neighbor(Guid window, TileDrop direction, RectD area)
    {
        if (!TrySlots(area, null, out var slots) || slots.FirstOrDefault(x => x.Window == window) is not { } source
            || direction == TileDrop.Center || !Enum.IsDefined(direction)) return null;
        var horizontal = direction is TileDrop.Left or TileDrop.Right;
        var sign = direction is TileDrop.Left or TileDrop.Top ? -1 : 1;
        var start = source.Bounds;
        return slots.Where(x => x.Window is not null && x.Window != window).Select(x =>
        {
            var r = x.Bounds;
            var delta = r.Center - start.Center;
            var gap = horizontal ? Math.Max(start.Position.Y, r.Position.Y) - Math.Min(start.Bottom, r.Bottom)
                : Math.Max(start.Position.X, r.Position.X) - Math.Min(start.Right, r.Right);
            return (x.Window, Forward: sign * (horizontal ? delta.X : delta.Y), Gap: Math.Max(0, gap),
                Side: Math.Abs(horizontal ? delta.Y : delta.X));
        }).Where(x => x.Forward > 0).OrderBy(x => x.Gap).ThenBy(x => x.Forward).ThenBy(x => x.Side)
            .Select(x => x.Window).FirstOrDefault();
    }

    public static TileDrop HitZone(RectD tile, PointD pointer)
    {
        var x = (pointer.X - tile.Position.X) / tile.Size.Width;
        var y = (pointer.Y - tile.Position.Y) / tile.Size.Height;
        var nearest = Math.Min(Math.Min(x, 1 - x), Math.Min(y, 1 - y));
        if (nearest >= .25) return TileDrop.Center;
        if (nearest == x) return TileDrop.Left;
        if (nearest == 1 - x) return TileDrop.Right;
        return nearest == y ? TileDrop.Top : TileDrop.Bottom;
    }

    public bool TryLayout(RectD area, IReadOnlyDictionary<Guid, SizeD>? minimums, out IReadOnlyDictionary<Guid, RectD> bounds)
    {
        if (TrySlots(area, minimums, out var slots))
        {
            bounds = slots.Where(s => s.Window.HasValue).ToDictionary(s => s.Window!.Value, s => s.Bounds);
            return true;
        }
        bounds = new Dictionary<Guid, RectD>();
        return false;
    }

    public bool TrySlots(RectD area, IReadOnlyDictionary<Guid, SizeD>? minimums, out IReadOnlyList<TilePlacement> slots)
    {
        var result = new List<TilePlacement>();
        bool Visit(Node node, RectD box)
        {
            if (node is Leaf leaf)
            {
                if (leaf.Window is { } id && minimums is not null && minimums.TryGetValue(id, out var min)
                    && (box.Size.Width < min.Width || box.Size.Height < min.Height)) return false;
                result.Add(new(leaf.Slot, leaf.Window, box));
                return true;
            }
            var b = (Branch)node;
            if (!SplitBox(b, box, out var left, out var right)) return false;
            return Visit(b.First, left) && Visit(b.Second, right);
        }
        if (area.Size.IsPositive && Visit(root, area)) { slots = result; return true; }
        slots = [];
        return false;
    }

    public IReadOnlyList<TileShape> ExportShape()
    {
        var shape = new List<TileShape>();
        void Visit(Node node)
        {
            if (node is Leaf leaf) { shape.Add(new(leaf.Slot, null, null)); return; }
            var b = (Branch)node;
            shape.Add(new(null, b.Axis, b.Ratio));
            Visit(b.First); Visit(b.Second);
        }
        Visit(root);
        return shape;
    }

    public static FibonacciTiling FromShape(IReadOnlyList<TileShape> shape)
    {
        var index = 0;
        var keys = new HashSet<Guid>();
        Node Read(int depth)
        {
            if (depth > MaxDepth || index >= shape.Count) throw new InvalidDataException("平铺树层级或结构无效。");
            var item = shape[index++];
            if (item is { Slot: { } id, Axis: null, Ratio: null } && id != Guid.Empty && keys.Add(id)) return new Leaf(id, null);
            if (item is not { Slot: null, Axis: { } axis, Ratio: { } ratio } || !Enum.IsDefined(axis) || !ValidRatio(ratio))
                throw new InvalidDataException("平铺槽或比例无效。");
            return new Branch(axis, ratio, Read(depth + 1), Read(depth + 1));
        }
        var tree = new FibonacciTiling(Read(0));
        if (index != shape.Count) throw new InvalidDataException("平铺树末尾存在无效节点。");
        return tree;
    }

    private static bool ValidRatio(double value) => double.IsFinite(value) && value >= .05 && value <= .95;
    private static Leaf? Find(Node node, Guid window) => node is Branch b ? Find(b.First, window) ?? Find(b.Second, window)
        : node is Leaf l && l.Window == window ? l : null;

    private static int PathLength(Node node, Guid slot)
    {
        if (node is Leaf leaf) return leaf.Slot == slot ? 0 : -1;
        var b = (Branch)node;
        var depth = PathLength(b.First, slot);
        if (depth < 0) depth = PathLength(b.Second, slot);
        return depth < 0 ? -1 : 1 + depth;
    }

    private static Node Replace(Node node, Guid slot, Node replacement)
        => node is Branch b ? Children(b, Replace(b.First, slot, replacement), Replace(b.Second, slot, replacement))
            : ((Leaf)node).Slot == slot ? replacement : node;
    private static Node Children(Branch parent, Node first, Node second)
        => ReferenceEquals(first, parent.First) && ReferenceEquals(second, parent.Second) ? parent : parent with { First = first, Second = second };
    private static Node? Prune(Node node, Guid window)
    {
        if (node is Leaf leaf) return leaf.Window == window ? null : leaf;
        var b = (Branch)node;
        var first = Prune(b.First, window);
        var second = Prune(b.Second, window);
        return first is null ? second : second is null ? first : Children(b, first, second);
    }
}
