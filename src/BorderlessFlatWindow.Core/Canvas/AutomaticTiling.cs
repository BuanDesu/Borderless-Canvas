using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Core.Canvas;

public enum AutomaticTilingStrategy { RecursiveHalves, MainAndStack }

public readonly record struct AutomaticTileMember(Guid Window, SizeD? Minimum);
public readonly record struct AutomaticTilePlacement(Guid Window, RectD Bounds, bool ParkInStack = false);
public sealed record AutomaticTitleStack(RectD Area, RectD Titles, IReadOnlyList<Guid> Windows, Guid ActiveWindow, int ExposedTitles);
public sealed record AutomaticTilingPlan(IReadOnlyList<AutomaticTilePlacement> Placements, AutomaticTitleStack? TitleStack,
    RectD? Remainder, bool NeedsLargerArea);

/// <summary>Plans geometry in world units. Membership order is independent of the saved tree shape.</summary>
public static class AutomaticTiling
{
    private const double TitleHeight = 42;
    private const double OverflowHeight = 38;
    private const double MaxTitleFraction = .30;
    private static readonly SizeD ReadableTile = new(144, 96);
    private const double ReadableRowHeight = 144;

    public static AutomaticTilingPlan Plan(RectD area, AutomaticTilingStrategy strategy, IReadOnlyList<AutomaticTileMember> members,
        Guid? active = null)
    {
        if (!area.Size.IsPositive || !Enum.IsDefined(strategy) || members.Any(member => member.Window == Guid.Empty)
            || members.Select(member => member.Window).Distinct().Count() != members.Count)
            throw new ArgumentException("自动平铺需要有效的区域、策略和互不重复的窗口。");
        if (members.Count == 0) return new([], null, area, false);

        var placements = new List<AutomaticTilePlacement>();
        var needsLargerArea = false;
        AutomaticTitleStack? stack = null;
        var (left, right) = Half(area, columns: true);
        placements.Add(new(members[0].Window, KeepUsable(left, members[0])));
        RectD? free = right;

        if (strategy == AutomaticTilingStrategy.MainAndStack && members.Count > 1)
        {
            var side = members.Skip(1).ToArray();
            var rowHeight = right.Size.Height / side.Length;
            if (side.Length == 1 || side.All(member => rowHeight >= Math.Max(ReadableRowHeight, Minimum(member).Height)
                && right.Size.Width >= Minimum(member).Width))
            {
                for (var index = 0; index < side.Length; index++)
                {
                    var row = new RectD(new(right.Position.X, right.Position.Y + rowHeight * index), new(right.Size.Width, rowHeight));
                    placements.Add(new(side[index].Window, KeepUsable(row, side[index])));
                }
            }
            else MakeStack(right, side);
            free = null;
        }
        else if (strategy == AutomaticTilingStrategy.RecursiveHalves)
        {
            var remaining = right;
            var terminalArea = remaining;
            for (var index = 1; index < members.Count; index++)
            {
                // After the initial left half, take the top of the remainder,
                // then its left half. Keep alternating regardless of aspect ratio.
                var (slot, rest) = Half(remaining, columns: index % 2 == 0);
                if (Fits(slot, Minimum(members[index])))
                {
                    placements.Add(new(members[index].Window, slot));
                    terminalArea = remaining;
                    free = remaining = rest;
                    continue;
                }

                // Only the last occupied slot can be reclaimed when a split becomes too small.
                var firstStacked = index;
                if (index > 1)
                {
                    placements.RemoveAt(placements.Count - 1);
                    remaining = terminalArea;
                    firstStacked--;
                }
                var tail = members.Skip(firstStacked).ToArray();
                if (tail.Length == 1) placements.Add(new(tail[0].Window, KeepUsable(remaining, tail[0])));
                else MakeStack(remaining, tail);
                free = null;
                break;
            }
        }

        return new(placements.AsReadOnly(), stack, free, needsLargerArea);

        RectD KeepUsable(RectD bounds, AutomaticTileMember member)
        {
            var min = Minimum(member);
            if (Fits(bounds, min)) return bounds;
            needsLargerArea = true;
            var size = new SizeD(Math.Max(bounds.Size.Width, min.Width), Math.Max(bounds.Size.Height, min.Height));
            // Keep an oversized window's title and as much of its body as possible inside the region.
            var position = new PointD(Math.Max(area.Position.X, Math.Min(bounds.Position.X, area.Right - size.Width)),
                Math.Max(area.Position.Y, Math.Min(bounds.Position.Y, area.Bottom - size.Height)));
            return new(position, size);
        }

        void MakeStack(RectD stackArea, AutomaticTileMember[] windows)
        {
            var limit = stackArea.Size.Height * MaxTitleFraction;
            var spaceAboveMinimum = stackArea.Size.Height - windows.Max(member => Minimum(member).Height);
            // Keep a reachable switcher even when an app's minimum height extends into its band.
            var minimumBand = Math.Min(limit, 2 * TitleHeight + (windows.Length > 2 ? OverflowHeight : 0));
            var budget = Math.Clamp(spaceAboveMinimum, minimumBand, limit);
            var exposed = windows.Length;
            var titleHeight = exposed * TitleHeight;
            if (titleHeight > budget)
            {
                var overflowHeight = Math.Min(OverflowHeight, budget);
                exposed = (int)Math.Floor((budget - overflowHeight) / TitleHeight);
                titleHeight = exposed * TitleHeight + overflowHeight;
            }
            var (body, titles) = Rows(stackArea, stackArea.Size.Height - titleHeight);
            var selected = active is { } preferred && windows.Any(member => member.Window == preferred) ? preferred : windows[0].Window;
            stack = new(stackArea, titles, Array.AsReadOnly(windows.Select(member => member.Window).ToArray()), selected, exposed);
            foreach (var member in windows)
                placements.Add(new(member.Window, KeepUsable(body, member), member.Window != selected));
        }
    }

    private static SizeD Minimum(AutomaticTileMember member) => member.Minimum is { } native
        ? new(Math.Max(ReadableTile.Width, native.Width), Math.Max(ReadableTile.Height, native.Height)) : ReadableTile;

    private static bool Fits(RectD bounds, SizeD minimum) => bounds.Size.Width >= minimum.Width && bounds.Size.Height >= minimum.Height;

    private static (RectD First, RectD Second) Half(RectD area, bool columns)
    {
        if (!columns) return Rows(area, area.Size.Height / 2);
        var half = area.Size.Width / 2;
        return (new(area.Position, new(half, area.Size.Height)),
            new(new(area.Position.X + half, area.Position.Y), new(half, area.Size.Height)));
    }

    private static (RectD First, RectD Second) Rows(RectD area, double firstHeight)
        => (new(area.Position, new(area.Size.Width, firstHeight)),
            new(new(area.Position.X, area.Position.Y + firstHeight), new(area.Size.Width, area.Size.Height - firstHeight)));
}
