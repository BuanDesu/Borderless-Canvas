using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Core.Canvas;

public sealed class TileDivider
{
    internal TileDivider(FibonacciTiling source, string path, TileAxis axis, RectD bounds, double edge)
    { Source = source; Path = path; Axis = axis; Bounds = bounds; Edge = edge; }

    internal FibonacciTiling Source { get; }
    internal string Path { get; }
    public TileAxis Axis { get; }
    public RectD Bounds { get; }
    public double Edge { get; }
}

public sealed partial class FibonacciTiling
{
    public static FibonacciTiling FromTemplate(WindowLayoutTemplate template, IReadOnlyList<Guid?> assignments)
    {
        var expected = template switch
        {
            WindowLayoutTemplate.EqualColumns => 2,
            WindowLayoutTemplate.MainAndStack => 3,
            WindowLayoutTemplate.Quadrants => 4,
            _ => throw new ArgumentException("请选择多窗模板。", nameof(template))
        };
        if (assignments.Count != expected || assignments.Contains(Guid.Empty)
            || assignments.OfType<Guid>().Distinct().Count() != assignments.Count(id => id.HasValue))
            throw new ArgumentException("模板的窗口数或分配无效。", nameof(assignments));
        Leaf Slot(int i) => NewLeaf(assignments[i]);
        Branch Rows(Node top, Node bottom) => new(TileAxis.Rows, .5, top, bottom);
        Node Columns(Node left, Node right) => new Branch(TileAxis.Columns, .5, left, right);
        var root = template switch
        {
            WindowLayoutTemplate.EqualColumns => Columns(Slot(0), Slot(1)),
            WindowLayoutTemplate.MainAndStack => Columns(Slot(0), Rows(Slot(1), Slot(2))),
            _ => Columns(Rows(Slot(0), Slot(2)), Rows(Slot(1), Slot(3)))
        };
        return new(root);
    }

    public FibonacciTiling FillSlot(Guid slot, Guid window)
    {
        if (window == Guid.Empty || slot == Guid.Empty) return this;
        bool IsFree(Node node) => node switch
        {
            Leaf l => l.Slot == slot && l.Window is null,
            Branch b => IsFree(b.First) || IsFree(b.Second),
            _ => false
        };
        if (!IsFree(root)) return this;
        var old = Find(root, window);
        var basis = old is null ? root : Replace(root, old.Slot, old with { Window = null });
        return new(Replace(basis, slot, new Leaf(slot, window)));
    }

    public TileDivider? FindDivider(RectD area, PointD pointer, double tolerance = 6)
    {
        if (!area.Size.IsPositive || !area.Contains(pointer) || !double.IsFinite(tolerance) || tolerance < 0) return null;
        var nearest = tolerance;
        TileDivider? result = null;
        void Visit(Node n, RectD box, string path)
        {
            if (n is not Branch branch || !box.Contains(pointer) || !SplitBox(branch, box, out var first, out var second)) return;
            var columns = branch.Axis == TileAxis.Columns;
            var edge = columns ? first.Right : first.Bottom;
            var distance = Math.Abs((columns ? pointer.X : pointer.Y) - edge);
            if (distance <= nearest)
            {
                nearest = distance;
                result = new(this, path, branch.Axis, box, edge);
            }
            Visit(branch.First, first, path + '0');
            Visit(branch.Second, second, path + '1');
        }
        Visit(root, area, string.Empty);
        return result;
    }

    public FibonacciTiling MoveDivider(TileDivider divider, PointD pointer)
    {
        if (divider.Source != this) return this;
        var box = divider.Bounds;
        var columns = divider.Axis == TileAxis.Columns;
        var fraction = columns ? (pointer.X - box.Position.X) / box.Size.Width : (pointer.Y - box.Position.Y) / box.Size.Height;
        fraction = Math.Clamp(fraction, .05, .95);
        Node Move(Node n, int depth)
        {
            var b = (Branch)n;
            if (depth == divider.Path.Length) return b with { Ratio = fraction };
            return divider.Path[depth] == '0' ? b with { First = Move(b.First, depth + 1) } : b with { Second = Move(b.Second, depth + 1) };
        }
        return new(Move(root, 0));
    }

    private static bool SplitBox(Branch branch, RectD box, out RectD left, out RectD right)
    {
        bool columns = branch.Axis == TileAxis.Columns;
        var span = columns ? box.Size.Width : box.Size.Height;
        var first = Math.Round(span * branch.Ratio, MidpointRounding.AwayFromZero);
        var second = span - first;
        if (first < 1 || second < 1) { left = right = default; return false; }
        left = new RectD(box.Position, columns ? new(first, box.Size.Height) : new(box.Size.Width, first));
        right = columns ? new RectD(new(box.Position.X + first, box.Position.Y), new(second, box.Size.Height))
            : new RectD(new(box.Position.X, box.Position.Y + first), new(box.Size.Width, second));
        return true;
    }
}
