namespace BorderlessFlatWindow.Core.Canvas;

public sealed partial class FibonacciTiling
{
    /// <summary>Appends a member without repurposing an unmatched reservation or an occupied slot.</summary>
    public FibonacciTiling AppendWindow(Guid window, IReadOnlySet<Guid>? reservedSlots = null)
    {
        if (window == Guid.Empty || Contains(window)) return this;
        var leaves = Leaves(root).ToArray();
        var trailing = leaves.Reverse().TakeWhile(leaf => leaf.Window is null)
            .LastOrDefault(leaf => reservedSlots?.Contains(leaf.Slot) != true);
        if (trailing is not null) return new(Replace(root, trailing.Slot, trailing with { Window = window }));
        var last = leaves[^1];
        var added = NewLeaf(window);
        if (PathLength(root, last.Slot) < MaxDepth) return Insert(root, last, added, TileAxis.Columns, .5, before: false);

        // Long ordered lists still fit the depth bound of the persistent shape format.
        var enlarged = leaves.Append(added).ToArray();
        return new(Balance(0, enlarged.Length));

        Node Balance(int start, int count)
        {
            if (count == 1) return enlarged[start];
            var split = count / 2;
            return new Branch(TileAxis.Columns, .5, Balance(start, split), Balance(start + split, count - split));
        }
    }
}
