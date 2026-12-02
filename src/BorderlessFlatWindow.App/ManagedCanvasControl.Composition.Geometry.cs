using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private AutomaticTilingPlan? BuildAutomaticLayout(RegionView view, TilingRegion region, IReadOnlyList<AutomaticTileMember> members,
        IReadOnlyDictionary<Guid, CanvasWindow> known, IReadOnlyDictionary<Guid, TilingTarget>? overrides, Guid? foreground)
    {
        var existing = tilings.GetValueOrDefault(view.Key);
        var active = region.ActiveStackWindow;
        if (foreground is { } focused && (active is null
            || active == existing?.ActiveStackWindow && existing?.Layout.Contains(focused) != true)) active = focused;
        var plan = AutomaticTiling.Plan(view.Area, region.Strategy, members, active);
        if (plan.Placements.Count == 0) return plan;
        var manual = known.Values.Where(window => window.CanvasId == view.CanvasId && floatingWindows.Contains(window.Id)
            && !region.Layout.Contains(window.Id) && overrides?.ContainsKey(window.Id) != true).Select(window => window.Bounds).ToList();
        if (overrides is not null)
            manual.AddRange(overrides.Where(pair => !region.Layout.Contains(pair.Key)
                && (pair.Value.CanvasId ?? known[pair.Key].CanvasId) == view.CanvasId).Select(pair => pair.Value.Bounds));
        if (!manual.Any(rectangle => OverlapsTile(rectangle, view.Area)
            || plan.Placements.Any(placement => OverlapsTile(rectangle, placement.Bounds)))) return plan;

        var placements = plan.Placements.ToDictionary(item => item.Window);
        var minima = members.ToDictionary(item => item.Window, item =>
            new SizeD(Math.Max(144, item.Minimum?.Width ?? 0), Math.Max(96, item.Minimum?.Height ?? 0)));
        var stack = plan.TitleStack;
        var processed = new HashSet<Guid>();
        foreach (var member in members)
        {
            var id = member.Window;
            if (!processed.Add(id) || overrides?.ContainsKey(id) == true) continue;
            var group = stack?.Windows.Contains(id) == true ? stack.Windows : [id];
            processed.UnionWith(group);
            var inStack = group.Count > 1;
            var bounds = group.Select(window => placements[window].Bounds).ToArray();
            var desired = EncloseTiles(inStack ? bounds.Append(stack!.Area) : bounds);
            if (!manual.Any(rectangle => OverlapsTile(rectangle, desired))) continue;
            if (group.All(window => existing?.Layout.Contains(window) == true && known[window].Bounds == placements[window].Bounds)
                && (!inStack || existing?.TitleStack?.Titles == stack!.Titles)) continue;

            var blockers = manual.Concat(placements.Values.Where(placement => !group.Contains(placement.Window)
                && overrides?.ContainsKey(placement.Window) != true).Select(placement => placement.Bounds)).ToArray();
            var width = group.Max(window => minima[window].Width * desired.Size.Width / placements[window].Bounds.Size.Width);
            var height = group.Max(window => minima[window].Height * desired.Size.Height / placements[window].Bounds.Size.Height);
            if (inStack) height = Math.Max(height, Math.Min(24, stack!.Titles.Size.Height) * desired.Size.Height / stack.Titles.Size.Height);
            if (FindFreeTile(view.Area, desired, new(width, height), blockers) is not { } chosen) return null;

            foreach (var window in group)
                placements[window] = placements[window] with { Bounds = MapTile(placements[window].Bounds, desired, chosen) };
            if (inStack) stack = stack! with { Area = MapTile(stack.Area, desired, chosen), Titles = MapTile(stack.Titles, desired, chosen) };
        }
        return plan with { Placements = members.Select(member => placements[member.Window]).ToArray(), TitleStack = stack };
    }

    private static RectD? FindFreeTile(RectD area, RectD ideal, SizeD minimum, IReadOnlyList<RectD> obstacles)
    {
        if (minimum.Width > area.Size.Width || minimum.Height > area.Size.Height) return null;
        var blocked = obstacles.Where(rectangle => OverlapsTile(area, rectangle)).ToArray();
        var edges = blocked.SelectMany(rectangle => new[] { Math.Max(rectangle.Position.X, area.Position.X), Math.Min(rectangle.Right, area.Right) })
            .Concat([area.Position.X, area.Right]).Distinct().Order().ToArray();
        RectD? best = null;
        double bestArea = 0, bestDistance = double.PositiveInfinity;

        for (var left = 0; left < edges.Length - 1; left++)
        for (var right = left + 1; right < edges.Length; right++)
        {
            var width = Math.Min(ideal.Size.Width, edges[right] - edges[left]);
            if (width < minimum.Width) continue;
            var top = area.Position.Y;
            foreach (var obstacle in blocked.Where(rectangle => rectangle.Position.X < edges[right] && rectangle.Right > edges[left])
                .OrderBy(rectangle => rectangle.Position.Y))
            {
                ConsiderGap(top, Math.Min(obstacle.Position.Y, area.Bottom));
                top = Math.Max(top, obstacle.Bottom);
            }
            ConsiderGap(top, area.Bottom);

            void ConsiderGap(double start, double end)
            {
                var height = Math.Min(ideal.Size.Height, end - start);
                if (height < minimum.Height) return;
                var size = new SizeD(width, height);
                var x = Math.Clamp(ideal.Center.X - width / 2, edges[left], Math.Max(edges[left], edges[right] - width));
                var y = Math.Clamp(ideal.Center.Y - height / 2, start, Math.Max(start, end - height));
                var candidate = new RectD(new(x, y), size);
                var delta = candidate.Center - ideal.Center;
                var distance = delta.X * delta.X + delta.Y * delta.Y;
                var candidateArea = width * height;
                if (candidateArea < bestArea || candidateArea == bestArea && distance >= bestDistance) return;
                best = candidate;
                bestArea = candidateArea;
                bestDistance = distance;
            }
        }
        return best;
    }

    private static RectD MapTile(RectD rectangle, RectD source, RectD destination)
    {
        var width = destination.Size.Width / source.Size.Width;
        var height = destination.Size.Height / source.Size.Height;
        return new(new(destination.Position.X + (rectangle.Position.X - source.Position.X) * width,
            destination.Position.Y + (rectangle.Position.Y - source.Position.Y) * height),
            new(rectangle.Size.Width * width, rectangle.Size.Height * height));
    }

    private static RectD EncloseTiles(IEnumerable<RectD> rectangles)
    {
        var tiles = rectangles.ToArray();
        var left = tiles.Min(tile => tile.Position.X);
        var top = tiles.Min(tile => tile.Position.Y);
        return new(new(left, top), new(tiles.Max(tile => tile.Right) - left, tiles.Max(tile => tile.Bottom) - top));
    }

    private static bool OverlapsTile(RectD first, RectD second) => first.Position.X < second.Right && first.Right > second.Position.X
        && first.Position.Y < second.Bottom && first.Bottom > second.Position.Y;
}
